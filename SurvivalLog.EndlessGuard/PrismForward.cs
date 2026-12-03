using System;
using System.Collections.Generic;
using System.Reflection;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.Battle.Show;
using HarmonyLib;
using UnityEngine;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 光棱塔支援网运行时（数值见 PrismForwardMath）。每发光棱塔开火：prefix 先接力选支援网得 N，射程提到 Range(N)，射程内没丧尸就
/// 不当主塔（跳过官方开火，不拉支援）；否则每座支援塔扣一半单发电费、和主塔一样重新走一个（缩短后的）攻击间隔，再把合束攻击力
/// Round(40×(1+1.5N)) 与射程临时写进组件；官方 FireDevice 按临时值结算主目标伤害；postfix 对 N≥2 的开火结算扩散（命中点 2 格内
/// 其他丧尸各受 合束攻击力×扩散比例，直调 Zombie.TakeHpDamage）并发 PrismFired 事件；Attack / AttackRangeSqr 还原走 postfix
///（正常路径，幂等）+ finalizer（兜底：Harmony 在原方法抛异常时不跑 postfix、只跑 finalizer）。
///
/// 一座塔一个计时器（支援也算攻击），没有独立的支援锁定。官方计时器 AttackTimerSeconds 是「自上次开火起已过秒数」：
/// 11-19 build `TowerCombatManager.TickDevices` 0x2910270 每 0.25 s 一次 `[rbx+7C] += dt`，够 `CurrentIntervalSeconds`
///（`RerollAttackInterval` = 配置间隔 × 随机 0.8~1.2 × 天赋）就减掉阈值、重掷、`FireDevice`，最多 4 发追帧；
/// **不看有没有目标**（空放照样调 FireDevice）。所以「下一次开火提前到 间隔×(1−c)」= 把计时器预置成 间隔×c。
/// 主塔的间隔官方刚重掷过；支援塔先调官方 `RerollAttackInterval`（只写 CurrentIntervalSeconds，无别的副作用）再预置——
/// 每座都拿新的随机间隔，下一发由谁当主塔才会轮换（沿用旧间隔会让间隔短的那座一直抢先、别的塔永远轮不到）。
///
/// 主目标（实机修正）：FireDevice 入参 aliveIds 是**全场存活丧尸清单**，不是本塔的受击目标——实际目标在官方方法
/// 内部按射程裁定（DeviceXpRuntime.FireDevicePatch 头注同款实证）。与线圈 CoilFired 同口径：原方法执行期间捕获第一次
/// Zombie.TakeHpDamage 的丧尸与逻辑位作主目标（PrismHitCapturePatch）；未捕获（闪避 / 无命中）= 本发不扩散、不显示。
///
/// finalizer 只做还原兜底：Harmony 在原方法抛异常时不跑 postfix，只跑 finalizer。
/// 不挂 [HarmonyBefore]/[HarmonyPriority]（顺序无关，已论证）：光棱塔不在经验名单，FireDevicePatch.Postfix 读到的
/// Attack 只影响被 Award 丢弃的 xp；DeviceFired 由 ArrowTowerFx 按家具 id 查表忽略。
/// 不写配置行、不写组件（除一次开火窗口内的 Attack / AttackRangeSqr）、不进存档、不显示悬停。
/// </summary>
internal static class PrismForward
{
    /// <summary>主塔每发开火（与伤害同帧）。载荷为回收对象，当帧读完。</summary>
    internal static event Action<PrismFireEvent> PrismFired;

    /// <summary>支援塔每支援一次的电费 = 主塔单发单价 × 此比例（作者 2026-12-03 定：40 → 20）。</summary>
    private const float SupportCostRatio = 0.5f;

    private static readonly PrismFireEvent Ev = new();

    // 候选缓冲只在一次 prefix 内有效
    private static readonly List<Furniture> Candidates = new();
    private static readonly List<Vector3> CandidatePos = new();
    private static readonly List<SupportLink> Links = new();

    private static bool _pending, _capturing;
    private static int _baseAttack;
    private static float _baseRangeSqr, _rangeNow, _supportCost;
    private static long _mainTargetId, _hitId, _mainShowId;
    private static Vector3 _hitPos;
    private static Vector3? _mainPos;
    private static int _fireTraced, _idleTraced, _diffTraced;
    private static string _lastWarn;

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

