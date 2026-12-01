using System;
using UnityEditor;
using UnityEngine;

namespace EGAssets
{
    /// <summary>批处理入口（光棱塔）：Unity.exe -batchmode -quit -projectPath _tools/EGAssets -executeMethod EGAssets.EGPrismTower.&lt;方法&gt;。
    /// 各方法经 build.ps1 / selftest.ps1 调用，形态同 EGTeslaCoil。</summary>
    public static class EGPrismTower
    {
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
