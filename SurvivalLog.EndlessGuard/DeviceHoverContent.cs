using System;
using System.Collections.Generic;
using GameCore.HotUpdate.Battle.Logic;    // Furniture（内容来源的输入）

namespace SurvivalLog.EndlessGuard;

/// <summary>悬停弹窗内容来源注册表（spec docs/superpowers/specs/2026-11-29-coil-link-damage-design.md §5.1）：
/// 往防御设备悬停弹窗里加内容的唯一入口——登记一个「内容来源」（输入家具，输出若干行文本），DeviceHeadBarExt
/// 按登记顺序取各行、以换行拼成一段写进弹窗里的自有文本节点。本类只拼文本、不碰 UI；谁登记、何时登记由
/// 各功能自己在 EndlessGuardPlugin.Load 决定（首个来源=CoilLink.HoverLines 联动行）。
/// 异常不静默吞：单个来源抛异常落 trace（同文只打首条防刷屏）并继续下一个来源，不让一个来源拖垮整段内容。</summary>
internal static class DeviceHoverContent
{
    /// <summary>内容来源：输入家具，输出若干行；null/空串行被忽略，空枚举=无内容。</summary>
    internal delegate IEnumerable<string> Provider(Furniture f);

    private static readonly List<Provider> Providers = new();

    /// <summary>登记一个内容来源（按登记顺序参与拼装）。</summary>
    internal static void Register(Provider provider)
    {
        if (provider != null) Providers.Add(provider);
    }

    /// <summary>该家具的悬停弹窗是否归本扩展管：官方四件套、箭塔、线圈及其派生行。其余家具不登记、不建节点。</summary>
    internal static bool IsCandidate(Furniture f) =>
        f != null && (DeviceXpMath.IsTrackedDevice(f.AgentConfigId) || ModDevices.IsModDevice(f.AgentConfigId));

    /// <summary>拼装悬停文本：按登记顺序调各来源，收集非空行，以 "\n" 连接；没有任何内容返回空串。
    /// 单个来源抛异常时落 trace（同文只打首条）并继续下一个来源。</summary>
    internal static string Build(Furniture f)
    {
        if (f == null) return "";
        List<string> lines = null;
        for (int i = 0; i < Providers.Count; i++)
        {
            var p = Providers[i];
            try
            {
                foreach (var line in p(f))
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    lines ??= new List<string>();
                    lines.Add(line);
                }
            }
            catch (Exception e) { WarnOnce("[Hover] content " + p.Method?.DeclaringType?.Name + "." + p.Method?.Name + ": " + e.Message); }
        }
        return lines != null ? string.Join("\n", lines) : "";
    }

    /// <summary>一次性告警（FireDevicePatch.WarnOnce 同款）：同文只打首条防刷屏，换文重发。</summary>
    private static string _lastErr;
    private static void WarnOnce(string line)
    {
        if (line == _lastErr) return;
        _lastErr = line;
        EndlessGuardPlugin.Trace(line);
    }
}
