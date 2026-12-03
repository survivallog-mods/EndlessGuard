using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using SurvivalLog.ModShared;

namespace EGAssets
{
    /// <summary>光棱塔特效离线自测：几何断言 + 用「与 mod 同一份源码」（ModShared/PrismFx*）和「与游戏同一份材质」
    ///（Assets/PrismTowerBundle/Fx_*.mat）+ 真实 prefab，按实机标定相机（俯角 40°、竖向 FOV 43°、3840×2160、距离 11.6m）
    /// 出审核图：待机×6 / 单塔开火×8 / 合束 N=3 开火×8 / 冲击光波近景×4 / 整屏。改外观必须先过这里再部署。</summary>
    internal static class EGPrismSelfTest
    {
        private const int W = 3840, H = 2160;
        private const float Pitch = 40f;
        private const float Fov = 43f;
        private const float Dist = 11.6f;
        private const float Scale = 0.50f;      // = PrismTowerModel.InstallScale
        private static readonly Vector3 Aim = new Vector3(1.8f, 1.4f, -0.5f);

        internal static string OutDir()
        {
            var repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            var d = Path.Combine(repo, "_candidates", "prism-tower", "review");
            Directory.CreateDirectory(d);
            return d;
        }

        internal static void Run()
        {
            AssertGeometry();
            EGUrp.Ensure();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.43f, 0.46f);
            RenderSettings.ambientEquatorColor = new Color(0.30f, 0.30f, 0.32f);
            RenderSettings.ambientGroundColor = new Color(0.14f, 0.14f, 0.15f);
            RenderSettings.fog = false;

            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new Exception("URP Lit shader 缺失");

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.localScale = Vector3.one * 3f;        // 30m×30m
            ground.GetComponent<MeshRenderer>().sharedMaterial = Lit(lit, new Color(0.30f, 0.30f, 0.31f), 0f, 0.2f);
            var gridMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            gridMat.SetColor("_BaseColor", new Color(0.16f, 0.16f, 0.17f));
            for (var i = -8; i <= 8; i++)
            {
                Line(new Vector3(0f, 0.01f, i), new Vector3(17f, 0.02f, 0.04f), gridMat);
                Line(new Vector3(i, 0.01f, 0f), new Vector3(0.04f, 0.02f, 17f), gridMat);
            }
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(52f, -34f, 0f);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PrismTowerBundle/PrismTowerExt.prefab");
            if (prefab == null) throw new Exception("prefab 缺失");
            var main = Tower(prefab, Vector3.zero, 15f);
            var rig = main.transform.Find("MirrorRig");
            if (rig == null) throw new Exception("prefab 缺 MirrorRig 节点");
            var supPos = new List<Vector3> { new Vector3(2.2f, 0f, 1.4f), new Vector3(-2.6f, 0f, 0.8f), new Vector3(0.8f, 0f, -2.4f) };
            for (var i = 0; i < supPos.Count; i++) Tower(prefab, supPos[i], 15f + 70f * (i + 1));

            // 代理丧尸（身高 1.7，躯干中心 = 脚位 + 0.9）
            var zmat = Lit(lit, new Color(0.46f, 0.50f, 0.38f), 0f, 0.3f);
            var mainFeet = new Vector3(4.6f, 0f, -0.6f);
            var diffFeet = new List<Vector3> { new Vector3(5.3f, 0f, 0.3f), new Vector3(3.9f, 0f, 0.2f), new Vector3(4.9f, 0f, -1.5f) };
            Zombie(zmat, mainFeet, 1.3f);
            foreach (var f in diffFeet) Zombie(zmat, f, 1.1f);
            Zombie(zmat, new Vector3(7.2f, 0f, -0.4f), 1.2f);      // 范围外
            var target = mainFeet + Vector3.up * 0.9f;
            var diffTargets = diffFeet.ConvertAll(f => f + Vector3.up * 0.9f);

