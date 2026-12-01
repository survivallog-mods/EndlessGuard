using System;
using System.Collections.Generic;
using System.Reflection;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using HarmonyLib;
using UnityEngine;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 光棱塔支援合束 + 扩散运行时（spec §3.3 / §3.4 / §6.4）。每发光棱塔开火：
/// prefix 扫 7 格内同层未锁定的其他光棱塔为支援塔（最多 8），把合束攻击力 Round(40×(1+1.5N)) 临时写进组件
/// Attack，并给支援塔写一个「攻击间隔」长的锁定；官方 FireDevice 按合束值结算主目标伤害；postfix 对 N≥2 的
/// 开火结算扩散（命中点 1.5 格内其他丧尸各受 合束攻击力×40%，固定值，直调 Zombie.TakeHpDamage）并发 PrismFired
/// 事件；Attack 还原走 postfix（正常路径，幂等）+ finalizer（兜底：Harmony 在原方法抛异常时不跑 postfix、只跑 finalizer）。
/// 本仓库此前没有 finalizer 先例，IL2CPP 运行时未实证，所以不把还原只押在它身上。
///
/// 官方计时器实证（11-19 build，TowerCombatManager.TickDevices 0x2910270）：每轮 `[rbx+7C] -= dt` →
/// `RerollAttackInterval`（复位计时器）→ `FireDevice`，最多 4 发追帧。支援塔被本补丁跳过（锁定中）时计时器已经复位，
/// 所以它**丢一整发**，下一发在一个攻击间隔后（≈锁定到期）——与原版「支援塔被占用、浪费火力」一致。
///
/// 还原只放 finalizer：Harmony 在原方法抛异常时不跑 postfix，只跑 finalizer。
/// 不挂 [HarmonyBefore]/[HarmonyPriority]（顺序无关，已论证）：光棱塔不在经验名单，FireDevicePatch.Postfix 读到的
/// Attack 只影响被 Award 丢弃的 xp；DeviceFired 由 ArrowTowerFx 按家具 id 查表忽略；锁定跳过时无论两个 prefix 谁先，
/// 另一个 prefix 的状态都无害（FireDevicePatch 的 CoilFire 上一轮末已置 false）。
/// 不写配置行、不写组件（除一次开火窗口内的 Attack）、不进存档、不显示悬停。
/// </summary>
internal static class PrismForward
{
    /// <summary>主塔每发开火（与伤害同帧）。载荷为回收对象，当帧读完。</summary>
    internal static event Action<PrismFireEvent> PrismFired;

    private const float DefaultRange = 7f;          // 配置行读不到时的兜底（=PrismTower.InjectTower 的 AttackRange）
    private const float DefaultInterval = 1.8f;     // 支援塔组件读不到间隔时的兜底
    private const int LockTableMax = 256;

    /// <summary>支援锁定表：家具 InstanceId → 到期时刻（Time.time，缩放时间：暂停不消耗锁定）。按时间过期，无需主动清理。</summary>
    private static readonly Dictionary<long, float> Locks = new();
    private static readonly PrismFireEvent Ev = new();

    // 候选缓冲只在一次 prefix 内有效
    private static readonly List<Furniture> Candidates = new();
    private static readonly List<Vector3> CandidatePos = new();
    private static readonly List<int> Picked = new();

    private static bool _pending;
    private static int _baseAttack;
    private static long _mainTargetId;
    private static float _range = -1f;
    private static int _fireTraced, _lockTraced;
    private static string _lastWarn;

    /// <summary>支援半径 = 配置行射程（塔座起算的水平半径）。</summary>
    private static float Range
    {
        get
        {
            if (_range < 0f)
            {
                _range = DefaultRange;
                try
                {
                    var td = BaseSingleton<ConfigManager>.Instance?.FindTowerDevice(PrismTower.Id);
                    if (td != null && td.AttackRange > 0f) _range = td.AttackRange;
                }
                catch { }
            }
            return _range;
        }
    }

    /// <summary>该光棱塔是否处于支援锁定中（不能开火、不能作为别人的支援候选）。</summary>
    internal static bool IsLocked(long furnitureInstanceId)
    {
        try { return Locks.TryGetValue(furnitureInstanceId, out var until) && until > Time.time; }
        catch { return false; }
    }

