using System;
using System.Collections.Generic;
using SurvivalLog.ModShared;
using GameCore.HotUpdate.Battle.Logic;    // Furniture / BaseAgent / BattleLogicWorld / TowerDeviceComponent

namespace SurvivalLog.EndlessGuard;

/// <summary>磁暴线圈联动增伤运行时（spec docs/superpowers/specs/2026-11-29-coil-link-damage-design.md §4）：
/// 在场线圈越多每一台伤害越高。GuardTicker 每 2 秒巡检一次（排在 TeslaCoil.OnStep 之后——行注入必须先于
/// 档位写入）：数在场台数 → 档位（CoilLinkMath）→ 把含 buff 的攻击力写进线圈的 Config_TowerDevice 行 →
/// 对每台在场线圈调官方 TowerDeviceComponent.OnInit(99006) 让官方自己重读。**零组件属性直写**（fixwave2
/// 架构：官方是组件值的唯一写入者，mod 只改官方读哪一行配置）。
/// 实证（实机 11-26 RVA，spec §3）：官方 buff 是常驻状态加缓存——BuffComponent.GetTalentEffectRatio
/// 0x30BBC00 先查 talentRatioCache，开火代码只读当前值，全链无"攻击前写入、攻击后还原"；组件攻击力的唯一
/// 官方写入方是 OnInit（0x30CC820，从配置行重快照全部数值，同时把开火计时器复位）；FireDevice（0x290BE40）
/// 开头读组件攻击力，全程不写。
/// 档位变化不设单独的"写入/还原"路径：行一改，全部线圈的组件攻击力都与期望不符，组件漂移核对自然让官方
/// 重读一遍；之后新落地的线圈官方建组件时读到的行已含 buff。稳态（台数不变）零写入、零 trace。
/// 已知代价（spec §4.7）：识别延迟最长 2 秒（线圈攻击间隔 2.2 秒，最多一发按旧档位结算）；档位变化那一刻
/// 全部线圈的开火计时器被官方 OnInit 复位一次，各最多延后一发。档位变化只有三种来路：放、拆、损毁线圈；运行中
/// 切换 Defense.CoilLinkEnabled（关=降回 1 档、再开=升回 N 档，各复位一次）；读档后首次通过就绪门的巡检
///（档位 1→N，在场线圈全部重读一次）。稳态不发生。
/// 行是进程内存态、AgentConfigId 不变、组件攻击力不进存档——拆 mod 无痕。
/// 收敛熔断：官方 OnInit 之后组件攻击力仍≠期望的线圈（游戏更新破坏了「OnInit=行值」才会出现）按 InstanceId
/// 记入 _unconverged 并记下当时的期望值，同期望值下不再重读、只留一条 trace——否则每 2 秒全部重读、开火
/// 计时器被反复复位；期望值变化（档位变）自动重试，表超 256 条清空。
/// 异常不静默吞：助手内 catch 落 trace（同文只打首条防刷屏），巡检整体异常由 GuardTicker 的 catch 落 trace。
/// AgentsListReady / CoilsInPlay（=DevicesInPlay 改过滤条件）/ GetComponent / GateOn 是 DeviceXpRuntime
/// 同款 private 成员的照抄副本（spec §6：该文件不改；仅把副本里静默的 catch 换成 WarnOnce 留痕）。</summary>
internal static class CoilLink
{
    /// <summary>当前已写入的档位（初值 1=无 buff）：buff 是否生效、生效到哪一档的唯一事实，伤害与悬停行都读它。</summary>
    internal static int AppliedTier { get; private set; } = 1;

    /// <summary>收敛熔断表（线圈 InstanceId → 当时未收敛的期望攻击力）：官方 OnInit 后组件攻击力仍≠期望的线圈
    /// 记入，同一期望值下不再对它重读；期望值变了即自动重试。稳态恒空。</summary>
    private static readonly Dictionary<long, int> _unconverged = new();

    /// <summary>巡检入口（GuardTicker 每 2 秒调一次）：① 就绪门（总开关关/世界未建/Agent 列表空=整步跳过，
    /// 不改 AppliedTier）② 枚举在场线圈 ③ 目标档位+期望攻击力（开关关=恒 1 档=还原）④ 取配置行（拿不到=
    /// 返回，不改 AppliedTier）⑤ 行漂移：行攻击力≠期望→重写 ⑥ 组件漂移：逐台 Attack≠期望→官方 OnInit
    /// 重读并计数，读后仍不符记入熔断表、同期望值下不再重读，单台异常只 trace 不拖累其余台 ⑦ 档位变了
    /// 打 link 行并记 AppliedTier；档位没变但 ⑤⑥ 有写入打 fix 行。稳态零写入、零 trace；整体异常由
    /// GuardTicker 的 catch 落 trace。</summary>
    internal static void OnStep()
    {
        if (!GateOn() || !AgentsListReady()) return;

        var coils = new List<Furniture>();
        coils.AddRange(CoilsInPlay());

        var linkOn = EndlessGuardPlugin.CoilLinkEnabled == null || EndlessGuardPlugin.CoilLinkEnabled.Value;
        var target = CoilLinkMath.TargetTier(coils.Count, linkOn);
        var expected = CoilLinkMath.BoostedAttack(TeslaCoil.BaseAttack, target);

        var dict = BagTable.Cm()?._Config_TowerDevice_Dict;
        if (dict == null || !dict.TryGetValue(TeslaCoil.Id, out var row) || row == null) return;

        var rowOld = row.Attack;
        var rowFixed = rowOld != expected;
        if (rowFixed) row.Attack = expected;

        if (_unconverged.Count > 256) _unconverged.Clear();   // 上限保护（DeviceXpHover.LastTrace 同款：超阈值整体清零）
        var reinit = 0;
        foreach (var f in coils)
        {
            try
            {
                var comp = GetComponent<TowerDeviceComponent>(f);
                if (comp == null || comp.Attack == expected) continue;
                var id = f.InstanceId;
                if (_unconverged.TryGetValue(id, out var stuckAt) && stuckAt == expected) continue;   // 熔断命中：该期望值下已证实不收敛，不再重读
                comp.OnInit(TeslaCoil.Id);
                reinit++;
                var actual = comp.Attack;
                if (actual == expected) { _unconverged.Remove(id); continue; }   // 收敛：清掉旧期望值下的残留
                _unconverged[id] = expected;
                WarnOnce($"[Coil] link reinit 未收敛 id={id} expected={expected} actual={actual}（官方 OnInit 后仍不符，该期望值下停止重读）");
            }
            catch (Exception e) { WarnOnce("[Coil] link reinit: " + e.Message); }
        }

        if (target != AppliedTier)
        {
            EndlessGuardPlugin.Trace($"[Coil] link N={coils.Count} tier={target} ×{CoilLinkMath.MultiplierFor(target):0.0} atk {CoilLinkMath.BoostedAttack(TeslaCoil.BaseAttack, AppliedTier)}→{expected} reinit={reinit}");
            AppliedTier = target;
        }
        else if (rowFixed || reinit > 0)
            EndlessGuardPlugin.Trace($"[Coil] link fix N={coils.Count} atk {rowOld}→{expected} reinit={reinit}");
    }