            var cam = new GameObject("ReviewCam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.055f, 0.07f, 1f);
            cam.fieldOfView = Fov;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 120f;
            cam.allowHDR = false;
            cam.allowMSAA = true;
            cam.transform.rotation = Quaternion.Euler(Pitch, 0f, 0f);
            cam.transform.position = Aim - cam.transform.forward * Dist;
            var rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();
            cam.targetTexture = rt;
            TeslaFxRig.SetCameraOverride(cam);

            var painter = new PrismFxPainter(main.transform,
                AssetDatabase.LoadAssetAtPath<Material>("Assets/PrismTowerBundle/Fx_PrismCore.mat"),
                AssetDatabase.LoadAssetAtPath<Material>("Assets/PrismTowerBundle/Fx_PrismGlow.mat"),
                AssetDatabase.LoadAssetAtPath<Material>("Assets/PrismTowerBundle/Fx_PrismRing.mat"));

            // 裁剪框：近景 = 主塔；宽景 = 主塔顶到命中点外侧
            var towerMid = Screen(cam, main.transform.TransformPoint(new Vector3(0f, PrismFxGeo.MirrorY, 0f)));
            var idleCrop = Crop(towerMid, 900, 760);
            var a = Screen(cam, main.transform.TransformPoint(new Vector3(0f, 4.6f, 0f)));
            var b = Screen(cam, new Vector3(7.6f, 0f, -1.9f));
            var wideCrop = Union(a, b, 80);
            var hit = Screen(cam, target);
            var shockCrop = Crop(hit, 1200, 800);
            var mid = Screen(cam, (main.transform.TransformPoint(new Vector3(0f, PrismFxGeo.EmitY, 0f)) + target) * 0.5f);
            var reviewCrop = Crop(mid, 1400, 1050);

            var dir = OutDir();
            foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            for (var i = 1; i <= 6; i++)
            {
                rig.Rotate(0f, 6f, 0f);
                painter.Breathe(i * 0.33f, 0f);
                Render(cam, rt, Path.Combine(dir, "idle_" + i.ToString("D2") + ".png"), idleCrop);
            }
            AssertIdleGlow(painter);   // 待机辉光必须在（实机曾整段缺失）
            var none = new List<Vector3>();
            for (var i = 1; i <= 8; i++)
            {
                painter.DrawFire(target, mainFeet, none, 0, none, i / 8f, i * 0.0625f);
                Render(cam, rt, Path.Combine(dir, "fire_n0_" + i + ".png"), wideCrop);
                if (i == 4) Render(cam, rt, Path.Combine(dir, "fire_review.png"), reviewCrop);   // 4:3 单塔开火，审核对比用
            }
            for (var i = 1; i <= 8; i++)
            {
                painter.DrawFire(target, mainFeet, supPos, supPos.Count, diffTargets, i / 8f, i * 0.0625f);
                Render(cam, rt, Path.Combine(dir, "fire_n3_" + i + ".png"), wideCrop);
                if (i == 5) Render(cam, rt, Path.Combine(dir, "fire_n3_full.png"), 0, 0, W, H);
            }
            for (var i = 0; i < 5; i++)
            {
                painter.DrawFire(target, mainFeet, supPos, supPos.Count, diffTargets, 0.16f + 0.175f * i, 0.2f + i * 0.0875f);
                Render(cam, rt, Path.Combine(dir, "shock_" + (i + 1) + ".png"), shockCrop);
            }
            // 光波终态（wp=1）：外缘半径必须等于判定半径（spec §5.3「视觉与判定一致」）——Ring 是单位直径网格，
            // 缩放若按半径直接给，视觉半径只有判定半径的一半
            AssertWaveRadius(painter, target, mainFeet, supPos, diffTargets, PrismFxGeo.DiffusionRadius);
            painter.Dispose();

            TeslaFxRig.SetCameraOverride(null);
            cam.targetTexture = null;
            rt.Release();
            DestroyImmediate(rt);
            Debug.Log("[FxSelfTest] PASS frames=" + (6 + 8 + 8 + 1 + 1 + 5) + " -> " + dir);
        }

