using System;
using System.Collections.Generic;
using UnityEngine;

namespace SurvivalLog.ModShared
{
    /// <summary>
    /// 光棱塔特效绘制器（mod 运行时与 Unity 离线自测共用同一份源码；改外观先过 EGPrismSelfTest 出图自审）。
    /// 待机（Breathe）：能量柱辉光 + 镜面辉光片 2 s 周期呼吸（additive 自发光——暗玻璃上只改反照率看不出变化，实机证实），
    /// 玻璃材质 _BaseColor 同步呼吸。开火（DrawFire，phase = 0.5 s 归一）：
    /// 0~0.16 充能（竖直细光束自底座升到出射点 + 塔顶闪白）→ 0.16~0.70 主光束（三层直线、随支援数增粗）+ 支援光束
    ///（各支援塔镜组 → 主塔镜组，主光束宽度 ×(1+0.15N)、亮度 +8%/档）+ 命中闪白 → 支援 ≥2 时冲击光波（贴地、外缘半径
    /// 0.35 s 由 0.2 格扩到判定半径（PrismFxGeo.DiffusionRadius））与散射光束
    ///（命中点 → 每个扩散目标）→ 0.70~1.0 收束（核心先收、辉光淡出）。
    /// 主塔统一画全部元素；锚点（出射点 / 支援起点高度）在本类内按模型变换算，调用方只给世界坐标的逻辑位。
    /// </summary>
    public sealed class PrismFxPainter
    {
        private const float ChargeEnd = 0.16f;     // 0.08 s / 0.5 s
        private const float MainEnd = 0.70f;       // (0.08+0.27) s / 0.5 s
        private const float WaveSpan = 0.70f;      // 0.35 s / 0.5 s
        private const float ScatterSpan = 0.24f;   // 0.12 s / 0.5 s

        private static readonly Color GlowColor = new Color(0.847f, 0.753f, 0.941f, 0.45f);    // #D8C0F0
        private static readonly Color MidColor = new Color(0.910f, 0.816f, 1f, 0.85f);        // #E8D0FF
        private static readonly Color CoreColor = new Color(0.984f, 0.898f, 1f, 1f);          // #FBE5FF
        private static readonly Color SupportColor = new Color(0.784f, 0.627f, 0.941f, 0.85f); // #C8A0F0
        private static readonly Color WaveColor = new Color(0.847f, 0.753f, 0.941f, 0.7f);    // #D8C0F0

        private readonly PrismFxRig _rig;
        private readonly PrismFxRig.Elem _main, _charge, _pillar;
        private readonly PrismFxRig.Elem[] _scatter = new PrismFxRig.Elem[PrismFxGeo.MaxSupport];
        private readonly MeshFilter[] _support = new MeshFilter[PrismFxGeo.MaxSupport];
        private readonly MeshRenderer _topFlash, _hitFlash, _wave, _mirrorGlow;
        private readonly MeshRenderer[] _scatterFlash = new MeshRenderer[PrismFxGeo.MaxSupport];
        private readonly List<Vector3> _pts = new List<Vector3>();
        private readonly System.Random _rng = new System.Random(977);

        public PrismFxPainter(Transform model, Material core, Material glow, Material ring)
        {
            var r = _rig = new PrismFxRig(model, core, glow, ring);
            _main = r.NewElem("Main", GlowColor, MidColor, CoreColor);
            _charge = r.NewElem("Charge", GlowColor, MidColor, CoreColor);
            _pillar = r.NewElem("Pillar", GlowColor, MidColor, CoreColor);
            for (var i = 0; i < _scatter.Length; i++)
            {
                _scatter[i] = r.NewElem("Scatter" + i, Alpha(SupportColor, 0.5f), Alpha(SupportColor, 0.8f), CoreColor);
                _support[i] = r.NewRibbon("Support" + i, SupportColor);
            }
            var disc = TeslaFxMeshes.Disc(6, 32);
            _topFlash = r.NewDisc("TopFlash", disc, Color.white, true);
            _hitFlash = r.NewDisc("HitFlash", disc, Color.white, true);
            for (var i = 0; i < _scatterFlash.Length; i++) _scatterFlash[i] = r.NewDisc("ScatterFlash" + i, disc, Color.white, true);
            _wave = r.NewDisc("Wave", PrismFxGeo.Ring(16, 40, 0.88f), WaveColor);   // 亮环贴外缘：看到的环 ≈ 当前半径
            _mirrorGlow = r.NewDisc("MirrorGlow", disc, Alpha(GlowColor, 0.38f));  // 非 overlay：被墙体 / 躯干正常遮挡
            Hide();
        }

        // ───────────────────────── 帧绘制 ─────────────────────────

