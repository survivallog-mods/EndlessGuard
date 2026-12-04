using System.Reflection;
using GameCore.HotUpdate.Battle.Logic;
using HarmonyLib;

namespace SurvivalLog.DefenseShared;

/// <summary>
/// mod 设备的悬停名字放行（2026-12-03，实机根因修复）。
/// 官方 Furniture.CanShowOnHit()（11-19 版 0x313CD30）决定「悬停测试 / Alt 选中时要不要显示名字」：
/// IsShow &amp;&amp; 区域已解锁 &amp;&amp;（该配置行绑定了家具事件 || 有进行中的家具事件 || 剧情激活 || 特殊单一功能
/// || 操作按钮列表非空）。官方设备靠「家具事件」恒过；mod 设备（箭塔 / 线圈 / 光棱塔）没有配置任何家具事件、剧情为 0，
/// 只能靠操作按钮——光棱塔满血时唯一的常驻按钮是「移植藤蔓」，装上藤蔓后按钮消失
///（ShouldShowIvyBtn = IsInstallTarget &amp;&amp; !HasIvyShield），列表为空 → 悬停 / Alt 选中永远不显示
///（实机：装藤蔓的光棱塔悬浮无反应、看起来无法选中；电锯 / 电网 / 尖刺装藤蔓正常）。
/// 这里对「已显示、所在区域已解锁」的 mod 设备直接放行，与官方设备走同一条路；不碰按钮列表，不碰表现层对象。
/// CanShowOnHit 的调用方只有 Furniture.OnTestHit 与 Furniture.TryAltSelect。
/// </summary>
[HarmonyPatch]
internal static class ModDeviceHoverPatch
{
    private static bool _traced;

    private static MethodBase TargetMethod() => AccessTools.Method(typeof(Furniture), "CanShowOnHit");

    private static void Postfix(Furniture __instance, ref bool __result)
    {
        try
        {
            if (__result || __instance == null || !__instance.IsShow) return;
            if (!AreaUnlockConstants.IsFurnitureAreaUnlocked(__instance)) return;
            if (!ModDevices.IsModDevice(__instance.AgentConfigId)) return;
            __result = true;
            if (_traced) return;
            _traced = true;
            DefenseHost.Trace?.Invoke("[Hover] mod 设备悬停名字放行 cfg=" + __instance.AgentConfigId);
        }
        catch { }
    }
}