        private static bool Prefix(Furniture furniture, TowerDeviceComponent device)
        {
            try
            {
                if (furniture == null || device == null) return true;
                if (DeviceXpMath.BaseCfgOf(furniture.AgentConfigId) != PrismTower.Id) return true;   // 非光棱塔：一次比较即出
                if (_pending) return true;                        // 上一发的还原未落地（或嵌套调用）：不动组件，留给它的 finalizer
                if (!GateOn()) return true;
                var fwd = EndlessGuardPlugin.PrismForwardingEnabled == null || EndlessGuardPlugin.PrismForwardingEnabled.Value;

                Ev.Reset();
                Ev.MainId = furniture.InstanceId;
                _mainShowId = furniture.ShowInstanceId;         // 扩散命中的 DeviceFired 通知用（设备 showId）
                _baseAttack = device.Attack;
                _baseRangeSqr = device.AttackRangeSqr;
                _supportCost = 0f;
                var n = 0;
                if (fwd)
                {
                    PickSupport(furniture);
                    n = Links.Count;
                    _rangeNow = PrismForwardMath.Range(n);
                    if (n > 0 && _mainPos.HasValue && !HasTarget(_mainPos.Value, _rangeNow * _rangeNow))
                    {
                        TraceLimited(ref _idleTraced, 6, "[Prism] idle id=" + Ev.MainId + " N=" + n + " rng=" + _rangeNow.ToString("0.##"));
                        return false;                           // 射程内没丧尸：不当主塔、不拉支援、不动计时器
                    }
                    Ev.TotalDamage = PrismForwardMath.BoostedAttack(_baseAttack, n);
                    FillSupporters();
                    if (n > 0) SpendSupporters(device, PrismForwardMath.IntervalCut(n));
                }
                else
                {
                    Ev.TotalDamage = device.Attack;              // 开关关：不选网、不扣电、不缩冷却，但事件照发（主光束特效仍要显示）
                }
                _pending = true;
                _hitId = 0;
                _capturing = true;                                // 原方法执行期间：PrismHitCapturePatch 记主目标
                if (n > 0)
                {
                    device.AttackRangeSqr = _rangeNow * _rangeNow;   // 最后两句：此后不得再有可抛异常的语句
                    device.Attack = Ev.TotalDamage;
                }
            }
            catch (Exception e) { _capturing = false; WarnOnce("[Prism] prefix: " + e.Message); return true; }
            return true;
        }

        private static void Postfix(Furniture furniture, TowerDeviceComponent device)
        {
            try
            {
                if (!_pending || furniture == null || Ev.MainId != furniture.InstanceId) return;
                _capturing = false;                               // 先关窗口：下面扩散自己打的 TakeHpDamage 不进捕获
                var n = Ev.SupportCount;
                var boosted = Ev.TotalDamage;
                var baseAtk = _baseAttack;
                device.Attack = _baseAttack;                      // 还原（正常路径）；finalizer 见 _pending=false 即跳过，幂等
                device.AttackRangeSqr = _baseRangeSqr;
                _pending = false;
                ResolveTarget();
                var traced = _fireTraced < 12;                     // 诊断只在留痕的前几发做（要再枚举一遍 agent）
                var cnt = traced ? CountZombies(furniture) : (0, 0, 0);
                if (n >= PrismForwardMath.DiffusionMinSupport && !float.IsNaN(Ev.Target.y)) ApplyDiffusion();
                try { PrismFired?.Invoke(Ev); }
                catch (Exception e) { EndlessGuardPlugin.Trace("[Prism] PrismFired 消费者异常: " + e.Message); }
                if (traced)
                {
                    _fireTraced++;
                    EndlessGuardPlugin.Trace("[Prism] fire id=" + Ev.MainId + " t=" + Time.time.ToString("F2")
                                             + " iv=" + (device != null ? device.CurrentIntervalSeconds.ToString("0.##") : "?")
                                             + " N=" + n + " atk " + baseAtk + "→" + boosted
                                             + " rng=" + _rangeNow.ToString("0.##")
                                             + " supCost=" + _supportCost.ToString("0.##") + "×" + n
                                             + " sup=[" + string.Join(",", Ev.SupporterIds) + "] diff=" + Ev.DiffusionTargets.Count
                                             + " tgt=" + TargetDesc(furniture)
                                             + " inRange=" + cnt.Item1 + " near=" + cnt.Item2 + "/" + cnt.Item3
                                             + "（下一发 base 应回 " + baseAtk + "：还原的直接证据）");
                }
            }
            catch (Exception e) { WarnOnce("[Prism] postfix: " + e.Message); }
        }

