using System;
using System.Collections.Generic;
using System.Linq;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 光棱塔支援合束 + 扩散——纯数值内核（spec §3.3 / §3.4 / §5.2：
/// docs/superpowers/specs/2026-12-01-prism-tower-design.md）。支援塔数 → 合束攻击力 / 扩散伤害 / 光束增粗倍率，
/// 以及支援候选与扩散目标的范围判定；开火补丁与特效全部消费本类，不自带逻辑。
/// 纯托管 BCL 代码：零 BepInEx/Il2Cpp/UnityEngine 引用——Tests 工程按单文件链接（与 CoilLinkMath 同模式）。
/// 原版口径（rulesmd.ini）：伤害 = 主武器 × (1 + 支援塔数 × PrismSupportModifier 150%)，PrismSupportMax=8。
/// 扩散是 mod 扩展（作者决议）：支援塔 ≥2 时，命中点 1.5 格内每只各受 合束攻击力 × 40%（固定，无衰减）。
/// 取整一律 Math.Round(..., MidpointRounding.AwayFromZero)。
/// </summary>
internal static class PrismForwardMath
{
    /// <summary>支援塔上限（原版 PrismSupportMax=8，不含主塔）。</summary>
    internal const int MaxSupport = 8;

    /// <summary>每座支援塔为基础攻击加成的比例（原版 PrismSupportModifier=150%）。</summary>
    internal const float SupportBonus = 1.5f;

    /// <summary>扩散伤害占合束攻击力的比例（作者决议 40%）。</summary>
    internal const float DiffusionRatio = 0.4f;

    /// <summary>触发扩散所需的最少支援塔数（作者决议：主 1 + 支援 2）。</summary>
    internal const int DiffusionMinSupport = 2;

    /// <summary>扩散半径（格 = 世界单位，含边界）。作者 2026-12-02 由 1.5 调为 2；
    /// 光波终态半径须同值（ModShared/PrismFxGeo.DiffusionRadius，共享源码不能引用 mod 程序集，两处须同步改）。</summary>
    internal const float DiffusionRadius = 2f;

    /// <summary>同层判定：|Δy| ≤ 此值视为同层（防跨楼层支援 / 隔层扩散）。</summary>
    internal const float FloorTolerance = 1.5f;

    /// <summary>主光束每座支援塔的增粗步长：宽度 × (1 + 0.15N)。</summary>
    internal const float ThickStep = 0.15f;

    /// <summary>支援塔数夹到 0..MaxSupport。</summary>
    internal static int ClampSupport(int n) => Math.Min(Math.Max(n, 0), MaxSupport);

    /// <summary>合束后的攻击力（不含天赋）：baseAttack ≤ 0 原样返回；否则 baseAttack × (1 + 1.5N)，AwayFromZero 取整。</summary>
    internal static int BoostedAttack(int baseAttack, int supportCount)
    {
        if (baseAttack <= 0) return baseAttack;
        return (int)Math.Round(baseAttack * (1f + SupportBonus * ClampSupport(supportCount)), MidpointRounding.AwayFromZero);
    }

    /// <summary>扩散伤害：支援塔 &lt; DiffusionMinSupport 为 0；否则 Round(boosted × 0.4)。</summary>
    internal static int DiffusionDamage(int boostedAttack, int supportCount)
    {
        if (ClampSupport(supportCount) < DiffusionMinSupport) return 0;
        return (int)Math.Round(boostedAttack * DiffusionRatio, MidpointRounding.AwayFromZero);
    }

    /// <summary>主光束宽度 / 亮度倍率：1 + 0.15N（N 夹到 0..MaxSupport）。</summary>
    internal static float BeamScale(int supportCount) => 1f + ThickStep * ClampSupport(supportCount);

    /// <summary>支援候选范围：同层（|dy| ≤ FloorTolerance）且水平距离 ≤ range（含边界）。</summary>
    internal static bool InSupportRange(float dx, float dy, float dz, float range) =>
        Math.Abs(dy) <= FloorTolerance && dx * dx + dz * dz <= range * range;

    /// <summary>扩散范围：同层且水平距离 ≤ DiffusionRadius（含边界）。</summary>
    internal static bool InDiffusionRange(float dx, float dy, float dz) =>
        InSupportRange(dx, dy, dz, DiffusionRadius);

    /// <summary>从 0..count−1 的候选里选支援塔：先滤掉 ineligible，再按 distSq 升序，最多 MaxSupport 个。
    /// OrderBy 为稳定排序：同距按下标先后。</summary>
    internal static List<int> PickSupporters(int count, Func<int, bool> eligible, Func<int, float> distSq) =>
        Enumerable.Range(0, Math.Max(count, 0)).Where(eligible).OrderBy(distSq).Take(MaxSupport).ToList();
}
