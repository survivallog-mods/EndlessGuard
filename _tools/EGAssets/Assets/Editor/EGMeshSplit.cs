using System.Collections.Generic;
using UnityEngine;

namespace EGAssets
{
    /// <summary>按 root 空间的三角形质心 y 把一个网格切成上下两份。输出非索引网格，顶点烘焙到 root 空间
    /// （去掉源变换，切出来的节点局部变换为 identity），保留 position / normal（逆转置）/ tangent / uv。
    /// 用途：Ska-Ara 光棱塔的 1002（上部组件）/ 1003（透明件）各是一整个子网格，镜组与固定环 / 玻璃柱混在一起，
    /// 在镜组底切开才能让镜组独立旋转。</summary>
    internal static class EGMeshSplit
    {
        /// <returns>[lower, upper]；质心 y &lt; 阈值入 lower，否则入 upper。</returns>
        internal static Mesh[] SplitByY(Mesh src, Matrix4x4 toRoot, float y, string lowerName, string upperName)
        {
            var verts = src.vertices;
            var norms = src.normals;
            var tans = src.tangents;
            var uvs = src.uv;
            var hasN = norms != null && norms.Length == verts.Length;
            var hasT = tans != null && tans.Length == verts.Length;
            var hasU = uvs != null && uvs.Length == verts.Length;
            var normalMat = toRoot.inverse.transpose;

            var lo = new Builder(lowerName);
            var hi = new Builder(upperName);
            for (var s = 0; s < src.subMeshCount; s++)
            {
                var tris = src.GetTriangles(s);
                for (var i = 0; i < tris.Length; i += 3)
                {
                    var ia = tris[i]; var ib = tris[i + 1]; var ic = tris[i + 2];
                    var a = toRoot.MultiplyPoint3x4(verts[ia]);
                    var b = toRoot.MultiplyPoint3x4(verts[ib]);
                    var c = toRoot.MultiplyPoint3x4(verts[ic]);
                    var dst = (a.y + b.y + c.y) / 3f < y ? lo : hi;
                    dst.Add(a, b, c, ia, ib, ic, hasN, hasT, hasU, norms, tans, uvs, normalMat, toRoot);
                }
            }
            return new[] { lo.Finish(), hi.Finish() };
        }

        private sealed class Builder
        {
            private readonly string _name;
            private readonly List<Vector3> _v = new List<Vector3>();
            private readonly List<Vector3> _n = new List<Vector3>();
            private readonly List<Vector4> _t = new List<Vector4>();
            private readonly List<Vector2> _u = new List<Vector2>();
            private int _tris;

            internal Builder(string name) { _name = name; }

            internal void Add(Vector3 a, Vector3 b, Vector3 c, int ia, int ib, int ic,
                bool hasN, bool hasT, bool hasU, Vector3[] norms, Vector4[] tans, Vector2[] uvs, Matrix4x4 normalMat, Matrix4x4 toRoot)
            {
                _v.Add(a); _v.Add(b); _v.Add(c);
                _tris++;
                foreach (var k in new[] { ia, ib, ic })
                {
                    _n.Add(hasN ? normalMat.MultiplyVector(norms[k]).normalized : Vector3.up);
                    if (hasT)
                    {
                        var t = tans[k];
                        var tv = toRoot.MultiplyVector(new Vector3(t.x, t.y, t.z)).normalized;
                        _t.Add(new Vector4(tv.x, tv.y, tv.z, t.w));
                    }
                    else _t.Add(new Vector4(1f, 0f, 0f, 1f));
                    _u.Add(hasU ? uvs[k] : Vector2.zero);
                }
            }

            internal Mesh Finish()
            {
                var m = new Mesh { name = _name };
                m.SetVertices(_v);
                m.SetNormals(_n);
                m.SetTangents(_t);
                m.SetUVs(0, _u);
                var idx = new int[_v.Count];
                for (var i = 0; i < idx.Length; i++) idx[i] = i;
                m.SetTriangles(idx, 0);
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