        /// <summary>待机呼吸（2 s 周期；警戒时幅度 +50%）：① 玻璃材质 _BaseColor 亮度 [0.8, 1.0]（保留 alpha）；
        /// ② 能量柱辉光 + 镜面辉光片的透明度同步起伏。开火帧由 DrawFire 首句 Hide 清掉。</summary>
        public void Breathe(float t, float alert)
        {
            var s = 0.5f * (1f - Mathf.Sin(2f * Mathf.PI * t / 2f));   // 0=峰 1=谷
            var depth = 1f + 0.5f * alert;
            var k = 1f - 0.2f * s * depth;
            var glass = _rig.Glass;
            for (var i = 0; i < glass.Count; i++)
            {
                var m = glass[i];
                if (m == null) continue;
                var c = m.GetColor("_BaseColor");
                c.r = c.g = c.b = k;
                m.SetColor("_BaseColor", c);
            }

            var model = _rig.Model;
            if (model == null) return;
            var a = Mathf.Clamp(0.85f - 0.6f * s * depth, 0.05f, 0.9f);
            _pts.Clear();
            _pts.AddRange(PrismFxGeo.Line(model.TransformPoint(new Vector3(0f, PrismFxGeo.PillarY0, 0f)),
                model.TransformPoint(new Vector3(0f, PrismFxGeo.PillarY1, 0f)), 6));
            Put(_pillar, _pts, PrismFxGeo.PillarGlowW, PrismFxGeo.PillarGlowW * 0.5f, PrismFxGeo.PillarGlowW * 0.2f,
                a / GlowColor.a, 1f);
            _pillar.CoreMat.SetColor("_Color", Alpha(CoreColor, a));       // 核心也呼吸（光束的核心恒亮）

            var cam = TeslaFxRig.ActiveCamera();
            _mirrorGlow.gameObject.SetActive(true);
            _mirrorGlow.transform.SetPositionAndRotation(model.TransformPoint(new Vector3(0f, PrismFxGeo.MirrorY, 0f)),
                cam != null ? cam.transform.rotation : Quaternion.identity);
            _mirrorGlow.transform.localScale = Vector3.one * (PrismFxGeo.MirrorGlowD * model.lossyScale.y);
            _mirrorGlow.sharedMaterial.SetColor("_Color", Alpha(GlowColor, Mathf.Clamp(0.38f - 0.28f * s * depth, 0.04f, 0.5f)));
        }

        /// <summary>开火一帧。target = 主目标躯干中心；targetFeet = 主目标脚位（光波贴地用）；supportFrom = 各支援塔逻辑位
        ///（贴地，本类内抬到镜组高度）；supportTo = 各支援光束的终点逻辑位（接力支援才给：它连着的那座塔；缺省 = 本塔出射点）；
        /// diffusionTargets = 各扩散目标躯干中心；phase = 0..1；t = 流逝时间。</summary>
        public void DrawFire(Vector3 target, Vector3 targetFeet, IList<Vector3> supportFrom, int supportCount,
            IList<Vector3> diffusionTargets, float phase, float t, IList<Vector3> supportTo = null)
        {
            Hide();
            var model = _rig.Model;
            if (model == null) return;
            var cam = TeslaFxRig.ActiveCamera();
            var camPos = TeslaFxRig.CamPos();
            var rot = cam != null ? cam.transform.rotation : Quaternion.identity;
            var emit = model.TransformPoint(new Vector3(0f, PrismFxGeo.EmitY, 0f));
            var px = _rig.PixelSizeAt(emit);
            var bs = PrismFxGeo.BeamScaleOf(supportCount);

            if (phase < ChargeEnd)
            {
                var k = phase / ChargeEnd;
                var basePt = model.TransformPoint(new Vector3(0f, 0.05f, 0f));
                var tip = Vector3.Lerp(basePt, emit, k);
                _pts.Clear();
                _pts.AddRange(PrismFxGeo.Line(basePt, tip, 12));
                Put(_charge, _pts, PrismFxGeo.Width(PrismFxGeo.CoreW * 1.33f, 1f), PrismFxGeo.Width(PrismFxGeo.CoreW * 0.67f, 1f),
                    PrismFxGeo.Width(PrismFxGeo.CoreW * 0.4f, 1f), 0.9f, 1f);
                Flash(_topFlash, emit, 0.12f * model.lossyScale.y, 0.9f, rot);
                return;
            }

            var fade = phase <= MainEnd ? 1f : 1f - (phase - MainEnd) / (1f - MainEnd);
            var coreFade = phase <= MainEnd ? 1f : Mathf.Clamp01(1f - (phase - MainEnd) / 0.15f);
            _pts.Clear();
            var lum = 1f + 0.08f * supportCount;                   // 亮度 +8%/档（spec §5.2），alpha 封顶 1
            _pts.AddRange(PrismFxGeo.Jitter(PrismFxGeo.Line(emit, target, 14), _rng, px));
            Put(_main, _pts, PrismFxGeo.Width(PrismFxGeo.GlowW, bs), PrismFxGeo.Width(PrismFxGeo.MidW, bs),
                PrismFxGeo.Width(PrismFxGeo.CoreW, bs), fade * lum, coreFade);

            var coreLocal = PrismFxGeo.Width(PrismFxGeo.CoreW, bs);
            var lift = Vector3.up * (PrismFxGeo.MirrorY * model.lossyScale.y);
            var supW = _rig.Width(coreLocal, 2f);
            for (var i = 0; i < _support.Length; i++)
            {
                var mf = _support[i];
                if (i >= supportCount || supportFrom == null || i >= supportFrom.Count)
                {
                    mf.sharedMesh.Clear();
                    continue;
                }
                _pts.Clear();
                var relay = supportTo != null && i < supportTo.Count && !float.IsNaN(supportTo[i].y);   // 接力：终点是它连着的那座塔
                _pts.AddRange(PrismFxGeo.Jitter(PrismFxGeo.Line(supportFrom[i] + lift, relay ? supportTo[i] + lift : emit, 10), _rng, px));
                TeslaFxGeo.Ribbon(mf.sharedMesh, _pts, camPos, supW, supW);
            }

            Flash(_hitFlash, target, 0.35f * bs, 0.95f * fade, rot);

            if (supportCount < 2) return;
            var wp = (phase - ChargeEnd) / WaveSpan;
            if (wp >= 0f && wp <= 1f)
            {
                var rad = Mathf.Lerp(0.2f, PrismFxGeo.DiffusionRadius, wp);   // 外缘半径 = 当前判定半径
                _wave.gameObject.SetActive(true);
                _wave.transform.SetPositionAndRotation(targetFeet + Vector3.up * 0.04f, Quaternion.Euler(90f, 0f, 0f));
                _wave.transform.localScale = new Vector3(rad * 2f, rad * 2f, 1f);   // Ring 是单位直径网格：缩放 = 直径
                _wave.sharedMaterial.SetColor("_Color", Alpha(WaveColor, WaveColor.a * (1f - wp)));
            }
            var sp = (phase - ChargeEnd) / ScatterSpan;
            if (sp < 0f || sp > 1f || diffusionTargets == null) return;
            var a = 1f - sp;
            var scatterLocal = PrismFxGeo.Width(PrismFxGeo.CoreW * 0.3f, bs);
            for (var i = 0; i < _scatter.Length; i++)
            {
                if (i >= diffusionTargets.Count)
                {
                    _scatter[i].Clear();
                    _scatterFlash[i].gameObject.SetActive(false);
                    continue;
                }
                var p = diffusionTargets[i];
                _pts.Clear();
                _pts.AddRange(PrismFxGeo.Line(target, p, 8));
                Put(_scatter[i], _pts, scatterLocal * 2.5f, scatterLocal * 1.6f, scatterLocal, a, 1f);
                Flash(_scatterFlash[i], p, 0.12f, 0.9f * a, rot);
            }
        }