        /// <summary>任何路径都跑（含原方法抛异常）：Attack / AttackRangeSqr 还原的兜底。正常路径已由 postfix 还原并清 _pending，此处跳过。
        /// 只还原本次开火主塔自己的组件（按 InstanceId 认主），不碰别的塔。</summary>
        private static Exception Finalizer(Furniture furniture, TowerDeviceComponent device, Exception __exception)
        {
            try
            {
                if (_pending && device != null && furniture != null && Ev.MainId == furniture.InstanceId)
                {
                    device.Attack = _baseAttack;
                    device.AttackRangeSqr = _baseRangeSqr;
                }
            }
            catch (Exception e) { WarnOnce("[Prism] finalizer: " + e.Message); }
            _capturing = false;
            _pending = false;
            return __exception;
        }
    }

    /// <summary>主目标捕获：光棱塔开火窗口内（PrismFirePatch 置位）第一次调用 TakeHpDamage 的丧尸 = 官方 FireDevice 选定的
    /// 受击目标。线圈 ZombieTakeHpDamagePatch 同款锚点，各记各的状态互不依赖。</summary>
    [HarmonyPatch]
    internal static class PrismHitCapturePatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(Zombie), "TakeHpDamage", new[] { typeof(int) });

        private static void Prefix(Zombie __instance)
        {
            if (!_capturing || _hitId != 0) return;               // 非光棱塔开火窗口：一次比较即出
            try
            {
                var tc = TeslaCoilFx.GetComp<TransformComponent>(__instance);
                if (tc == null) return;
                _hitId = __instance.InstanceId;
                _hitPos = tc.Position;
            }
            catch { }
        }
    }

    /// <summary>主目标 = 开火窗口内捕获的受击丧尸（位置取受击瞬间的逻辑位）；躯干高沿用线圈的量法。
    /// 未捕获时 Target 保持 Reset 置的 NaN：本发不扩散、不显示。</summary>
    private static void ResolveTarget()
    {
        _mainTargetId = _hitId;
        if (_hitId == 0) return;
        Ev.TargetFeet = _hitPos;
        Ev.Target = _hitPos + Vector3.up * TeslaCoilFx.BodyHeightOf(_hitId, _hitPos);
    }

    /// <summary>trace 用：主目标 id 与它到主塔的水平距离（「光束终点在射程内」的直接证据）。</summary>
    private static string TargetDesc(Furniture main)
    {
        if (_hitId == 0) return "none";
        var mp = LogicPos(main);
        if (!mp.HasValue) return _hitId.ToString();
        var d = _hitPos - mp.Value;
        return _hitId + "@" + Mathf.Sqrt(d.x * d.x + d.z * d.z).ToString("0.##");
    }

    /// <summary>trace 诊断（扩散是否生效的现场）：① 本发射程内的活丧尸数（0=空放；>0 且未命中=被官方闪避）；
    /// ② 主目标扩散半径内的其他活丧尸数（只看水平距离）；③ 其中同层的数。② 与 diff 不一致才是判定或扣血有问题。</summary>
    private static (int, int, int) CountZombies(Furniture main)
    {
        int inRange = 0, near = 0, nearFloor = 0;
        try
        {
            var mp = LogicPos(main);
            var range = _rangeNow;
            var hasTarget = _hitId != 0;
            var all = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
            for (var i = 0; i < (all != null ? all.Count : 0); i++)
            {
                var z = all[i]?.TryCast<Zombie>();
                if (z == null || z.IsDead || z.InstanceId == _hitId) continue;
                var p = TeslaCoilFx.GetComp<TransformComponent>(z)?.Position;
                if (!p.HasValue) continue;
                if (mp.HasValue)
                {
                    var dx = p.Value.x - mp.Value.x; var dz = p.Value.z - mp.Value.z;
                    if (dx * dx + dz * dz <= range * range) inRange++;
                }
                if (!hasTarget) continue;
                var ex = p.Value.x - _hitPos.x; var ez = p.Value.z - _hitPos.z;
                if (ex * ex + ez * ez > PrismForwardMath.DiffusionRadius * PrismForwardMath.DiffusionRadius) continue;
                near++;
                if (Mathf.Abs(p.Value.y - _hitPos.y) <= PrismForwardMath.FloorTolerance) nearFloor++;
            }
        }
        catch (Exception e) { WarnOnce("[Prism] count: " + e.Message); }
        return (inRange, near, nearFloor);
    }

    /// <summary>选支援网：全部其他光棱塔为候选，PrismForwardMath.PickNetwork 从主塔逐层接力取最多 8 座。</summary>
    private static void PickSupport(Furniture main)
    {
        Candidates.Clear();
        CandidatePos.Clear();
        Links.Clear();
        _mainPos = LogicPos(main);
        if (!_mainPos.HasValue) return;
        Collect(main.InstanceId);
        if (Candidates.Count == 0) return;
        var px = _mainPos.Value.x; var py = _mainPos.Value.y; var pz = _mainPos.Value.z;
        Links.AddRange(PrismForwardMath.PickNetwork(Candidates.Count, _ => true, i =>
        {
            var d = CandidatePos[i];
            return (d.x - px, d.y - py, d.z - pz);
        }));
    }

    /// <summary>把入选网写进事件：支援塔位 + 各自的上家位（直连 = 主塔；接力 = 它连着的那座塔）。</summary>
    private static void FillSupporters()
    {
        Ev.SupportCount = Links.Count;
        for (var k = 0; k < Links.Count; k++)
        {
            var link = Links[k];
            Ev.SupporterIds.Add(Candidates[link.Idx].InstanceId);
            Ev.SupporterOrigins.Add(CandidatePos[link.Idx]);
            Ev.SupporterTo.Add(link.Parent < 0 ? new Vector3(float.NaN, float.NaN, float.NaN) : CandidatePos[Links[link.Parent].Idx]);
        }
    }

    private static void Collect(long mainId)
    {
        if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return;
        var all = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
        if (all == null) return;
        for (var i = 0; i < all.Count; i++)
        {
            try
            {
                var f = all[i]?.TryCast<Furniture>();
                if (f == null || f.IsDead || f.InstanceId == mainId) continue;
                if (DeviceXpMath.BaseCfgOf(f.AgentConfigId) != PrismTower.Id) continue;
                var p = LogicPos(f);
                if (!p.HasValue) continue;
                Candidates.Add(f);
                CandidatePos.Add(p.Value);
            }
            catch (Exception e) { WarnOnce("[Prism] enum: " + e.Message); }
        }
    }

    /// <summary>官方 FireDevice 的选目标口径（0x290B8F7..0x290BA12）：活丧尸、到塔座的水平距离平方 ≤ 射程平方。
    /// 枚举不了按「有目标」放行（退化为普通开火），不因读不到清单吞掉真目标。</summary>
    private static bool HasTarget(Vector3 towerPos, float rangeSqr)
    {
        try
        {
            var all = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
            if (all == null) return true;
            for (var i = 0; i < all.Count; i++)
            {
                var z = all[i]?.TryCast<Zombie>();
                if (z == null || z.IsDead) continue;
                var p = TeslaCoilFx.GetComp<TransformComponent>(z)?.Position;
                if (!p.HasValue) continue;
                var dx = p.Value.x - towerPos.x; var dz = p.Value.z - towerPos.z;
                if (dx * dx + dz * dz <= rangeSqr) return true;
            }
            return false;
        }
        catch { return true; }
    }

    /// <summary>支援也算攻击：主塔与每座支援塔都重新走一个攻击间隔（缩短后，见类头的计时器方向）。
    /// 支援塔另扣 SupportCostRatio × 单发电费，走官方扣储电 + 战斗面板统计两个入口（官方 2 组电费折扣同样适用）。</summary>
    private static void SpendSupporters(TowerDeviceComponent mainDevice, float advance)
    {
        mainDevice.AttackTimerSeconds = mainDevice.CurrentIntervalSeconds * advance;
        var unit = mainDevice.PowerCostPerHit;
        _supportCost = unit > 0f ? unit * SupportCostRatio * Mathf.Max(0f, 1f - PowerManager.GetPowerCostGroupRatio(2)) : 0f;
        var world = BaseSingleton<BattleLogicWorld>.Instance;
        var power = world?._PowerManager;
        var tower = world?._TowerCombatManager;
        var clock = tower != null ? tower.CombatClockSeconds : 0f;
        for (var k = 0; k < Links.Count; k++)
        {
            try
            {
                var comp = TeslaCoilFx.GetComp<TowerDeviceComponent>(Candidates[Links[k].Idx]);
                if (comp == null) continue;
                comp.RerollAttackInterval();
                comp.AttackTimerSeconds = comp.CurrentIntervalSeconds * advance;
                if (power != null && _supportCost > 0f)
                {
                    power.ConsumeStoredPower(_supportCost);
                    comp.RecordFireConsumption(clock, _supportCost);
                }
            }
            catch (Exception e) { WarnOnce("[Prism] spend: " + e.Message); }
        }
    }

    /// <summary>扩散：命中点 2 格内、同层、非主目标的丧尸各受 Round(合束攻击力×扩散比例)，直调官方扣血入口。</summary>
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
                var hp0 = z.CurrentHP;
                z.TakeHpDamage(dmg);
                var notified = NotifyHit(z);                    // 表现同步：血条 / 受击反馈 / 音效都靠这条通知
                if (_diffTraced < 6)
                {
                    _diffTraced++;
                    var dx = p.x - t.x; var dz = p.z - t.z;
                    EndlessGuardPlugin.Trace("[Prism] diffusion dmg=" + dmg + " id=" + id + " d="
                                             + Mathf.Sqrt(dx * dx + dz * dz).ToString("0.##") + " dy=" + (p.y - Ev.TargetFeet.y).ToString("0.##")
                                             + " hp " + hp0 + "→" + z.CurrentHP + (notified ? "" : " notify=FAIL"));   // 扩散确实扣血的直接证据
                }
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

    /// <summary>扩散命中的表现同步。官方 FireDevice 在每次 TakeHpDamage 之后发 EnumNotify_TowerDefense.DeviceFired
    ///（设备 showId、丧尸 showId、受击后血量比例），表现层 TowerDefenseShowManager.OnDeviceFired 据此刷血条、放受击特效与音效；
    /// Zombie.TakeHpDamage 自身只改 HP 字段（致死才转死亡处理），不发通知——首版只调扣血，逻辑上已生效但圈内丧尸血条不动，
    /// 实机看起来就是「扩散没生效」。参数与官方逐项同口径（反汇编 11-19 FireDevice 0x290BC35..0x290BCE5）：
    /// 比例 = 受击后 HP / MaxHP，MaxHP ≤ 0 按 1。
    /// 通知的唯一处理者就是 OnDeviceFired（dump 全库仅此一处），这里直接调它而不经 NotifyGlobal&lt;long,long,float&gt;：
    /// interop 泛型方法调用走 BepInEx 的泛型钩子回退路径，本仓库 2026-12-02 夜的全局音量事故与同一机制的调用时间吻合，
    /// 不再冒险；非泛型直调与 PrismHitSoundPatch 的 PlayDeviceHitSfx 同款（实机已证可用）。</summary>
    private static bool NotifyHit(Zombie z)
    {
        try
        {
            var max = z.MaxHP;
            var show = BaseSingleton<BattleShowWorld>.Instance?._TowerDefenseShowManager;
            if (show == null) { WarnOnce("[Prism] notify: TowerDefenseShowManager 未就绪"); return false; }
            show.OnDeviceFired(_mainShowId, z.ShowInstanceId, z.CurrentHP / (float)(max > 0 ? max : 1));
            return true;
        }
        catch (Exception e) { WarnOnce("[Prism] notify: " + e.Message); return false; }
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
