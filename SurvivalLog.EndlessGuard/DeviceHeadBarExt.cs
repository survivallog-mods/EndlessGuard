using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using GameCore.HotUpdate.Battle.Logic;    // Furniture / BattleLogicWorld
using GameCore.HotUpdate.Battle.Show;     // FurnitureHeadBar / BattleShowWorld
using UnityEngine;
using Object = UnityEngine.Object;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 悬停弹窗扩展（spec docs/superpowers/specs/2026-11-29-coil-link-damage-design.md §5）：在官方 uGUI 头条
/// FurnitureHeadBar 的名字块 Obj_Name 下挂一个**自有文本节点**（名 EG_HoverExt），内容取自 DeviceHoverContent——
/// 联动 buff 行等扩展文本由此进弹窗。
/// 机制：节点是 Obj_Name 的子节点，官方代码不认识它、从不改写；官方显示名字它就在、隐藏名字它就没——显隐自动
/// 同步，不存在「官方推完再补推」的事件顺序问题（旧方案闪烁的根因）。
/// 实证（实机 11-26 反汇编，spec §3.3）：悬停 = Furniture.OnShowName 0x3153BC0 → 通知 1019 →
/// FurnitureHeadBar.ShowHp(hp, max, showName: true) 0x3040070 → Obj_Name 激活；离开悬停 = 通知 1013 →
/// Furniture_HideHeadBar 0x2FBC140 → HideHp → Obj_Name 失活并按配置行重置名字。官方自己也在 Obj_Name 下动态建
/// 节点：EnsureTagRow 0x3038F40；NewTagRowText 0x303B450 用 Instantiate(Text_Name.gameObject) 克隆名字文本后
/// 改属性（关 BestFit、溢出 Overflow、居中、改色）——CreateNode 照此做法。
/// 两处 Harmony 后缀（逐类自动装配；各自 try/catch 落 trace，同文只打首条）：
/// - ShowHp 后缀（第三参 showName 为真）：当帧反查家具 → 受理设备才登记 → 立即 Push，首帧即正确；
/// - OnLogicUpdate 后缀 0x303BD10：只处理登记表里的头条（未登记=一次字典查询即出），名字块可见期间每 0.2 秒
///   至多重取一次内容；登记表清扫至多每 2 秒一次（每个头条每帧都会调到这里，故按时间节流）。
/// interop 实证（mdump 实测 HotUpdate.dll 11-26）：FurnitureHeadBar.Obj_Name: GameObject、Text_Name:
/// UnityEngine.UI.Text、ShowHp(Int32,Int32,Boolean,Int32)、OnLogicUpdate(Single) 均公开且单重载；
/// BaseHeadBar.showInstanceId: Int64（C# protected，代理公开）；AgentModelManager.GetAgentModel(Int64)、
/// AgentModel.logicInstanceId: Int64。
/// interop 注意：Unity 对象代理（GameObject/Component）的 == null 走 il2cpp 的 UnityEngine.Object.op_Equality，
/// 能识别已销毁对象；非 Unity 对象代理（FurnitureHeadBar）的 == null 只比托管包装。「头条已销毁」判定取双保险：
/// Obj_Name == null，外加读一次 activeInHierarchy 触原生（ArrowTower.ObjAlive 同款——已毁对象读属性抛
/// MissingReferenceException），抛出按已销毁处理并留痕，登记项随即移除不会逐帧重复。
/// 只写自有节点：Text_Name 与官方节点只读（克隆体继承其字体/材质/层），零官方属性改写。
/// </summary>
internal static class DeviceHeadBarExt
{
    private const string NodeName = "EG_HoverExt";   // 独立前缀：官方按名搜 Obj_Name 子节点的逻辑不会误中
    private const float RefreshSeconds = 0.2f;       // 名字块可见期间重取内容的最小间隔
    private const float NodeWidth = 240f;            // 节点宽（单行居中）
    private const float GapAboveName = 4f;           // 节点底边高出 Obj_Name 顶边的距离（实机布局取证后可调）
    private static readonly Color Gold = new Color(1f, 201f / 255f, 77f / 255f, 1f);   // #FFC94D
    private const float SweepSeconds = 2f;           // 登记表清扫的最小间隔（每个头条每帧都调 OnLogicUpdate，按时间节流）