        /// <summary>全部隐藏（网格原地清空，面片失活）。</summary>
        public void Hide()
        {
            _main.Clear();
            _charge.Clear();
            _pillar.Clear();
            for (var i = 0; i < _scatter.Length; i++)
            {
                _scatter[i].Clear();
                _support[i].sharedMesh.Clear();
                _scatterFlash[i].gameObject.SetActive(false);
            }
            _topFlash.gameObject.SetActive(false);
            _hitFlash.gameObject.SetActive(false);
            _wave.gameObject.SetActive(false);
            _mirrorGlow.gameObject.SetActive(false);
        }

        public void Dispose() => _rig.Dispose();

        // ───────────────────────── 内部 ─────────────────────────

        /// <summary>画一条三层直线光束：三层局部宽（随安装缩放，屏幕上不低于最小像素），fade 作用于辉光 / 中带透明度，
        /// coreFade 作用于核心宽度（核心先收）。</summary>
        private void Put(PrismFxRig.Elem e, List<Vector3> pts, float glowLocal, float midLocal, float coreLocal,
            float fade, float coreFade)
        {
            var camPos = TeslaFxRig.CamPos();
            var gs = _rig.Width(glowLocal, 8f);
            var ms = _rig.Width(midLocal, 4f);
            var cs = _rig.Width(coreLocal * coreFade, 2f);
            TeslaFxGeo.Ribbon(e.GlowMesh, pts, camPos, gs, gs);
            TeslaFxGeo.Ribbon(e.MidMesh, pts, camPos, ms, ms);
            TeslaFxGeo.Ribbon(e.CoreMesh, pts, camPos, cs, cs);
            e.GlowMat.SetColor("_Color", Alpha(GlowColor, Mathf.Min(1f, GlowColor.a * fade)));
            e.MidMat.SetColor("_Color", Alpha(MidColor, Mathf.Min(1f, MidColor.a * fade)));
        }

        private void Flash(MeshRenderer mr, Vector3 at, float diameter, float alpha, Quaternion rot)
        {
            if (alpha <= 0.01f) return;
            mr.gameObject.SetActive(true);
            mr.transform.SetPositionAndRotation(at, rot);
            mr.transform.localScale = Vector3.one * diameter;
            mr.sharedMaterial.SetColor("_Color", new Color(1f, 1f, 1f, alpha));
        }

        private static Color Alpha(Color c, float a)
        {
            c.a = a;
            return c;
        }
    }
}