    /// <summary>悬停联动 buff 内容来源（Task 3 的 DeviceHoverContent 消费）：只读 AppliedTier，不做任何计算。
    /// 空家具/已销毁/非线圈/无 buff（档位 ≤1）=不产出；否则一条联动 buff（图标=内嵌闪电徽记，等级=AppliedTier，弹窗显示 Lv.N）。</summary>
    internal static IEnumerable<HoverBuff> HoverBuffs(Furniture f)
    {
        try
        {
            if (f == null || f.IsDead) yield break;
            if (DeviceXpMath.BaseCfgOf(f.AgentConfigId) != TeslaCoil.Id) yield break;
            if (AppliedTier <= 1) yield break;
        }
        catch (Exception e) { WarnOnce("[Coil] hoverBuffs: " + e.Message); yield break; }
        yield return new HoverBuff("coil_link", HoverIcons.CoilLink, AppliedTier);
    }

    // ===== 以下四个助手照抄 DeviceXpRuntime 的 private 成员（该文件不改，private 不能跨类用；副本的 catch 落 trace）=====

    /// <summary>场景就绪探测：世界单例已建且 GetAllAgent() 可枚举非空——防主菜单与读档半程的空窗；
    /// 异常/不可达=false（下轮再试）。</summary>
    private static bool AgentsListReady()
    {
        try
        {
            if (!GameCore.HotUpdate.BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return false;
            var all = GameCore.HotUpdate.BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
            return all != null && all.Count > 0;
        }
        catch (Exception e) { WarnOnce("[Coil] link ready: " + e.Message); return false; }
    }

    /// <summary>在场线圈枚举：GetAllAgent() → 滤 IsDead → TryCast&lt;Furniture&gt; → 基础行=线圈 id。
    /// 线圈不在经验名单，DeviceXpRuntime.DevicesInPlay 过滤不到它，故自带一份。世界未建/列表不可达=空枚举。</summary>
    private static IEnumerable<Furniture> CoilsInPlay()
    {
        if (!GameCore.HotUpdate.BaseSingleton<BattleLogicWorld>.IsInstanceCreated) yield break;
        Il2CppSystem.Collections.Generic.List<BaseAgent> all = null;
        try { all = GameCore.HotUpdate.BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent(); }
        catch (Exception e) { WarnOnce("[Coil] link enum: " + e.Message); yield break; }
        if (all == null) yield break;
        for (int i = 0; i < all.Count; i++)
        {
            Furniture f = null;
            try
            {
                var a = all[i];
                if (a == null || a.IsDead) continue;
                f = a.TryCast<Furniture>();
                if (f == null || DeviceXpMath.BaseCfgOf(f.AgentConfigId) != TeslaCoil.Id) continue;
            }
            catch (Exception e) { WarnOnce("[Coil] link agent: " + e.Message); continue; }   // 单个 il2cpp 代理病态不拖垮整轮巡检
            yield return f;
        }
    }

    /// <summary>组件按 Type 索引直达（agentComponentDictionary[Il2CppType]，无枚举 KeyValuePair 坑）。</summary>
    private static T GetComponent<T>(Furniture f) where T : GameCore.HotUpdate.BaseEntity
    {
        try
        {
            var dict = f != null ? f.agentComponentDictionary : null;
            if (dict == null) return null;
            return dict.TryGetValue(Il2CppInterop.Runtime.Il2CppType.From(typeof(T)), out var raw)
                ? raw?.TryCast<T>() : null;
        }
        catch (Exception e) { WarnOnce("[Coil] link comp: " + e.Message); return null; }
    }

    /// <summary>总开关门（Enabled 未初始化=放行，显式 false=还原官方）。GuardTicker 已先判一次，这里是二道闸。</summary>
    private static bool GateOn() => EndlessGuardPlugin.Enabled == null || EndlessGuardPlugin.Enabled.Value;

    /// <summary>一次性告警（FireDevicePatch.WarnOnce 同款）：同文只打首条防刷屏，换文重发。</summary>
    private static string _lastWarn;
    private static void WarnOnce(string line)
    {
        if (line == _lastWarn) return;
        _lastWarn = line;
        EndlessGuardPlugin.Trace(line);
    }
}
