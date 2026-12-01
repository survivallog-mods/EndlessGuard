using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SurvivalLog.ModShared
{
    /// <summary>
    /// 光棱塔特效台架：场景根、材质克隆、三层 ribbon 元素 / 单层 ribbon / 面片 / 圆环工厂、像素宽度换算、玻璃材质索引。
    /// ribbon 顶点是世界坐标，元素全部挂在与模型无父子关系的场景根下（挂模型下会被二次变换）。
    /// 网格对象一次性创建、每帧原地重填（线圈版每帧 new Mesh，这里不重蹈）。
    /// </summary>
    public sealed class PrismFxRig
    {
        public readonly Transform Model;

        private readonly GameObject _root;
        private readonly List<Material> _owned = new List<Material>();
        private readonly List<Material> _glass = new List<Material>();
        private readonly Material _coreSrc, _glowSrc, _ringSrc;

        /// <summary>模型下 PillarGlass / MirrorGlass 节点的材质（每塔实例各一份，由模型供给方创建）；呼吸直接改它们。</summary>
        public IReadOnlyList<Material> Glass => _glass;

        /// <param name="model">光棱塔模型根（决定锚点 / 缩放）。</param>
        /// <param name="core">bundle 的 Fx_PrismCore（EG/BoltRibbon，白芯）。</param>
        /// <param name="glow">bundle 的 Fx_PrismGlow（EG/BoltRibbon，中带与辉光各克隆一份改色）。</param>
        /// <param name="ring">bundle 的 Fx_PrismRing（EG/UnlitAdditive，面片 / 圆环）。</param>
        public PrismFxRig(Transform model, Material core, Material glow, Material ring)
        {
            Model = model;
            _coreSrc = core;
            _glowSrc = glow;
            _ringSrc = ring;
            _root = new GameObject("PrismFx");
            _root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            _root.transform.localScale = Vector3.one;
            if (model == null) return;
            var rs = model.GetComponentsInChildren<Renderer>(true);
            for (var i = 0; i < rs.Length; i++)
            {
                var r = rs[i];
                if (r == null) continue;
                var n = r.gameObject.name;
                if (n != "PillarGlass" && n != "MirrorGlass") continue;
                var m = r.sharedMaterial;
                if (m != null && !_glass.Contains(m)) _glass.Add(m);
            }
        }

        /// <summary>三层 ribbon 元素：辉光 / 中带 / 核心，各持自己的材质克隆（同帧不同透明度要各一份）。</summary>
        public Elem NewElem(string name, Color glowColor, Color midColor, Color coreColor)
        {
            var e = new Elem();
            e.GlowMat = Own(_glowSrc, 2998, glowColor);
            e.MidMat = Own(_glowSrc, 2999, midColor);
            e.CoreMat = Own(_coreSrc, 3000, coreColor);
            e.GlowMesh = new Mesh { name = name + "Glow" };
            e.MidMesh = new Mesh { name = name + "Mid" };
            e.CoreMesh = new Mesh { name = name + "Core" };
            e.Glow = Ribbon(name + "Glow", e.GlowMesh, e.GlowMat);
            e.Mid = Ribbon(name + "Mid", e.MidMesh, e.MidMat);
            e.Core = Ribbon(name + "Core", e.CoreMesh, e.CoreMat);
            return e;
        }

        /// <summary>单层 ribbon（支援光束）。网格随元素创建，调用方用 TeslaFxGeo.Ribbon 原地重填。</summary>
        public MeshFilter NewRibbon(string name, Color color)
        {
            var mat = Own(_glowSrc, 3000, color);
            return Ribbon(name, new Mesh { name = name }, mat);
        }

        /// <summary>挂在场景根下的面片（闪白）或圆环（冲击光波），默认隐藏，位置朝向由绘制器每帧设。
        /// overlay=true（命中闪光）：ZTest Always，盖在躯干上——闪光落在躯干中心，默认深度测试会被身体挡住。</summary>
        public MeshRenderer NewDisc(string name, Mesh mesh, Color color, bool overlay = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mat = Own(_ringSrc, overlay ? 3002 : 3001, color);
            if (overlay) mat.SetInt("_ZTest", 8);
            mr.sharedMaterial = mat;
            NoShadow(mr);
            go.SetActive(false);
            return mr;
        }

        /// <summary>局部宽度 → 世界宽度：随模型缩放，但屏幕上不低于 minPx 像素（拉远视角时不至于细成噪点）。
        /// 像素密度按镜组高度处取。</summary>
        public float Width(float local, float minPx)
        {
            if (Model == null) return Mathf.Max(local, minPx / 236f);
            var at = Model.TransformPoint(new Vector3(0f, PrismFxGeo.MirrorY, 0f));
            return Mathf.Max(local * Model.lossyScale.y, minPx * TeslaFxRig.PixelSize(at));
        }

        /// <summary>世界位置处一个屏幕像素对应的世界尺寸。</summary>
        public float PixelSizeAt(Vector3 world) => TeslaFxRig.PixelSize(world);

        public void Dispose()
        {
            Destroy(_root);
            foreach (var m in _owned) if (m != null) Destroy(m);
            _owned.Clear();
            _glass.Clear();
        }

        public sealed class Elem
        {
            public MeshFilter Glow, Mid, Core;
            public Mesh GlowMesh, MidMesh, CoreMesh;
            public Material GlowMat, MidMat, CoreMat;

            /// <summary>清空三层网格（原地 Clear，不释放、不新建）。</summary>
            public void Clear()
            {
                GlowMesh.Clear();
                MidMesh.Clear();
                CoreMesh.Clear();
            }
        }

        private MeshFilter Ribbon(string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            NoShadow(mr);
            return mf;
        }

        private Material Own(Material src, int queue, Color color)
        {
            if (src == null) throw new ArgumentNullException("material");
            var m = new Material(src) { renderQueue = queue };
            m.SetColor("_Color", color);
            _owned.Add(m);
            return m;
        }

        private static void NoShadow(MeshRenderer mr)
        {
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        private static void Destroy(Object o)
        {
            if (o == null) return;
#if UNITY_EDITOR
            Object.DestroyImmediate(o);
#else
            Object.Destroy(o);
#endif
        }
    }
}