        /// <summary>待机辉光断言（周期 2 s：峰 t=0.5、谷 t=1.5）：谷时能量柱三层有网格且辉光透明度明显更低；
        /// 峰时镜面辉光片可见且直径随安装缩放。最后停在峰，后续开火帧由 DrawFire 首句 Hide 清掉。</summary>
        private static void AssertIdleGlow(PrismFxPainter painter)
        {
            MeshFilter pillar = null;
            MeshRenderer mirror = null;
            foreach (var mf in UnityEngine.Object.FindObjectsOfType<MeshFilter>())
                if (mf.gameObject.name == "PillarGlow") pillar = mf;
            foreach (var mr in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                if (mr.gameObject.name == "MirrorGlow") mirror = mr;
            Assert(pillar != null, "待机能量柱辉光节点应存在");

            painter.Breathe(1.5f, 0f);                               // 谷
            var trough = pillar.GetComponent<MeshRenderer>().sharedMaterial.GetColor("_Color").a;
            Assert(pillar.sharedMesh.vertexCount == 7 * 8, "待机谷值的能量柱辉光应为 7 点 ribbon，实际顶点 " + pillar.sharedMesh.vertexCount);
            Assert(trough < 0.5f, "待机谷值辉光透明度应明显低，实际 " + trough);

            painter.Breathe(0.5f, 0f);                               // 峰
            var peak = pillar.GetComponent<MeshRenderer>().sharedMaterial.GetColor("_Color").a;
            Assert(pillar.sharedMesh.vertexCount == 7 * 8, "待机峰值的能量柱辉光应为 7 点 ribbon，实际顶点 " + pillar.sharedMesh.vertexCount);
            Assert(peak - trough > 0.3f, "待机呼吸峰谷透明度差应 > 0.3，实际 峰 " + peak + " 谷 " + trough);
            Assert(mirror != null && mirror.gameObject.activeInHierarchy, "待机镜面辉光片应可见");
            Assert(Mathf.Abs(mirror.bounds.extents.x * 2f - PrismFxGeo.MirrorGlowD * Scale) < 0.02f,
                "镜面辉光片直径应为 " + PrismFxGeo.MirrorGlowD * Scale + "（随安装缩放），实际 " + mirror.bounds.extents.x * 2f);
        }

        /// <summary>画一帧光波终态并断言其世界外缘半径 = 期望值（MeshRenderer.bounds 的 x / z 半长）。</summary>
        private static void AssertWaveRadius(PrismFxPainter painter, Vector3 target, Vector3 feet,
            List<Vector3> sup, List<Vector3> diff, float expected)
        {
            painter.DrawFire(target, feet, sup, sup.Count, diff, 0.16f + 0.70f, 1f);
            MeshRenderer wave = null;
            foreach (var mr in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                if (mr.gameObject.name == "Wave" && mr.gameObject.activeInHierarchy) wave = mr;
            Assert(wave != null, "光波终态应可见（wp=1）");
            var r = wave.bounds.extents.x;
            Assert(Mathf.Abs(r - expected) < 0.05f, "光波外缘半径应为 " + expected + "（=判定半径），实际 " + r.ToString("F3"));
            Assert(Mathf.Abs(wave.bounds.extents.z - expected) < 0.05f, "光波外缘 z 半径应为 " + expected + "，实际 " + wave.bounds.extents.z.ToString("F3"));
        }

        /// <summary>几何断言：任一不符抛 Exception（批处理退出码 1）。</summary>
        internal static void AssertGeometry()
        {
            // Ribbon：每点 8 顶点、每段 36 索引；索引上界随点数成立
            var pts = PrismFxGeo.Line(new Vector3(0f, 3.95f, 0f), new Vector3(4.6f, 0.9f, -0.6f), 16);
            Assert(pts.Count == 17, "Line 17 点，实际 " + pts.Count);
            Assert((pts[0] - new Vector3(0f, 3.95f, 0f)).magnitude < 1e-5f && (pts[16] - new Vector3(4.6f, 0.9f, -0.6f)).magnitude < 1e-5f, "Line 首尾必须等于 a/b");
            var ribbon = TeslaFxGeo.Ribbon(null, pts, new Vector3(0f, 8f, -11f), 0.1f, 0.05f);
            Assert(ribbon.vertexCount == 17 * 8, "Ribbon 顶点 " + ribbon.vertexCount + " ≠ " + 17 * 8);
            var idx = ribbon.triangles;
            Assert(idx.Length == 16 * 36, "Ribbon 索引 " + idx.Length + " ≠ " + 16 * 36);
            var maxIdx = 0;
            foreach (var i in idx) if (i > maxIdx) maxIdx = i;
            Assert(maxIdx < ribbon.vertexCount, "Ribbon 索引越界 " + maxIdx + " ≥ " + ribbon.vertexCount);

            // Ring：中心扇 + (rings−1) 层四边条；顶点 alpha 内 0 → 峰 → 外 0
            var ring = PrismFxGeo.Ring(4, 32, 0.72f);
            Assert(ring.vertexCount == 1 + 4 * 32, "Ring 顶点 " + ring.vertexCount + " ≠ " + (1 + 4 * 32));
            Assert(ring.triangles.Length == (32 + 3 * 32 * 2) * 3, "Ring 三角形索引 " + ring.triangles.Length + " ≠ " + (32 + 3 * 32 * 2) * 3);
            var col = ring.colors;
            var rv = ring.vertices;
            Assert(col[0].a < 0.02f, "Ring 中心 alpha 应为 0，实际 " + col[0].a);
            Assert(col[1].a < 0.02f, "Ring 内侧（r=0.25）应在窗外 alpha 0，实际 " + col[1].a);
            Assert(col[col.Length - 1].a < 0.02f, "Ring 外圈 alpha 应为 0，实际 " + col[col.Length - 1].a);
            var best = 1; var bestA = 0f;
            for (var i = 1; i < col.Length; i++) if (col[i].a > bestA) { bestA = col[i].a; best = i; }
            Assert(bestA > 0.7f, "Ring 峰值 alpha 应 > 0.7（4 层采样 0.75 处 ≈ 0.79），实际 " + bestA);
            Assert(Mathf.Abs(rv[best].magnitude * 2f - 0.72f) < 0.05f, "Ring 峰值应落在 innerRatio 附近，实际直径 " + rv[best].magnitude * 2f);
            Assert(Mathf.Abs(rv[rv.Length - 1].magnitude * 2f - 1f) < 0.01f, "Ring 外圈直径应为 1，实际 " + rv[rv.Length - 1].magnitude * 2f);

            // Jitter：首尾不动，内部点位移 ≤ amp
            var jit = PrismFxGeo.Jitter(pts, new System.Random(7), 0.02f);
            Assert(jit.Count == pts.Count, "Jitter 不改点数");
            Assert((jit[0] - pts[0]).magnitude < 1e-6f && (jit[jit.Count - 1] - pts[pts.Count - 1]).magnitude < 1e-6f, "Jitter 首尾必须不动");
            for (var i = 1; i < jit.Count - 1; i++)
                Assert((jit[i] - pts[i]).magnitude <= 0.02f + 1e-5f, "Jitter 第 " + i + " 点位移超幅 " + (jit[i] - pts[i]).magnitude);
        }

        private static GameObject Tower(GameObject prefab, Vector3 pos, float yaw)
        {
            var t = UnityEngine.Object.Instantiate(prefab);
            t.name = "PrismTower";
            t.transform.position = pos;
            t.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            t.transform.localScale = Vector3.one * Scale;
            EGPrismMaterials.Apply(t);
            return t;
        }

        private static void Zombie(Material mat, Vector3 feet, float s)
        {
            var c = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            DestroyImmediate(c.GetComponent<Collider>());
            c.transform.position = feet + Vector3.up * 0.85f * s;
            c.transform.localScale = new Vector3(0.45f * s, 0.85f * s, 0.45f * s);
            c.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static RectInt Screen(Camera cam, Vector3 world)
        {
            var p = cam.WorldToScreenPoint(world);
            return new RectInt(Mathf.RoundToInt(p.x), Mathf.RoundToInt(H - p.y), 0, 0);
        }

        private static RectInt Crop(RectInt at, int w, int h) =>
            new RectInt(Mathf.Clamp(at.x - w / 2, 0, W - w), Mathf.Clamp(at.y - h / 2, 0, H - h), w, h);

        private static RectInt Union(RectInt a, RectInt b, int margin)
        {
            var x0 = Mathf.Max(0, Mathf.Min(a.x, b.x) - margin);
            var y0 = Mathf.Max(0, Mathf.Min(a.y, b.y) - margin);
            var x1 = Mathf.Min(W, Mathf.Max(a.x, b.x) + margin);
            var y1 = Mathf.Min(H, Mathf.Max(a.y, b.y) + margin);
            return new RectInt(x0, y0, x1 - x0, y1 - y0);
        }

        private static void Render(Camera cam, RenderTexture rt, string path, int x, int y, int w, int h)
        {
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(x, H - y - h, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            DestroyImmediate(tex);
        }

        private static void Render(Camera cam, RenderTexture rt, string path, RectInt r) => Render(cam, rt, path, r.x, r.y, r.width, r.height);

        private static void Line(Vector3 pos, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = pos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private static Material Lit(Shader lit, Color c, float metallic, float smooth)
        {
            var m = new Material(lit);
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smooth);
            return m;
        }

        private static void Assert(bool ok, string msg)
        {
            if (!ok) throw new Exception("[FxSelfTest] FAIL " + msg);
        }

        private static void DestroyImmediate(UnityEngine.Object o)
        {
            if (o != null) UnityEngine.Object.DestroyImmediate(o);
        }
    }
}
