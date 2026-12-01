using System;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using GameCore.HotUpdate.Battle.Show;     // FurnitureHeadBar
using UnityEngine;
using Object = UnityEngine.Object;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 悬停弹窗自有 buff 图标行的**节点构建与排布**（DeviceHeadBarExt 负责登记、刷新与 Harmony 挂点，不在此）：
/// 行（名 EG_HoverBuff）是名字块 Obj_Name 的直接子节点，行下每个 buff 一格：一个图标，底部内侧一条半透明黑带承载等级「Lv.N」
///（右对齐金字；格宽=图标宽，等级不占横向空间，后续加 buff 只需横排更多格）。
/// 布局：行水平居中于名字块，垂直位置取常量 RowCenterY=名字文字底与耐久条顶之间的中点（即名字与耐久条之间，间距按实机截图
/// 估、待微调）；格子从左到右按登记顺序排。**不做运行时实测定位**：2026-11-29 实机两次 trace 量 Obj_Hp 与 Img_HpValue 的矩形
/// 顶边都在名字上方（+14.56），这两个矩形不等于可见绿条的范围，量出的值不可用；各节点实际矩形由 HpGeometry 打进取证 trace。
/// 行上挂 CanvasGroup 且 ignoreParentGroups=true——不随名字块的
/// 紧凑透明度（0.5）变半透明（小图标半透明看不清），缩放仍继承名字块（0.7，图标 28 → 屏上约 20px）。
/// 节点做法：行/格子/图标是新建的 RectTransform 节点（官方标签行 NewTagRowNode / NewTagRowImage 同类做法），图标 Image
/// 的 Sprite 来自 HoverIcons；等级文本照官方先例 NewTagRowText 0x303B450 克隆 Text_Name.gameObject 后改属性（继承
/// 字体/材质/阴影/层），只写自有节点，Text_Name 与官方节点只读。
/// </summary>
internal static class DeviceHoverRow
{
    internal const string RowName = "EG_HoverBuff";       // 独立前缀：官方按名搜 Obj_Name 子节点的逻辑不会误中
    internal const float IconSize = 28f;                  // 图标边长（Obj_Name 本地单位；名字块缩放 0.7 后约 20px）
    internal const float CellWidth = IconSize;            // 一格宽=图标边长（等级是角标，不占横向空间）
    internal const float LvBandInset = 3f;                // 等级暗带距图标左边/右边/下边的内缩（落在金色边框内侧）
    internal const float LvBandHeight = 9.5f;             // 等级暗带高度
    internal const float LvBandAlpha = 0.65f;             // 等级暗带不透明度（压住闪电下段与边框，给金字留暗底）
    internal const float LvPadX = 1.5f;                   // 等级文本距暗带右边的内缩
    internal const float CellGap = 14f;                   // buff 之间的间距
    internal const int LvFontSize = 10;                   // 等级文本字号
    internal const int LvFontMinSize = 7;                 // 等级文本放不下时自动缩到的最小字号（两位数等级）
    internal const float NameHalfHeight = 10f;            // 名字文字半高（字号 20；实机截图量得约 10.2）
    internal const float HpGap = 55f;                     // 名字文字底到耐久条顶的间距（Obj_Name 本地单位；实机截图估，待微调）
    internal const float RowCenterY = -(NameHalfHeight + HpGap / 2f);   // 行的垂直中心：名字与耐久条之间的中点
    internal static readonly Color Gold = new Color(1f, 201f / 255f, 77f / 255f, 1f);   // #FFC94D

    /// <summary>一格 buff：图标 Image + 等级文本（官方名字文本的克隆体），挂在行下；位置由 LayoutRow 排。</summary>
    internal sealed class Cell
    {
        public GameObject Go;
        public RectTransform Rt;
        public UnityEngine.UI.Image Img;
        public UnityEngine.UI.Text Lv;
    }