    /// <summary>登记项（一个头条一条）：Rt/Go/Text 在该头条首次算出非空内容时由 CreateNode 建出，此前为空；
    /// 节点被外部销毁后 Go 判空，下次写入非空内容时重建。</summary>
    private sealed class Entry
    {
        public FurnitureHeadBar Bar;
        public RectTransform Rt;
        public GameObject Go;
        public UnityEngine.UI.Text Text;
        public string Last;          // 上次写成功的文本（空串=无内容，节点隐藏）；与当前文本相同且节点仍在=不写
        public string LastFailed;    // 上次写入失败的文本：同一文本在变化前不再重试（否则每 0.2 秒重抛一次）；写成功或内容转空时清空
        public float NextRefresh;    // 下次重取内容的时刻（Time.unscaledTime）
    }

    /// <summary>头条登记表，键=bar.Pointer（头条 il2cpp 对象地址）。代理持有 GC 句柄，登记项在则该对象常驻；
    /// 头条销毁后的残留登记项由探活/清扫移除。</summary>
    private static readonly Dictionary<IntPtr, Entry> _entries = new();

    private static int _calls;         // OnLogicUpdate 调用计数：每满 64 次才读一次时间
    private static float _nextSweep;   // 下次允许清扫登记表的时刻（Time.unscaledTime）
    private static bool _driftTraced;  // prefab 漂移提示只打一次
    private static bool _layoutTraced; // 布局取证只打一次（本会话首次悬停到受理设备时，不依赖节点是否已建）

    /// <summary>悬停显示名字时登记并立即写入（ShowHpPatch 在 showName 为真时调）；普通家具不登记。
    /// 不判总开关（裁定）：联动行只读 CoilLink.AppliedTier——总开关运行中关掉后 buff 本局仍在，行必须照实显示；
    /// 开局即关则档位恒 1、无行可显。
    /// ① bar 空 / Obj_Name 或 Text_Name 空：返回（后者=prefab 漂移，打一次 trace）
    /// ② 反查家具：拿不到（打一条去重的 `[Hover] resolve fail showId=…`——补丁没挂上时不会有任何 `[Hover]` 行，
    ///    两者由此区分）或不是受理设备（不打），返回；该头条若带着旧登记（官方把同一头条对象转给了别的目标），先把
    ///    旧行当场隐藏并把 Last / LastFailed 清空（下次有内容才重写），免得旧行在新目标名下闪现
    /// ③ 布局取证：本会话首次走到这里（=首次悬停到反查成功的受理设备）打一条 `[Hover] node layout`，不依赖联动行、
    ///    也不依赖节点已建（单台线圈无行、无节点照样取证），且先于 Push——建节点若抛出，取证早已落盘
    /// ④ 取得或新建登记项——已有同键项但头条已销毁的先移除再新建——然后 Push，并把下次重取推后 RefreshSeconds。</summary>
    internal static void OnShowName(FurnitureHeadBar bar)
    {
        if (bar == null) return;
        if (bar.Obj_Name == null || bar.Text_Name == null)
        {
            if (_driftTraced) return;
            _driftTraced = true;
            EndlessGuardPlugin.Trace("[Hover] prefab 漂移：FurnitureHeadBar 的 Obj_Name/Text_Name 为空，悬停扩展停用");
            return;
        }

        var key = bar.Pointer;
        var f = ResolveFurniture(bar);
        if (f == null) WarnOnce("[Hover] resolve fail showId=" + bar.showInstanceId);   // 反查得空：留痕（同文只打首条）
        if (f == null || !DeviceHoverContent.IsCandidate(f))
        {
            if (_entries.TryGetValue(key, out var stale))
            {
                if (stale.Go != null) stale.Go.SetActive(false);   // 旧行当场隐藏
                stale.Last = null;                                 // 清掉缓存：下次有内容必须重写
                stale.LastFailed = null;
            }
            return;
        }

        if (!_layoutTraced) { _layoutTraced = true; TraceLayout(bar, f); }   // 布局取证：本会话一条，先于 Push

        if (_entries.TryGetValue(key, out var e) && !Alive(e, out _)) { _entries.Remove(key); e = null; }
        if (e == null)
        {
            e = new Entry { Bar = bar };
            _entries[key] = e;
        }
        Push(e);
        e.NextRefresh = UnityEngine.Time.unscaledTime + RefreshSeconds;
    }

