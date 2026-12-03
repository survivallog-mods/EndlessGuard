using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EGAssets
{
    /// <summary>批处理入口（光棱塔）：Unity.exe -batchmode -quit -projectPath _tools/EGAssets -executeMethod EGAssets.EGPrismTower.&lt;方法&gt;。
    /// 各方法经 build.ps1 / selftest.ps1 调用，形态同 EGTeslaCoil。</summary>
    public static class EGPrismTower
    {
        /// <summary>外部模型 → prefab（切分镜组）+ 材质 → AssetBundle（BundleOutput/endlessguard_prism）。</summary>
        public static void BuildBundle()
        {
            Run(PrismTowerBundle.Build);
        }

        /// <summary>渲染光棱塔专属图标的源图（_candidates/prism-tower/icon/），再用 _tools/make_icon.py 裁成 256 图标。</summary>
        public static void BuildIcon()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PrismTowerBundle/PrismTowerExt.prefab");
            if (prefab == null) throw new Exception("prefab 缺失");
            var repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            EGIcon.Render(prefab, EGPrismMaterials.Apply,
                Path.Combine(repo, "_candidates", "prism-tower", "icon", "eg_prism_tower_src.png"), 1024, 40f, 34f);
            EditorApplication.Exit(0);
        }

        /// <summary>导出 prefab 各部件的包围盒与按高度的最大半径（特效锚点的数值来源）。</summary>
        public static void DumpParts()
        {
            Run(EGPrismTowerParts.Dump);
        }

        /// <summary>诊断：打印 Unity 导入后的 dae 层级。</summary>
        public static void DumpImport()
        {
            Run(EGPrismTowerParts.DumpImport);
        }

        /// <summary>特效离线自测：几何断言 + 标定相机出审核图。</summary>
        public static void FxSelfTest()
        {
            Run(EGPrismSelfTest.Run);
        }

        private static void Run(Action action)
        {
            try
            {
                action();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[EGAssets] FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }
    }
}