    /// <summary>建自有 buff 行（Obj_Name 的直接子节点）：锚点/枢轴=名字块中心；挂 CanvasGroup 且 ignoreParentGroups=true
    /// （不随名字块的 0.5 透明度变暗）、不拦射线。落地之后到登记进 Entry 之前任一步抛出：先销毁再原样上抛；
    /// 由补丁的 catch 落 trace（此时登记项的 Row 仍为空，Push 已把该内容记入 LastFailed，内容变化时再试建）。</summary>
    internal static void CreateRow(DeviceHeadBarExt.Entry e)
    {
        var go = NewUiObject(RowName, e.Bar.Obj_Name.transform);
        try
        {
            var group = go.AddComponent<CanvasGroup>();
            group.ignoreParentGroups = true;
            group.blocksRaycasts = false;
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            e.Row = go;
            e.RowRt = rt;
            e.Cells.Clear();
        }
        catch
        {
            if (go != null) Object.Destroy(go);
            throw;
        }
    }

    /// <summary>建一格 buff（行的子节点，锚点=行左边中点，大小=图标）：容器下依次挂图标（新建 Image，先不启用，写入图标后再启用，
    /// 免得白块闪现）与等级暗带（半透明黑矩形，贴图标底边内侧），等级文本挂在暗带下（克隆 Text_Name.gameObject；
    /// 字号 LvFontSize、放不下自动缩到 LvFontMinSize、水平 Wrap、垂直 Overflow、右中对齐、金色、不拦射线；
    /// 文本框贴暗带右边、内缩 LvPadX）。离线出图核对：_tools\EGAssets EGHoverBadge.SelfTest。克隆落地之后到返回之前
    /// 任一步抛出：先销毁克隆体与容器再原样上抛——不留显示着设备名的半成品克隆。</summary>
    internal static Cell CreateCell(DeviceHeadBarExt.Entry e, int index)
    {
        var cellGo = NewUiObject("EG_Buff" + index, e.RowRt);
        GameObject lvGo = null;
        try
        {
            var cellRt = cellGo.GetComponent<RectTransform>();
            AnchorLeftMiddle(cellRt, new Vector2(CellWidth, IconSize));

            var iconGo = NewUiObject("EG_Icon", cellRt);
            var iconRt = iconGo.GetComponent<RectTransform>();
            AnchorLeftMiddle(iconRt, new Vector2(IconSize, IconSize));
            var img = iconGo.AddComponent<UnityEngine.UI.Image>();
            img.raycastTarget = false;
            img.preserveAspect = true;
            img.enabled = false;

            var bandW = IconSize - 2f * LvBandInset;
            var bandGo = NewUiObject("EG_LvBand", cellRt);
            var bandRt = bandGo.GetComponent<RectTransform>();
            bandRt.anchorMin = Vector2.zero;
            bandRt.anchorMax = Vector2.zero;
            bandRt.pivot = Vector2.zero;
            bandRt.anchoredPosition = new Vector2(LvBandInset, LvBandInset);
            bandRt.sizeDelta = new Vector2(bandW, LvBandHeight);
            var bandImg = bandGo.AddComponent<UnityEngine.UI.Image>();
            bandImg.color = new Color(0f, 0f, 0f, LvBandAlpha);
            bandImg.raycastTarget = false;

            var src = e.Bar.Text_Name;
            var raw = Object.Instantiate(src.gameObject, bandRt, false);
            lvGo = raw == null ? null : raw.TryCast<GameObject>();
            var lvRt = lvGo != null ? lvGo.GetComponent<RectTransform>() : null;
            var lv = lvGo != null ? lvGo.GetComponent<UnityEngine.UI.Text>() : null;
            if (lvGo == null || lvRt == null || lv == null)
                throw new InvalidOperationException("克隆 Text_Name 失败：Instantiate/RectTransform/Text 不可得");

            lvGo.name = "EG_Lv";
            lv.resizeTextForBestFit = true;
            lv.resizeTextMinSize = LvFontMinSize;
            lv.resizeTextMaxSize = LvFontSize;
            lv.fontSize = LvFontSize;
            lv.horizontalOverflow = HorizontalWrapMode.Wrap;
            lv.verticalOverflow = VerticalWrapMode.Overflow;
            lv.alignment = TextAnchor.MiddleRight;
            lv.color = Gold;
            lv.raycastTarget = false;
            lvRt.anchorMin = new Vector2(1f, 0.5f);
            lvRt.anchorMax = new Vector2(1f, 0.5f);
            lvRt.pivot = new Vector2(1f, 0.5f);
            lvRt.sizeDelta = new Vector2(bandW, LvBandHeight);
            lvRt.anchoredPosition = new Vector2(-LvPadX, 0f);

            return new Cell { Go = cellGo, Rt = cellRt, Img = img, Lv = lv };
        }
        catch
        {
            if (lvGo != null) Object.Destroy(lvGo);
            if (cellGo != null) Object.Destroy(cellGo);
            throw;
        }
    }

