using System;
using System.Collections.Generic;
using UnityEngine;

namespace SurvivalLog.ModShared
{
    /// <summary>
    /// 光棱塔特效通用几何（mod 运行时与 Unity 离线自测共用同一份源码，保证「本地审的图 = 游戏里画的几何」）。
    /// 只依赖 UnityEngine 核心类型，不依赖 interop / 游戏类型。块级 namespace：自测工程 Unity 侧为 C# 9。
    /// 模型锚点 = 光棱塔 prefab 局部坐标：高 4.2 m、根在原点、+Y 向上（按 dae 子网格区间实测，DumpParts 校准）。
    /// </summary>
    public static class PrismFxGeo
    {
        /// <summary>归一总高（m，模型局部）。</summary>
        public const float TowerH = 4.2f;
        /// <summary>镜组中心（MirrorFrame 2.899~4.200 的中点，DumpParts 实测）/ 光束出射点（镜片顶 4.143 下方）。</summary>
        public const float MirrorY = 3.55f;
        public const float EmitY = 3.95f;
        /// <summary>玻璃柱底 / 顶（PillarGlass 0.630~2.019，DumpParts 实测）。</summary>
        public const float PillarY0 = 0.63f;
        public const float PillarY1 = 2.02f;
        /// <summary>主光束三层宽度（占塔高比例）：辉光 8% / 中带 4% / 核心 1.5%。</summary>
        public const float GlowW = 0.08f;
        public const float MidW = 0.04f;
        public const float CoreW = 0.015f;
        /// <summary>增粗：与 mod 侧 PrismForwardMath.ThickStep / MaxSupport 同值（共享源码不能引用 mod 程序集，两处须同步改）。</summary>
        public const float ThickStep = 0.15f;
        public const int MaxSupport = 8;

        /// <summary>待机能量柱辉光宽度（模型局部）：罩住整圈玻璃杆（PillarGlass xz 外径 0.75）。</summary>
        public const float PillarGlowW = 0.74f;
        /// <summary>待机镜面辉光片直径（模型局部）：MirrorGlass 外径 1.5。</summary>
        public const float MirrorGlowD = 1.5f;

        /// <summary>扩散判定半径（格 = 世界单位）：冲击光波终态的外缘半径。与 mod 侧 PrismForwardMath.DiffusionRadius 同值
        ///（共享源码不能引用 mod 程序集，两处须同步改）。</summary>
        public const float DiffusionRadius = 2f;

        /// <summary>主光束宽度倍率：1 + 0.15N（N 夹到 0..8）。</summary>
        public static float BeamScaleOf(int supportCount) =>
            1f + ThickStep * Mathf.Clamp(supportCount, 0, MaxSupport);

        /// <summary>占塔高比例 × 增粗倍率 → 模型局部宽度。</summary>
        public static float Width(float ratio, float beamScale) => ratio * TowerH * beamScale;

        /// <summary>直线细分：a→b 共 seg+1 点（首尾精确等于 a / b）。</summary>
        public static List<Vector3> Line(Vector3 a, Vector3 b, int seg)
        {
            var pts = new List<Vector3>(seg + 1);
            for (var i = 0; i <= seg; i++) pts.Add(Vector3.Lerp(a, b, (float)i / seg));
            return pts;
        }

        /// <summary>横向微抖：内部点沿垂直于光束的两个方向随机位移（合位移 ≤ amp），首尾不动，两端幅度归零——
        /// 直线光束的「能量感」，不是折线。amp 取 1 像素对应的世界尺寸。</summary>
        public static List<Vector3> Jitter(List<Vector3> pts, System.Random rng, float amp)
        {
            var o = new List<Vector3>(pts.Count);
            if (pts.Count < 3)
            {
                o.AddRange(pts);
                return o;
            }
            var dir = (pts[pts.Count - 1] - pts[0]).normalized;
            var p1 = Vector3.Cross(dir, Vector3.up);
            if (p1.sqrMagnitude < 1e-4f) p1 = Vector3.Cross(dir, Vector3.right);
            p1.Normalize();
            var p2 = Vector3.Cross(dir, p1).normalized;
            const float k = 0.7071f;                                  // 两分量各乘 1/√2：合位移上限恰为 amp
            for (var i = 0; i < pts.Count; i++)
            {
                if (i == 0 || i == pts.Count - 1)
                {
                    o.Add(pts[i]);
                    continue;
                }
                var a = amp * Mathf.Sin(Mathf.PI * i / (pts.Count - 1));
                o.Add(pts[i] + p1 * (TeslaFxGeo.Range(rng, -a, a) * k) + p2 * (TeslaFxGeo.Range(rng, -a, a) * k));
            }
            return o;
        }

        /// <summary>光波环的半宽（直径单位）：alpha 在 innerRatio±RingHalfWidth 之外为 0。</summary>
        public const float RingHalfWidth = 0.12f;

        /// <summary>冲击光波：直径 1 的环，顶点色 alpha 以 innerRatio 为峰、向内外各 RingHalfWidth 线性衰减到 0（中心与外缘全透明）。
        /// 结构同 TeslaFxMeshes.Disc（中心扇 + rings−1 层四边条，半径均匀）：顶点 1 + rings×seg，三角形索引 (seg + (rings−1)×seg×2)×3。</summary>
        public static Mesh Ring(int rings, int seg, float innerRatio)
        {
            var verts = new List<Vector3>();
            var colors = new List<Color>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            verts.Add(Vector3.zero);
            colors.Add(new Color(1f, 1f, 1f, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));
            for (var r = 1; r <= rings; r++)
            {
                var t = (float)r / rings;
                var rad = t * 0.5f;
                var a = Mathf.Clamp01(1f - Mathf.Abs(t - innerRatio) / RingHalfWidth);
                for (var i = 0; i < seg; i++)
                {
                    var ang = Mathf.PI * 2f * i / seg;
                    verts.Add(new Vector3(Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad, 0f));
                    colors.Add(new Color(1f, 1f, 1f, a));
                    uvs.Add(new Vector2(0.5f, 0.5f));
                }
            }
            for (var i = 0; i < seg; i++)
            {
                tris.Add(0);
                tris.Add(1 + i);
                tris.Add(1 + (i + 1) % seg);
            }
            for (var r = 0; r < rings - 1; r++)
            {
                for (var i = 0; i < seg; i++)
                {
                    var a = 1 + r * seg + i;
                    var b = 1 + r * seg + (i + 1) % seg;
                    var c = 1 + (r + 1) * seg + (i + 1) % seg;
                    var d = 1 + (r + 1) * seg + i;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(a); tris.Add(c); tris.Add(d);
                }
            }
            var m = new Mesh { name = "PrismRing" };
            m.vertices = verts.ToArray();
            m.colors = colors.ToArray();
            m.uv = uvs.ToArray();
            m.triangles = tris.ToArray();
            m.RecalculateBounds();
            return m;
        }
    }
}