    [HarmonyPatch]
    internal static class PrismFirePatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(TowerCombatManager), "FireDevice",
                new[]
                {
                    typeof(Furniture),
                    typeof(TowerDeviceComponent),
                    typeof(Il2CppSystem.Collections.Generic.IReadOnlyList<long>)
                });

        private static bool Prefix(Furniture furniture, TowerDeviceComponent device,
            Il2CppSystem.Collections.Generic.IReadOnlyList<long> aliveIds)
        {
            try
            {
                if (furniture == null || device == null) return true;
                if (DeviceXpMath.BaseCfgOf(furniture.AgentConfigId) != PrismTower.Id) return true;   // 非光棱塔：一次比较即出
                if (_pending) return true;                        // 上一发的还原未落地（或嵌套调用）：不动 Attack，留给它的 finalizer
                if (!GateOn()) return true;
                var id = furniture.InstanceId;
                if (IsLocked(id))
                {
                    TraceLimited(ref _lockTraced, 6, "[Prism] skip locked id=" + id);
                    return false;                                   // 计时器已复位：丢一发（见类头）
                }
                var fwd = EndlessGuardPlugin.PrismForwardingEnabled == null || EndlessGuardPlugin.PrismForwardingEnabled.Value;

                Ev.Reset();
                Ev.MainId = id;
                SnapshotTarget(aliveIds);
                if (fwd)
                {
                    PickSupport(furniture);                         // 开关关：不扫候选、不锁，但事件照发（主光束特效仍要显示）
                    LockSupporters();
                }
                Ev.TotalDamage = fwd ? PrismForwardMath.BoostedAttack(device.Attack, Ev.SupportCount) : device.Attack;
                _baseAttack = device.Attack;
                _pending = true;
                if (fwd) device.Attack = Ev.TotalDamage;            // 最后一句：此后不得再有可抛异常的语句
            }
            catch (Exception e) { WarnOnce("[Prism] prefix: " + e.Message); return true; }
            return true;
        }

        private static void Postfix(Furniture furniture, TowerDeviceComponent device)
        {
            try
            {
                if (!_pending || furniture == null || Ev.MainId != furniture.InstanceId) return;   // 锁定跳过的那次没有 pending
                var n = Ev.SupportCount;
                var boosted = Ev.TotalDamage;
                var baseAtk = _baseAttack;
                device.Attack = _baseAttack;                      // 还原（正常路径）；finalizer 见 _pending=false 即跳过，幂等
                _pending = false;
                if (n >= PrismForwardMath.DiffusionMinSupport && !float.IsNaN(Ev.Target.y)) ApplyDiffusion();
                try { PrismFired?.Invoke(Ev); }
                catch (Exception e) { EndlessGuardPlugin.Trace("[Prism] PrismFired 消费者异常: " + e.Message); }
                if (_fireTraced < 6)
                {
                    _fireTraced++;
                    EndlessGuardPlugin.Trace("[Prism] fire N=" + n + " atk " + baseAtk + "→" + boosted
                                             + " sup=[" + string.Join(",", Ev.SupporterIds) + "] diff=" + Ev.DiffusionTargets.Count
                                             + "（下一发 base 应回 " + baseAtk + "：还原的直接证据）");
                }
            }
            catch (Exception e) { WarnOnce("[Prism] postfix: " + e.Message); }
        }

        /// <summary>任何路径都跑（含原方法抛异常）：Attack 还原的兜底。正常路径已由 postfix 还原并清 _pending，此处跳过。</summary>
        private static Exception Finalizer(Furniture furniture, TowerDeviceComponent device, Exception __exception)
        {
            try { if (_pending && device != null) device.Attack = _baseAttack; }
            catch (Exception e) { WarnOnce("[Prism] finalizer: " + e.Message); }
            _pending = false;
            return __exception;
        }
    }

    /// <summary>prefix 内快照主目标：aliveIds 首个 → 逻辑位 + 躯干高；解析失败 Target=NaN（本发不扩散）。</summary>
    private static void SnapshotTarget(Il2CppSystem.Collections.Generic.IReadOnlyList<long> aliveIds)
    {
        _mainTargetId = 0;
        Ev.TargetFeet = Vector3.zero;
        var list = aliveIds != null ? aliveIds.TryCast<Il2CppSystem.Collections.Generic.List<long>>() : null;
        if (list == null || list.Count == 0) return;
        var id = list[0];
        if (id == 0) return;
        var tc = TeslaCoilFx.GetComp<TransformComponent>(BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAgent(id));
        if (tc == null) return;
        var p = tc.Position;
        _mainTargetId = id;
        Ev.TargetFeet = p;
        Ev.Target = p + Vector3.up * TeslaCoilFx.BodyHeightOf(id, p);
    }

    /// <summary>选支援塔：7 格内、同层、未锁定、非自身的光棱塔，按距离升序最多 8 座。</summary>
    private static void PickSupport(Furniture main)
    {
        var mainPos = LogicPos(main);
        if (!mainPos.HasValue) return;
        Candidates.Clear();
        CandidatePos.Clear();
        Collect(mainPos.Value, main.InstanceId);
        if (Candidates.Count == 0) return;
        var px = mainPos.Value;
        Picked.Clear();
        Picked.AddRange(PrismForwardMath.PickSupporters(Candidates.Count, _ => true, i =>
        {
            var d = CandidatePos[i] - px;
            return d.x * d.x + d.z * d.z;
        }));
        for (var k = 0; k < Picked.Count; k++)
        {
            Ev.SupporterIds.Add(Candidates[Picked[k]].InstanceId);
            Ev.SupporterOrigins.Add(CandidatePos[Picked[k]]);
        }
        Ev.SupportCount = Picked.Count;
    }

    private static void Collect(Vector3 mainPos, long mainId)
    {
        if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return;
        var all = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
        if (all == null) return;
        var range = Range;
        for (var i = 0; i < all.Count; i++)
        {
            try
            {
                var f = all[i]?.TryCast<Furniture>();
                if (f == null || f.IsDead || f.InstanceId == mainId) continue;
                if (DeviceXpMath.BaseCfgOf(f.AgentConfigId) != PrismTower.Id) continue;
                if (IsLocked(f.InstanceId)) continue;
                var p = LogicPos(f);
                if (!p.HasValue) continue;
                if (!PrismForwardMath.InSupportRange(p.Value.x - mainPos.x, p.Value.y - mainPos.y, p.Value.z - mainPos.z, range)) continue;
                Candidates.Add(f);
                CandidatePos.Add(p.Value);
            }
            catch (Exception e) { WarnOnce("[Prism] enum: " + e.Message); }
        }
    }

    /// <summary>给每座支援塔写锁：到期 = 现在 + 该塔自己的攻击间隔（读不到退 1.8 s）。</summary>
    private static void LockSupporters()
    {
        if (Picked.Count == 0) return;
        if (Locks.Count > LockTableMax) Locks.Clear();
        var now = Time.time;
        for (var k = 0; k < Picked.Count; k++)
        {
            try
            {
                var f = Candidates[Picked[k]];
                var comp = TeslaCoilFx.GetComp<TowerDeviceComponent>(f);
                var interval = comp != null && comp.AttackIntervalSeconds > 0f ? comp.AttackIntervalSeconds : DefaultInterval;
                Locks[f.InstanceId] = now + interval;
            }
            catch (Exception e) { WarnOnce("[Prism] lock: " + e.Message); }
        }
    }

    /// <summary>扩散：命中点 1.5 格内、同层、非主目标的丧尸各受 Round(合束攻击力×0.4)，直调官方扣血入口。</summary>
    private static void ApplyDiffusion()
    {
        if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return;
        var all = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
        if (all == null) return;
        var dmg = PrismForwardMath.DiffusionDamage(Ev.TotalDamage, Ev.SupportCount);
        if (dmg <= 0) return;
        var t = Ev.Target;
        for (var i = 0; i < all.Count; i++)
        {
            try
            {
                var z = all[i]?.TryCast<Zombie>();
                if (z == null || z.IsDead) continue;
                var id = z.InstanceId;
                if (id == _mainTargetId) continue;
                var tc = TeslaCoilFx.GetComp<TransformComponent>(z);
                if (tc == null) continue;
                var p = tc.Position;
                if (!PrismForwardMath.InDiffusionRange(p.x - t.x, p.y - Ev.TargetFeet.y, p.z - t.z)) continue;
                z.TakeHpDamage(dmg);
                Ev.DiffusionTargets.Add(p + Vector3.up * TeslaCoilFx.BodyHeightOf(id, p));
            }
            catch (Exception e) { WarnOnce("[Prism] diffusion: " + e.Message); }
        }
    }

    private static Vector3? LogicPos(BaseAgent a)
    {
        try { return TeslaCoilFx.GetComp<TransformComponent>(a)?.Position; }
        catch { return null; }
    }

    /// <summary>总开关 + 光棱塔开关的门（未初始化=放行）。</summary>
    private static bool GateOn() =>
        (EndlessGuardPlugin.Enabled == null || EndlessGuardPlugin.Enabled.Value)
        && (EndlessGuardPlugin.PrismTowerEnabled == null || EndlessGuardPlugin.PrismTowerEnabled.Value);

    /// <summary>限次 trace（前 max 条）。</summary>
    private static void TraceLimited(ref int counter, int max, string line)
    {
        if (counter++ >= max) return;
        EndlessGuardPlugin.Trace(line);
    }

    /// <summary>一次性告警（FireDevicePatch.WarnOnce 同款）：同文只打首条防刷屏，换文重发。</summary>
    private static void WarnOnce(string line)
    {
        if (line == _lastWarn) return;
        _lastWarn = line;
        EndlessGuardPlugin.Trace(line);
    }
}