    /// <summary>排行：行宽=格数×格宽+间距，水平居中于名字块，垂直中心取 RowCenterY；格子锚在行左边中点，从左到右按登记顺序排
    ///（横坐标自行的左边缘起算）。</summary>
    internal static void LayoutRow(DeviceHeadBarExt.Entry e, int count)
    {
        var cellW = CellWidth;
        var rowW = count * cellW + (count - 1) * CellGap;
        e.RowRt.anchoredPosition = new Vector2(0f, RowCenterY);
        e.RowRt.sizeDelta = new Vector2(rowW, IconSize);
        for (var i = 0; i < count; i++)
            e.Cells[i].Rt.anchoredPosition = new Vector2(i * (cellW + CellGap), 0f);
    }

    /// <summary>取证用：耐久条相关节点（Obj_Hp / Img_HpValue / Text_HpText）的矩形、锚点、位置、缩放、父节点，及其顶边换算到
    /// Obj_Name 本地的 y（top）；供实机微调 HpGap。整体读不出返回失败原因，不上抛。</summary>
    internal static string HpGeometry(FurnitureHeadBar bar)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            Describe(sb, bar, "Obj_Hp", bar.Obj_Hp);
            Describe(sb, bar, "Img_HpValue", bar.Img_HpValue != null ? bar.Img_HpValue.gameObject : null);
            Describe(sb, bar, "Text_HpText", bar.Text_HpText != null ? bar.Text_HpText.gameObject : null);
            return sb.ToString();
        }
        catch (Exception ex) { return " | hpGeom 读取失败: " + ex.Message; }
    }

    private static void Describe(System.Text.StringBuilder sb, FurnitureHeadBar bar, string label, GameObject go)
    {
        var rt = go != null ? go.GetComponent<RectTransform>() : null;
        if (rt == null) { sb.Append(" | ").Append(label).Append("=-"); return; }
        var parent = rt.parent;
        sb.Append(" | ").Append(label).Append(' ').Append(rt.rect.width.ToString("0.#")).Append('x').Append(rt.rect.height.ToString("0.#"))
          .Append(" aMin=").Append(rt.anchorMin).Append(" aMax=").Append(rt.anchorMax).Append(" pivot=").Append(rt.pivot)
          .Append(" pos=").Append(rt.anchoredPosition).Append(" size=").Append(rt.sizeDelta).Append(" scale=").Append(rt.localScale)
          .Append(" top=").Append(TopLocal(bar, rt).ToString("0.##"))
          .Append(" active=").Append(rt.gameObject.activeInHierarchy)
          .Append(" parent=").Append(parent != null ? parent.name : "-");
    }

    /// <summary>某矩形（rt）的顶边换算到 Obj_Name 本地的 y：枢轴上移 (1−pivot.y)×高 得顶边的本地坐标 → 世界 → 名字块本地。</summary>
    private static float TopLocal(FurnitureHeadBar bar, RectTransform rt)
    {
        var top = rt.TransformPoint(new Vector3(0f, (1f - rt.pivot.y) * rt.rect.height, 0f));
        return bar.Obj_Name.GetComponent<RectTransform>().InverseTransformPoint(top).y;
    }

    /// <summary>锚点/枢轴=父节点左边中点，尺寸 size（位置另由调用方排）。</summary>
    private static void AnchorLeftMiddle(RectTransform rt, Vector2 size)
    {
        rt.anchorMin = new Vector2(0f, 0.5f);
        rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.sizeDelta = size;
    }

    /// <summary>新建带 RectTransform 的 UI 节点并挂到 parent 下（世界位置不保留=本地坐标归零）。</summary>
    private static GameObject NewUiObject(string name, Transform parent)
    {
        var go = new GameObject(name, new Il2CppReferenceArray<Il2CppSystem.Type>(new[] { Il2CppType.From(typeof(RectTransform)) }));
        go.transform.SetParent(parent, false);
        return go;
    }
}
