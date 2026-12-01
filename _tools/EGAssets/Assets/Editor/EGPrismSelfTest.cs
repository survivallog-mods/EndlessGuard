using System;
using System.Collections.Generic;
using SurvivalLog.ModShared;
using UnityEditor;
using UnityEngine;

namespace EGAssets
{
    /// <summary>光棱塔特效离线自测：几何断言 + 标定相机出审核图。几何断言对 PrismFxGeo 的每个网格生成函数钉死顶点数 /
    /// 索引数（线圈踩过的坑：数组按每段 24 个分配、实际 36 个，进游戏才炸）。</summary>
    internal static class EGPrismSelfTest
    {
        internal static void Run()
        {
            AssertGeometry();
            Debug.Log("[FxSelfTest] PASS geometry");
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
            Assert(col[0].a < 0.02f, "Ring 中心 alpha 应为 0，实际 " + col[0].a);
            Assert(col[1].a > 0.9f, "Ring 内圈 alpha 应接近 1，实际 " + col[1].a);
            Assert(col[col.Length - 1].a < 0.02f, "Ring 外圈 alpha 应为 0，实际 " + col[col.Length - 1].a);
            var rv = ring.vertices;
            Assert(Mathf.Abs(rv[1].magnitude * 2f - 0.72f) < 0.01f, "Ring 内圈半径应为 0.36（直径 1 的 72%），实际 " + rv[1].magnitude);
            Assert(Mathf.Abs(rv[rv.Length - 1].magnitude * 2f - 1f) < 0.01f, "Ring 外圈直径应为 1，实际 " + rv[rv.Length - 1].magnitude * 2f);

            // Jitter：首尾不动，内部点位移 ≤ amp
            var jit = PrismFxGeo.Jitter(pts, new System.Random(7), 0.02f);
            Assert(jit.Count == pts.Count, "Jitter 不改点数");
            Assert((jit[0] - pts[0]).magnitude < 1e-6f && (jit[jit.Count - 1] - pts[pts.Count - 1]).magnitude < 1e-6f, "Jitter 首尾必须不动");
            for (var i = 1; i < jit.Count - 1; i++)
                Assert((jit[i] - pts[i]).magnitude <= 0.02f + 1e-5f, "Jitter 第 " + i + " 点位移超幅 " + (jit[i] - pts[i]).magnitude);
        }

        private static void Assert(bool ok, string msg)
        {
            if (!ok) throw new Exception("[FxSelfTest] FAIL " + msg);
        }
    }
}