    /// <summary>每帧被调（LogicUpdatePatch）：
    /// ① 清扫节流：每次调用都计数（任何头条都计，无人悬停也有调用），每满 64 次才读一次时间；距上次清扫满
    ///    SweepSeconds 才清扫一遍登记表、移除头条已销毁的项——几百个头条时只是每帧多读几次时间，清扫至多 2 秒一次
    /// ② 登记表没有这个键：返回
    /// ③ 头条已销毁：移除该项，返回
    /// ④ 名字块不可见（Obj_Name.activeInHierarchy 为假）：返回
    /// ⑤ 未到 NextRefresh：返回；到了就推后 RefreshSeconds 再 Push。</summary>
    internal static void OnLogicUpdate(FurnitureHeadBar bar)
    {
        if ((++_calls & 63) == 0)
        {
            var now = UnityEngine.Time.unscaledTime;
            if (now >= _nextSweep)
            {
                Sweep();
                _nextSweep = now + SweepSeconds;
            }
        }
        if (bar == null) return;
        var key = bar.Pointer;
        if (!_entries.TryGetValue(key, out var e)) return;
        if (!Alive(e, out var shown))
        {
            _entries.Remove(key);
            return;
        }
        if (!shown) return;
        var cur = UnityEngine.Time.unscaledTime;
        if (cur < e.NextRefresh) return;
        e.NextRefresh = cur + RefreshSeconds;
        Push(e);
    }

    /// <summary>清扫登记表：逐项探活，移除头条已销毁的项（其节点随头条一起销毁，无需另清）。</summary>
    private static void Sweep()
    {
        List<IntPtr> dead = null;
        foreach (var pair in _entries)
        {
            if (Alive(pair.Value, out _)) continue;
            dead ??= new List<IntPtr>();
            dead.Add(pair.Key);
        }
        if (dead == null) return;
        foreach (var k in dead) _entries.Remove(k);
    }

    /// <summary>头条探活：登记项的头条与名字块是否存活，shown=名字块当前是否可见。
    /// 引用为空即已销毁（Obj_Name 的 == null 走 Unity 判空，已毁对象判空）；否则读一次 Obj_Name.activeInHierarchy
    /// 触原生——已毁对象读属性抛 MissingReferenceException，同样按已销毁处理并留痕。</summary>
    private static bool Alive(Entry e, out bool shown)
    {
        shown = false;
        try
        {
            var nameObj = e.Bar != null ? e.Bar.Obj_Name : null;
            if (nameObj == null) return false;
            shown = nameObj.activeInHierarchy;
            return true;
        }
        catch (Exception ex) { WarnOnce("[Hover] headbar probe: " + ex.Message); return false; }
    }

    /// <summary>把当前内容写进登记项的节点：反查家具并 Build，反查失败取空串。
    /// 空文本：节点已建则设为不可见（尚未创建则什么都不做），Last 记空串、清 LastFailed。
    /// 非空文本：与 Last 相同**且节点仍在**才不写（稳态零写入）；节点不在（从未建成 / 被外部销毁）就重建重写——
    /// Last 只在写成功之后才记，不会出现"记了却没显示"；与 LastFailed 相同也不写（上次写入抛出的文本，文本变化前
    /// 不重试，免得每 0.2 秒重抛一次）。要写时：节点尚未创建先 CreateNode，**先激活节点**，再写 Text.text、
    /// Rt.sizeDelta=(NodeWidth, Text.preferredHeight)——克隆体若带着 OnEnable 回写文本的组件，我方的写入必须排在激活
    /// 之后。写入段抛出：记 LastFailed 后原样上抛，由两处补丁的 catch 落 trace。</summary>
    private static void Push(Entry e)
    {
        var f = ResolveFurniture(e.Bar);
        var text = f != null ? DeviceHoverContent.Build(f) : "";
        if (text.Length == 0)
        {
            if (e.Go != null) e.Go.SetActive(false);
            e.Last = "";
            e.LastFailed = null;
            return;
        }
        if (text == e.Last && e.Go != null) return;   // 已显示同一文本且节点仍在：不写
        if (text == e.LastFailed) return;             // 该文本上次写入失败：文本变化前不再重试
        try
        {
            if (e.Go == null) CreateNode(e);
            e.Go.SetActive(true);
            e.Text.text = text;
            e.Rt.sizeDelta = new Vector2(NodeWidth, e.Text.preferredHeight);
            e.Last = text;                            // 写成功才记
            e.LastFailed = null;
        }
        catch (Exception) { e.LastFailed = text; throw; }   // 上抛由 ShowHpPatch / LogicUpdatePatch 的 catch 落 trace
    }

