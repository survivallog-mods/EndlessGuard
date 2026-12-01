using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace EGAssets
{
    /// <summary>悬停弹窗 buff 角标离线出图：按 DeviceHoverRow 的节点做法（名字块 0.7 缩放 + 图标 + 右下角等级文本）
    /// 在 1:1 画布上复刻，按参数矩阵分别出图到 _candidates\tesla-coil\hover\（scale=1 近 1080p、scale=2 近 4K 画布）。
    /// 改角标先过这里看图，再改 DeviceHoverRow 常量。字体（游戏 WebUI 思源黑体）与图标临时拷进 Assets/HoverMock，出图后删除。
    /// 用法：Unity -batchmode -quit -projectPath _tools/EGAssets -executeMethod EGAssets.EGHoverBadge.SelfTest</summary>
    public static class EGHoverBadge
    {
        private const string TmpDir = "Assets/HoverMock";
        private const string GameFont = @"E:\SteamLibrary\steamapps\common\Survival Log\SurvivalLog_Data\StreamingAssets\WebUI\Res\GameResult\SourceHanSansSC-Regular-2.otf";

        // 与 DeviceHoverRow 同源的外形常量
        private const float NameScale = 0.7f, IconSize = 28f, CellGap = 14f;
        private const float HpRectTop = 63.4f;   // settled trace：Obj_Hp 顶边在 Obj_Name 本地 -63.4
        private static readonly Color Gold = new Color(1f, 201f / 255f, 77f / 255f, 1f);

        private struct Var
        {
            public string Key; public int Font;
            public float BandX, BandY, BandW, BandH, BandAlpha, PadX;   // BandH=0：无暗带；暗带矩形以图标左下为原点
            public float InsetX, InsetY, RowY;
            public bool White;
            public int Cells;
            public bool BestFit;   // 水平 Wrap + 自动缩字号 7~Font：放不下的等级文本缩小而不是压边框
        }

        private static readonly Var[] Vars =
        {
            new Var { Key = "A_cur_13", Font = 13, BandH = 0f, InsetX = 1f, InsetY = 1f, RowY = -37.5f, Cells = 1 },
            new Var { Key = "FINAL_1cell", Font = 10, BandX = 3f, BandY = 3f, BandW = 22f, BandH = 9.5f, BandAlpha = 0.65f, PadX = 1.5f, RowY = -37.5f, Cells = 1 },
            new Var { Key = "FINAL_3cells", Font = 10, BandX = 3f, BandY = 3f, BandW = 22f, BandH = 9.5f, BandAlpha = 0.65f, PadX = 1.5f, RowY = -37.5f, Cells = 3 },
            new Var { Key = "FINAL_bf", Font = 10, BandX = 3f, BandY = 3f, BandW = 22f, BandH = 9.5f, BandAlpha = 0.65f, PadX = 1.5f, RowY = -37.5f, Cells = 3, BestFit = true },
        };

        public static void SelfTest()
        {
            var repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            var dir = Path.Combine(repo, "_candidates", "tesla-coil", "hover");
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);

            Directory.CreateDirectory(TmpDir);
            File.Copy(GameFont, Path.Combine(TmpDir, "MockFont.otf"), true);
            File.Copy(Path.Combine(repo, "SurvivalLog.EndlessGuard", "Resources", "eg_buff_coil_link.png"),
                Path.Combine(TmpDir, "MockIcon.png"), true);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var font = AssetDatabase.LoadAssetAtPath<Font>(TmpDir + "/MockFont.otf");
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(TmpDir + "/MockIcon.png");
            if (font == null || icon == null) throw new Exception("mock 资源加载失败 font=" + (font != null) + " icon=" + (icon != null));

            try
            {
                foreach (var s in new[] { 1f, 2f })
                {
                    foreach (var v in Vars)
                    {
                        var go = Build(s, v, font, icon);
                        Render(go, s, Path.Combine(dir, "s" + s + "_" + v.Key + ".png"));
                        UnityEngine.Object.DestroyImmediate(go);
                    }
                }
            }
            finally { AssetDatabase.DeleteAsset(TmpDir); }
            Debug.Log("[HoverBadge] done → " + dir);
        }

        /// <summary>复刻一只悬停条：Obj_Name（250×50，缩放 0.7×s）下挂 Text_Name、耐久条矩形占位、EG_HoverBuff 行（3 格：
        /// Lv.5 / Lv.3 / Lv.12——两位数等级也看一眼不溢出）。</summary>
        private static GameObject Build(float s, Var v, Font font, Texture2D icon)
        {
            var nameGo = NewRect("Obj_Name", null);
            var nrt = nameGo.GetComponent<RectTransform>();
            nrt.sizeDelta = new Vector2(250f, 50f);
            nrt.localScale = Vector3.one * (NameScale * s);
            var plate = nameGo.AddComponent<Image>();
            plate.color = new Color(0f, 0f, 0f, 0.25f);
            nameGo.AddComponent<CanvasGroup>();

            var name = Text(NewRect("Text_Name", nrt), font, 20, "磁暴线圈", TextAnchor.MiddleCenter, new Color(0.9f, 0.9f, 0.9f));
            var trt = name.rectTransform;
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
            name.resizeTextForBestFit = true; name.resizeTextMinSize = 15; name.resizeTextMaxSize = 20;

            var hp = NewRect("Obj_Hp(占位)", nrt);
            var hrt = hp.GetComponent<RectTransform>();
            hrt.pivot = new Vector2(0.5f, 1f);
            hrt.sizeDelta = new Vector2(192f, 29.15f);
            hrt.anchoredPosition = new Vector2(0f, -HpRectTop);
            var hpImg = hp.AddComponent<Image>();
            hpImg.color = new Color(0.2f, 0.8f, 0.3f, 0.18f);

            var row = NewRect("EG_HoverBuff", nrt);
            var rrt = row.GetComponent<RectTransform>();
            rrt.anchorMin = rrt.anchorMax = new Vector2(0.5f, 0.5f);
            rrt.pivot = new Vector2(0.5f, 0.5f);
            rrt.anchoredPosition = new Vector2(0f, v.RowY);
            rrt.sizeDelta = new Vector2(v.Cells * IconSize + (v.Cells - 1) * CellGap, IconSize);
            var group = row.AddComponent<CanvasGroup>();
            group.ignoreParentGroups = true;

            var levels = new[] { "Lv.5", "Lv.3", "Lv.12" };
            for (var i = 0; i < v.Cells; i++)
            {
                var cell = NewRect("EG_Buff" + i, rrt);
                var crt = cell.GetComponent<RectTransform>();
                crt.anchorMin = new Vector2(0f, 0.5f); crt.anchorMax = new Vector2(0f, 0.5f); crt.pivot = new Vector2(0f, 0.5f);
                crt.sizeDelta = new Vector2(IconSize, IconSize);
                crt.anchoredPosition = new Vector2(i * (IconSize + CellGap), 0f);

                var iconGo = NewRect("EG_Icon", crt);
                var irt = iconGo.GetComponent<RectTransform>();
                irt.anchorMin = new Vector2(0f, 0.5f); irt.anchorMax = new Vector2(0f, 0.5f); irt.pivot = new Vector2(0f, 0.5f);
                irt.sizeDelta = new Vector2(IconSize, IconSize);
                iconGo.AddComponent<RawImage>().texture = icon;

                Transform textParent = crt;
                if (v.BandH > 0f)
                {
                    var band = NewRect("EG_LvBand", crt);
                    var brt = band.GetComponent<RectTransform>();
                    brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.zero; brt.pivot = Vector2.zero;
                    brt.anchoredPosition = new Vector2(v.BandX, v.BandY);
                    brt.sizeDelta = new Vector2(v.BandW, v.BandH);
                    band.AddComponent<Image>().color = new Color(0f, 0f, 0f, v.BandAlpha);
                    textParent = brt;
                }

                var lv = Text(NewRect("EG_Lv", textParent), font, v.Font, levels[i],
                    v.BandH > 0f ? TextAnchor.MiddleRight : TextAnchor.LowerRight, v.White ? Color.white : Gold);
                var lrt = lv.rectTransform;
                if (v.BandH > 0f)
                {
                    lrt.anchorMin = new Vector2(1f, 0.5f); lrt.anchorMax = new Vector2(1f, 0.5f); lrt.pivot = new Vector2(1f, 0.5f);
                    lrt.sizeDelta = new Vector2(v.BandW, v.BandH);
                    lrt.anchoredPosition = new Vector2(-v.PadX, 0f);
                    if (v.BestFit)
                    {
                        lv.horizontalOverflow = HorizontalWrapMode.Wrap;
                        lv.resizeTextForBestFit = true;
                        lv.resizeTextMinSize = 7;
                        lv.resizeTextMaxSize = v.Font;
                    }
                }
                else
                {
                    lrt.anchorMin = new Vector2(1f, 0f); lrt.anchorMax = new Vector2(1f, 0f); lrt.pivot = new Vector2(1f, 0f);
                    lrt.sizeDelta = new Vector2(IconSize, IconSize);
                    lrt.anchoredPosition = new Vector2(-v.InsetX, v.InsetY);
                }
            }
            return nameGo;
        }

        private static GameObject NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = LayerMask.NameToLayer("UI");
            if (parent != null) go.transform.SetParent(parent, false);
            return go;
        }

        private static Text Text(GameObject go, Font font, int size, string content, TextAnchor align, Color color)
        {
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.text = content;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.5f);
            sh.effectDistance = new Vector2(1f, -1f);
            return t;
        }

        /// <summary>1:1 画布出图：正交相机对准 WorldSpace 画布，裁 Obj_Name 中心下方 240×120（×s）像素区域。</summary>
        private static void Render(GameObject root, float s, string path)
        {
            var w = Mathf.RoundToInt(240f * s);
            var h = Mathf.RoundToInt(120f * s);
            var cy = -24f * s;
            var camGo = new GameObject("MockCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.33f, 0.34f, 0.36f);
            cam.orthographic = true;
            cam.orthographicSize = h / 2f;
            cam.transform.position = new Vector3(0f, cy, -10f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            cam.allowHDR = false;
            cam.allowMSAA = true;

            var canvasGo = new GameObject("MockCanvas", typeof(Canvas));
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var crt = canvasGo.GetComponent<RectTransform>();
            crt.sizeDelta = new Vector2(w, h);
            crt.position = new Vector3(0f, cy, 0f);
            root.transform.SetParent(crt, false);
            root.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, 24f * s);

            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();
            cam.targetTexture = rt;
            Canvas.ForceUpdateCanvases();
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            cam.targetTexture = null;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(canvasGo);
            UnityEngine.Object.DestroyImmediate(camGo);
        }
    }
}
