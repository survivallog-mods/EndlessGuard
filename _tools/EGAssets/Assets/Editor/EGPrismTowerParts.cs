using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EGAssets
{
    /// <summary>打印光棱塔 prefab 各 Renderer 的世界包围盒与按高度的最大半径（prefab 已归一到 4.2 m 高、根在原点），
    /// 用于校准特效锚点（镜组中心 / 出射点）与罩体尺寸。</summary>
    internal static class EGPrismTowerParts
    {
        /// <summary>诊断：打印 Unity 导入后的 dae 层级（节点 / 组件 / 材质 / 顶点数 / 局部变换），用于核对接入假设。</summary>
        internal static void DumpImport()
        {
            var dae = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PrismTowerExternal/model.dae");
            if (dae == null) { Debug.LogError("[Parts] dae missing"); return; }
            var inst = Object.Instantiate(dae);
            foreach (var tr in inst.GetComponentsInChildren<Transform>(true))
            {
                var r = tr.GetComponent<Renderer>();
                var mf = tr.GetComponent<MeshFilter>();
                var mats = r != null && r.sharedMaterials != null ? string.Join(",", r.sharedMaterials.Select(m => m != null ? m.name : "null").ToArray()) : "-";
                Debug.Log("[Parts] node " + tr.name
                    + " pos=" + tr.localPosition.ToString("F4") + " scale=" + tr.localScale.ToString("F4") + " rot=" + tr.localEulerAngles.ToString("F1")
                    + " verts=" + (mf != null && mf.sharedMesh != null ? mf.sharedMesh.vertexCount : 0)
                    + " subMeshes=" + (mf != null && mf.sharedMesh != null ? mf.sharedMesh.subMeshCount : 0)
                    + " mats=" + mats
                    + " parent=" + (tr.parent != null ? tr.parent.name : "null"));
            }
            Object.DestroyImmediate(inst);
        }

        internal static void Dump()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PrismTowerBundle/PrismTowerExt.prefab");
            if (prefab == null) { Debug.LogError("[Parts] prefab missing"); return; }
            var inst = Object.Instantiate(prefab);
            inst.transform.position = Vector3.zero;
            foreach (var r in inst.GetComponentsInChildren<Renderer>())
            {
                var b = r.bounds;
                var mesh = r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                var vc = mesh != null ? mesh.vertexCount : 0;
                Debug.Log("[Parts] " + r.gameObject.name
                    + " min=(" + b.min.x.ToString("F3") + "," + b.min.y.ToString("F3") + "," + b.min.z.ToString("F3") + ")"
                    + " max=(" + b.max.x.ToString("F3") + "," + b.max.y.ToString("F3") + "," + b.max.z.ToString("F3") + ")"
                    + " verts=" + vc + " tris=" + (mesh != null ? mesh.triangles.Length / 3 : 0)
                    + " mat=" + (r.sharedMaterial != null ? r.sharedMaterial.name : "null")
                    + " parent=" + (r.transform.parent != null ? r.transform.parent.name : "null"));
                if (mesh == null || vc == 0) continue;
                var mv = mesh.vertices;
                var l2w = r.transform.localToWorldMatrix;
                var bands = new float[43];
                for (var i = 0; i < mv.Length; i++)
                {
                    var w = l2w.MultiplyPoint3x4(mv[i]);
                    var bi = Mathf.Clamp(Mathf.RoundToInt(w.y / 0.1f), 0, 42);
                    var rad = Mathf.Sqrt(w.x * w.x + w.z * w.z);
                    if (rad > bands[bi]) bands[bi] = rad;
                }
                var sb = new System.Text.StringBuilder("[Parts] radius-by-height " + r.gameObject.name + ":");
                for (var bi = 0; bi < 43; bi++)
                    if (bands[bi] > 0f) sb.Append(" y").Append((bi * 0.1f).ToString("F1")).Append('=').Append(bands[bi].ToString("F2"));
                Debug.Log(sb.ToString());
            }
            Object.DestroyImmediate(inst);
        }
    }
}