    /// <summary>建自有文本节点（照官方 NewTagRowText 0x303B450 的做法）：把官方名字文本的 GameObject 克隆到
    /// Obj_Name 下（继承字体/材质/描边或阴影/层），只改克隆体，原 Text_Name 一字不动。克隆落地之后（取组件、改属性）
    /// 到登记进 Entry 之前任一步抛出：先销毁克隆体再原样上抛——不留一个显示着设备名的半成品克隆叠在官方名字上；
    /// 由补丁的 catch 落 trace（此时登记项的 Go 仍为空，Push 已把该文本记入 LastFailed，文本变化时再试建）。</summary>
    private static void CreateNode(Entry e)
    {
        var bar = e.Bar;
        var src = bar.Text_Name;
        var raw = Object.Instantiate(src.gameObject, bar.Obj_Name.transform, false);
        var go = raw == null ? null : raw.TryCast<GameObject>();
        try
        {
            var rt = go != null ? go.GetComponent<RectTransform>() : null;
            var text = go != null ? go.GetComponent<UnityEngine.UI.Text>() : null;
            if (go == null || rt == null || text == null)
                throw new InvalidOperationException("克隆 Text_Name 失败：Instantiate/RectTransform/Text 不可得");

            go.name = NodeName;
            text.resizeTextForBestFit = false;                    // 不自动缩放字号（同官方先例）
            text.fontSize = src.fontSize;                         // 字号不比名字小
            text.horizontalOverflow = HorizontalWrapMode.Overflow; // 永不折行
            text.verticalOverflow = VerticalWrapMode.Overflow;     // 不截断
            text.alignment = TextAnchor.MiddleCenter;
            text.supportRichText = true;
            text.color = Gold;
            text.raycastTarget = false;                           // 不干扰点击与悬停判定

            rt.anchorMax = new Vector2(0.5f, 1f);                 // 锚点=Obj_Name 上边中点
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0f);                     // 枢轴=下边中点 → 节点叠在名字上方
            rt.anchoredPosition = new Vector2(0f, GapAboveName);
            rt.localScale = src.rectTransform.localScale;

            e.Go = go;
            e.Rt = rt;
            e.Text = text;
        }
        catch
        {
            if (go != null) Object.Destroy(go);   // 不留显示着设备名的半成品克隆
            throw;
        }
    }

    /// <summary>布局取证（供实机校准位置/字号；本会话一条，由 OnShowName 在首次悬停到受理设备时打，不依赖节点是否
    /// 已建）：先标明是哪条头条的哪件家具（showId / logicId / cfg），再是 Obj_Name 与名字文本的 rect 宽高、锚点、
    /// 枢轴、本地缩放，名字的字号、BestFit 开关与上下限、对齐、两个溢出模式、颜色；末尾附 Obj_Name 与名字文本各自的
    /// 组件类型名清单（看 Obj_Name 是否带 LayoutGroup、名字文本是否带额外组件）。整体读不出落一次 trace，不上抛。</summary>
    private static void TraceLayout(FurnitureHeadBar bar, Furniture f)
    {
        try
        {
            var src = bar.Text_Name;
            EndlessGuardPlugin.Trace("[Hover] node layout: showId=" + bar.showInstanceId + " logicId=" + f.InstanceId + " cfg=" + f.AgentConfigId
                + " | Obj_Name " + RectOf(bar.Obj_Name.GetComponent<RectTransform>())
                + " | Text_Name " + RectOf(src.rectTransform)
                + " | name fontSize=" + src.fontSize + " bestFit=" + src.resizeTextForBestFit
                + " min=" + src.resizeTextMinSize + " max=" + src.resizeTextMaxSize
                + " align=" + src.alignment + " hOverflow=" + src.horizontalOverflow + " vOverflow=" + src.verticalOverflow
                + " color=" + src.color
                + " | node width=" + NodeWidth + " gap=" + GapAboveName + " color=" + Gold
                + " | comps Obj_Name=[" + CompsOf(bar.Obj_Name) + "] Text_Name=[" + CompsOf(src.gameObject) + "]");
        }
        catch (Exception ex) { WarnOnce("[Hover] layout trace: " + ex.Message); }
    }

    /// <summary>rect 概要：宽×高、anchorMin、anchorMax、pivot、localScale。</summary>
    private static string RectOf(RectTransform rt) =>
        rt.rect.width.ToString("0.##") + "x" + rt.rect.height.ToString("0.##")
        + " aMin=" + rt.anchorMin + " aMax=" + rt.anchorMax + " pivot=" + rt.pivot + " scale=" + rt.localScale;

    /// <summary>GameObject 上的组件类型名清单（il2cpp 类型名，逗号分隔，布局取证用）；整体读不出记 ?。</summary>
    private static string CompsOf(GameObject go)
    {
        try
        {
            var comps = go.GetComponents<Component>();
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < comps.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(TypeNameOf(comps[i]));
            }
            return sb.ToString();
        }
        catch (Exception ex) { WarnOnce("[Hover] comps: " + ex.Message); return "?"; }
    }

    /// <summary>组件类型名（TowerModelDiag.SafeTypeName 同款）：缺失组件=null，读不出=?。</summary>
    private static string TypeNameOf(Component c)
    {
        if (c == null) return "null";
        try { return c.GetIl2CppType().Name; }
        catch (Exception ex) { WarnOnce("[Hover] comp type: " + ex.Message); return "?"; }
    }

    /// <summary>头条 → 家具反查：BattleShowWorld.Instance._AgentModelManager.GetAgentModel(bar.showInstanceId) →
    /// model.logicInstanceId → BattleLogicWorld.Instance._AgentManager.GetAgent → TryCast&lt;Furniture&gt;（ArrowTower.LiveModelManager
    /// 与 DeviceXpRuntime.ResolveFurniture 同款访问路径）。任一步不可达返回空；异常落 trace 不上抛。</summary>
    private static Furniture ResolveFurniture(FurnitureHeadBar bar)
    {
        try
        {
            if (!GameCore.HotUpdate.BaseSingleton<BattleShowWorld>.IsInstanceCreated) return null;
            var model = GameCore.HotUpdate.BaseSingleton<BattleShowWorld>.Instance?._AgentModelManager?.GetAgentModel(bar.showInstanceId);
            if (model == null || !GameCore.HotUpdate.BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return null;
            return GameCore.HotUpdate.BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAgent(model.logicInstanceId)?.TryCast<Furniture>();
        }
        catch (Exception e) { WarnOnce("[Hover] resolve: " + e.Message); return null; }
    }

    /// <summary>一次性告警（FireDevicePatch.WarnOnce 同款）：同文只打首条防刷屏，换文重发。</summary>
    private static string _lastErr;
    private static void WarnOnce(string line)
    {
        if (line == _lastErr) return;
        _lastErr = line;
        EndlessGuardPlugin.Trace(line);
    }

    // =====================================================================
    // 锚点 1：FurnitureHeadBar.ShowHp（悬停显示名字的瞬间登记并写入）
    // =====================================================================

    /// <summary>后缀：第三参 showName 为真时调 OnShowName。异常落 trace（同文只打首条），不影响官方 ShowHp 的返回。</summary>
    [HarmonyPatch]
    internal static class ShowHpPatch
    {
        // 签名钉死（防重载/漂移静默 miss；mdump 实测 Void(Int32,Int32,Boolean,Int32)，单重载）
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(FurnitureHeadBar), "ShowHp", new[] { typeof(int), typeof(int), typeof(bool), typeof(int) });

        private static void Postfix(FurnitureHeadBar __instance, bool __2)
        {
            try
            {
                if (__2) OnShowName(__instance);
            }
            catch (Exception e) { WarnOnce("[Hover] showHp: " + e.Message); }
        }
    }

    // =====================================================================
    // 锚点 2：FurnitureHeadBar.OnLogicUpdate（悬停期间持续刷新 + 登记表清扫）
    // =====================================================================

    /// <summary>后缀：调 OnLogicUpdate。异常落 trace（同文只打首条），不影响官方 OnLogicUpdate 的返回。</summary>
    [HarmonyPatch]
    internal static class LogicUpdatePatch
    {
        // 签名钉死（mdump 实测 Void(Single)，FurnitureHeadBar 自己声明的重载；BaseHeadBar 另有同名虚方法，不挂）
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(FurnitureHeadBar), "OnLogicUpdate", new[] { typeof(float) });

        private static void Postfix(FurnitureHeadBar __instance)
        {
            try { OnLogicUpdate(__instance); }
            catch (Exception e) { WarnOnce("[Hover] logicUpdate: " + e.Message); }
        }
    }
}
