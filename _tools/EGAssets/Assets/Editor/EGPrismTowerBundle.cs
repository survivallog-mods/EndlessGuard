using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace EGAssets
{
    /// <summary>把外部光棱塔（Ska-Ara, CC BY 4.0）打成游戏用 AssetBundle。
    /// 导入 → 归一到 4.2 m 高、根在原点 → 按材质名认三个子网格 → 1002 在 y=2.9、1003 在 y=2.5 切开 →
    /// 镜组框架 + 镜片挂到 MirrorRig 下 → prefab + 占位材质 + Fx 材质 → endlessguard_prism。
    /// 占位材质只做预览，运行时由插件克隆游戏 URP Lit 并绑这些贴图。</summary>
    internal static class PrismTowerBundle
    {
        private const string Ext = "Assets/PrismTowerExternal";
        private const string Dir = "Assets/PrismTowerBundle";
        private const string BundleName = "endlessguard_prism";
        private const string OutDir = "BundleOutput";
        private const float TowerH = 4.20f;
        private const float HeadSplitY = 2.90f;      // 镜组框架底（1002：螺栓环 / 标志环在下，镜组框架在上）
        private const float GlassSplitY = 2.50f;     // 玻璃柱（1.05~1.7）与镜片（3.15~4.14）之间的空档
        private const int PillarGlassTris = 288;     // dae 解析值：1003 下段（玻璃柱）
        private const int MirrorGlassTris = 132;     // dae 解析值：1003 上段（镜片）

        internal static void Build()
        {
            ConfigureTextures();

            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets", "PrismTowerBundle");
            AssetDatabase.Refresh();

            var matBody = MakeMat("EXT_Body", 0.10f, 0.45f, new Color(1.55f, 1.40f, 1.40f), "1001", true);
            var matHead = MakeMat("EXT_Head", 0.70f, 0.74f, new Color(1.08f, 1.08f, 1.08f), "1002", false);
            var matGlass = MakeMat("EXT_Glass", 0.20f, 0.85f, new Color(1f, 1f, 1f, 0.55f), "1003", false);
            var boltShader = Shader.Find("EG/BoltRibbon");
            var discShader = Shader.Find("EG/UnlitAdditive");
            if (boltShader == null || discShader == null)
                throw new Exception("特效 shader 缺失: bolt=" + (boltShader == null) + " disc=" + (discShader == null));
            var fxCore = FXMat("Fx_PrismCore", boltShader, new Color(0.984f, 0.898f, 1f, 1f), 1.4f);
            var fxGlow = FXMat("Fx_PrismGlow", boltShader, new Color(0.847f, 0.753f, 0.941f, 0.45f), 1.5f);
            var fxRing = FXMat("Fx_PrismRing", discShader, new Color(0.847f, 0.753f, 0.941f, 0.7f), 1f);

            var dae = AssetDatabase.LoadAssetAtPath<GameObject>(Ext + "/model.dae");
            if (dae == null) throw new Exception("DAE 未导入: " + Ext + "/model.dae");

            var root = new GameObject("PrismTowerExt");
            var model = Object.Instantiate(dae);
            model.name = "Model";
            model.transform.SetParent(root.transform, false);

            // 归一：均匀缩放到 4.2 m 高（在导入缩放之上乘，不替换）、xz 居中、min y 归 0
            var bounds = CalcBounds(model);
            var k = TowerH / Mathf.Max(bounds.size.y, 1e-4f);
            model.transform.localScale = model.transform.localScale * k;
            model.transform.localPosition = model.transform.localPosition
                                             + new Vector3(-bounds.center.x * k, -bounds.min.y * k, -bounds.center.z * k);

            // 按材质名认角色并改名。注意：Unity 的 Collada 导入把第一个 instance_geometry（1001）的网格挂在导入根自身上
            //（带 unit / up-axis 的缩放与旋转），另两个才是子节点——所以 body 可能就是 model 本身，不能当容器销毁。
            var names = "";
            GameObject body = null, head = null, glass = null;
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                var mn = r.sharedMaterial != null ? r.sharedMaterial.name : "";
                names += r.gameObject.name + ":" + mn + ";";
                var go = r.gameObject;
                if (mn.Contains("1001")) { go.name = "Body"; body = go; }
                else if (mn.Contains("1002")) { go.name = "Head"; head = go; }
                else if (mn.Contains("1003")) { go.name = "Glass"; glass = go; }
            }
            if (body == null || head == null || glass == null)
                throw new Exception("子网格角色不全（需要 1001/1002/1003 三种材质）: " + names);

            var headParts = SplitChild(root, head, HeadSplitY, "HeadLower", "MirrorFrame");
            var glassParts = SplitChild(root, glass, GlassSplitY, "PillarGlass", "MirrorGlass");
            var pillarTris = glassParts[0].GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
            var mirrorTris = glassParts[1].GetComponent<MeshFilter>().sharedMesh.triangles.Length / 3;
            if (pillarTris != PillarGlassTris || mirrorTris != MirrorGlassTris)
                throw new Exception("玻璃件切分面数不符: PillarGlass=" + pillarTris + "(预期 " + PillarGlassTris
                                    + ") MirrorGlass=" + mirrorTris + "(预期 " + MirrorGlassTris + ")——导入结果与 dae 解析不一致");

            // 底座整体烘焙到 root 空间（阈值 +∞：全部入下段），与切出来的节点一样局部变换 identity
            var bodyParts = SplitChild(root, body, float.PositiveInfinity, "Body", "BodyUpper");
            if (bodyParts[1] != null) throw new Exception("底座烘焙不应产生上段");
            if (model != null) Object.DestroyImmediate(model);   // body 就是 model 时已在 SplitChild 内销毁

            var rig = new GameObject("MirrorRig");
            rig.transform.SetParent(root.transform, false);
            headParts[1].transform.SetParent(rig.transform, false);
            glassParts[1].transform.SetParent(rig.transform, false);

            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                var n = r.gameObject.name;
                var isGlass = n == "PillarGlass" || n == "MirrorGlass";
                r.sharedMaterial = n == "Body" ? matBody : isGlass ? matGlass : matHead;
                r.shadowCastingMode = isGlass ? ShadowCastingMode.Off : ShadowCastingMode.On;
                r.receiveShadows = !isGlass;
            }

            var prefabPath = Dir + "/PrismTowerExt.prefab";
            AssetDatabase.DeleteAsset(prefabPath);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();

            MarkBundle(Ext + "/model.dae");
            foreach (var f in Directory.GetFiles(Ext + "/textures", "*", SearchOption.TopDirectoryOnly))
                if (!f.EndsWith(".meta")) MarkBundle(f.Replace('\\', '/'));
            foreach (var m in new[] { "Body", "HeadLower", "MirrorFrame", "PillarGlass", "MirrorGlass" }) MarkBundle(Dir + "/" + m + ".asset");
            foreach (var m in new[] { "EXT_Body", "EXT_Head", "EXT_Glass", "Fx_PrismCore", "Fx_PrismGlow", "Fx_PrismRing" }) MarkBundle(Dir + "/" + m + ".mat");
            MarkBundle(prefabPath);

            var outFull = Path.GetFullPath(OutDir);
            Directory.CreateDirectory(outFull);
            var manifest = BuildPipeline.BuildAssetBundles(outFull,
                BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
            if (manifest == null) throw new Exception("BuildAssetBundles 失败");

            var bundlePath = Path.Combine(outFull, BundleName);
            if (!File.Exists(bundlePath)) throw new Exception("bundle 未生成: " + bundlePath);
            Debug.Log("[EGAssets] bundle=" + bundlePath + " size=" + new FileInfo(bundlePath).Length);
            DumpHierarchy(prefab);
        }

        /// <summary>切分一个带网格的节点：网格烘焙到 root 空间后按阈值分上下两段，各建一个 identity 变换的节点挂到 root 下，
        /// 原节点销毁。没有三角形的一侧返回 null（不建空资产）。</summary>
        private static GameObject[] SplitChild(GameObject root, GameObject src, float y, string lowerName, string upperName)
        {
            var mf = src.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) throw new Exception("子网格无网格: " + src.name);
            var toRoot = root.transform.worldToLocalMatrix * src.transform.localToWorldMatrix;
            var meshes = EGMeshSplit.SplitByY(mf.sharedMesh, toRoot, y, lowerName, upperName);
            var gos = new GameObject[2];
            for (var i = 0; i < 2; i++)
            {
                if (meshes[i].vertexCount == 0)
                {
                    Object.DestroyImmediate(meshes[i]);
                    continue;
                }
                var path = Dir + "/" + meshes[i].name + ".asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(meshes[i], path);
                var go = new GameObject(meshes[i].name);
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = meshes[i];
                go.AddComponent<MeshRenderer>();
                gos[i] = go;
            }
            Object.DestroyImmediate(src);
            return gos;
        }

        private static void DumpHierarchy(GameObject prefab)
        {
            foreach (var r in prefab.GetComponentsInChildren<Renderer>())
            {
                var b = r.bounds;
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                Debug.Log("[EGAssets] part " + r.gameObject.name
                    + " y=" + b.min.y.ToString("F3") + "~" + b.max.y.ToString("F3")
                    + " r=" + Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), Mathf.Abs(b.min.z), Mathf.Abs(b.max.z)).ToString("F3")
                    + " tris=" + mesh.triangles.Length / 3 + " parent=" + r.transform.parent.name);
            }
        }

        private static void ConfigureTextures()
        {
            var dir = new DirectoryInfo(Ext + "/textures");
            foreach (var f in dir.GetFiles("*", SearchOption.TopDirectoryOnly))
            {
                if (f.Extension == ".meta") continue;
                var path = Ext + "/textures/" + f.Name;
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null) continue;
                var isNormal = f.Name.Contains("normal");
                ti.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.sRGBTexture = !isNormal;
                var isAlbedo = f.Name.Contains("albedo");
                ti.maxTextureSize = isAlbedo || isNormal ? 1024 : 512;
                ti.textureCompression = isAlbedo ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Compressed;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
            }
        }

        private static Material MakeMat(string name, float metallic, float gloss, Color tint, string set, bool withNormal)
        {
            var path = Dir + "/" + name + ".mat";
            AssetDatabase.DeleteAsset(path);
            var m = new Material(Shader.Find("Standard")) { name = name };
            m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(Ext + "/textures/01___Default_" + set + "_albedo.jpg"));
            if (withNormal)
            {
                m.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Ext + "/textures/01___Default_" + set + "_normal.png"));
                m.EnableKeyword("_NORMALMAP");
            }
            if (set != "1003")
                m.SetTexture("_OcclusionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Ext + "/textures/01___Default_" + set + "_AO.jpg"));
            m.SetColor("_Color", tint);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Glossiness", gloss);
            m.SetFloat("_OcclusionStrength", 0.35f);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static Material FXMat(string name, Shader shader, Color color, float power)
        {
            var path = Dir + "/" + name + ".mat";
            AssetDatabase.DeleteAsset(path);
            var m = new Material(shader) { name = name };
            m.SetColor("_Color", color);
            m.SetFloat("_Power", power);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        private static void MarkBundle(string path)
        {
            var ai = AssetImporter.GetAtPath(path);
            if (ai == null)
            {
                Debug.LogWarning("[EGAssets] 无 importer: " + path);
                return;
            }
            ai.assetBundleName = BundleName;
            ai.SaveAndReimport();
        }

        private static Bounds CalcBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            var b = rs[0].bounds;
            for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }
    }

    /// <summary>图标渲染与离线自测共用的材质做法（与运行时 PrismTowerModel.ApplyMaterials 同一套参数）：克隆 URP Lit，
    /// 按节点名绑 AssetDatabase 里的贴图。玻璃透明。</summary>
    internal static class EGPrismMaterials
    {
        internal static void Apply(GameObject model)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new Exception("URP Lit shader 缺失");
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                var n = r.gameObject.name;
                var isGlass = n == "PillarGlass" || n == "MirrorGlass";
                var set = n == "Body" ? "1001" : isGlass ? "1003" : "1002";
                var m = new Material(lit) { name = "Prism_" + n };
                m.SetTexture("_BaseMap", Tex(set + "_albedo.jpg"));
                m.SetColor("_BaseColor", isGlass ? new Color(1f, 1f, 1f, 0.55f) : n == "Body" ? new Color(1.55f, 1.40f, 1.40f) : new Color(1.08f, 1.08f, 1.08f));
                m.SetFloat("_Metallic", isGlass ? 0.20f : 0.70f);
                m.SetFloat("_Smoothness", isGlass ? 0.85f : 0.74f);
                if (!isGlass)
                {
                    m.SetTexture("_BumpMap", Tex(set + "_normal.png"));
                    m.EnableKeyword("_NORMALMAP");
                    m.SetTexture("_OcclusionMap", Tex(set + "_AO.jpg"));
                    m.EnableKeyword("_OCCLUSIONMAP");
                }
                else
                {
                    m.SetFloat("_Surface", 1f);
                    m.SetFloat("_ZWrite", 0f);
                    m.renderQueue = (int)RenderQueue.Transparent;
                }
                r.sharedMaterial = m;
            }
        }

        private static Texture2D Tex(string file) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/PrismTowerExternal/textures/01___Default_" + file);
    }
}
