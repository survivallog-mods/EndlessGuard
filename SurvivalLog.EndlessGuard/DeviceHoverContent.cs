using System;
using System.Collections.Generic;
using GameCore.HotUpdate.Battle.Logic;    // Furniture（内容来源的输入）
using SurvivalLog.DefenseShared;
using UnityEngine;                         // Sprite

namespace SurvivalLog.EndlessGuard;

/// <summary>悬停弹窗里的一个 buff：图标 + 等级。Id 是 buff 的稳定键（同一条目复用节点、内容比对）。</summary>
internal sealed class HoverBuff
{
    internal HoverBuff(string id, Sprite icon, int level)
    {
        Id = id;
        Icon = icon;
        Level = level;
    }

    internal readonly string Id;
    internal readonly Sprite Icon;
    internal readonly int Level;
}

/// <summary>悬停弹窗内容来源注册表（spec docs/superpowers/specs/2026-11-29-coil-link-damage-design.md §5.1）：
/// 往防御设备悬停弹窗里加 buff 的唯一入口——登记一个「内容来源」（输入家具，输出若干 HoverBuff），DeviceHeadBarExt
/// 按登记顺序取各条、横向排成一行图标（图标 + Lv.N）写进弹窗里的自有节点。本类只收集条目、不碰 UI；谁登记、何时登记由
/// 各功能自己在 EndlessGuardPlugin.Load 决定（首个来源=CoilLink.HoverBuffs 联动 buff）。
/// 图标为 null 的条目跳过（图标没加载出来时不画白块）并落一条 trace。
/// 异常不静默吞：单个来源抛异常落 trace（同文只打首条防刷屏）并继续下一个来源，不让一个来源拖垮整行。</summary>
internal static class DeviceHoverContent
{
    /// <summary>内容来源：输入家具，输出若干 buff；空枚举=无内容。</summary>
    internal delegate IEnumerable<HoverBuff> Provider(Furniture f);

    private static readonly List<Provider> Providers = new();

    /// <summary>登记一个内容来源（按登记顺序参与拼装）。</summary>
    internal static void Register(Provider provider)
    {
        if (provider != null) Providers.Add(provider);
    }

    /// <summary>该家具的悬停弹窗是否归本扩展管：官方四件套、箭塔、线圈及其派生行。其余家具不登记、不建节点。</summary>
    internal static bool IsCandidate(Furniture f) =>
        f != null && (DeviceXpMath.IsTrackedDevice(f.AgentConfigId) || ModDevices.IsModDevice(f.AgentConfigId));

    /// <summary>收集悬停 buff：按登记顺序调各来源，顺序保留；没有任何内容返回 null。
    /// 单个来源抛异常时落 trace（同文只打首条）并继续下一个来源。</summary>
    internal static List<HoverBuff> Build(Furniture f)
    {
        if (f == null) return null;
        List<HoverBuff> buffs = null;
        for (int i = 0; i < Providers.Count; i++)
        {
            var p = Providers[i];
            try
            {
                foreach (var buff in p(f))
                {
                    if (buff == null) continue;
                    if (buff.Icon == null) { WarnOnce("[Hover] buff " + buff.Id + " 图标为空，跳过"); continue; }
                    buffs ??= new List<HoverBuff>();
                    buffs.Add(buff);
                }
            }
            catch (Exception e) { WarnOnce("[Hover] content " + p.Method?.DeclaringType?.Name + "." + p.Method?.Name + ": " + e.Message); }
        }
        return buffs;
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
