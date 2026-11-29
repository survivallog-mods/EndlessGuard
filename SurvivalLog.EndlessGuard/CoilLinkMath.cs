using System;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 磁暴线圈联动增伤——纯数值内核（Task 1，spec §2.1/§2.2/§2.4：
/// docs/superpowers/specs/2026-11-29-coil-link-damage-design.md）。在场台数 → 档位 → 倍率/攻击力/联动行文案，
/// 后续巡检、配置行写入、悬停显示全部消费本类，不自带逻辑。
/// 纯托管 BCL 代码：零 BepInEx/Il2Cpp/UnityEngine 引用——Tests 工程按单文件链接（与 DeviceXpMath 同模式）。
/// 约定：档位 1..5；倍率表下标=档位−1；取整一律 Math.Round(..., MidpointRounding.AwayFromZero)。
/// </summary>
internal static class CoilLinkMath
{
    /// <summary>联动档位上限（在场台数封顶 5，spec §2.1）。</summary>
    internal const int MaxCount = 5;

    /// <summary>各档伤害倍率 ×1.0 / ×1.2 / ×1.5 / ×2.0 / ×3.0（spec §2.2 作者决议，写死不进 cfg），下标=档位−1。</summary>
    internal static readonly float[] Multipliers = { 1.0f, 1.2f, 1.5f, 2.0f, 3.0f };

    /// <summary>在场台数 → 档位：夹到 1..MaxCount（0 台=1 档，不产生 buff）。</summary>
    internal static int TierOf(int count) => Math.Min(Math.Max(count, 1), MaxCount);

    /// <summary>目标档位：开关关闭恒 1 档（调用方据此把已生效的加成还原）。</summary>
    internal static int TargetTier(int count, bool enabled) => enabled ? TierOf(count) : 1;

    /// <summary>在场台数 → 伤害倍率。</summary>
    internal static float MultiplierFor(int count) => Multipliers[TierOf(count) - 1];

    /// <summary>伤害百分比 = 倍率 × 100，AwayFromZero 取整（联动行文案用）。作者 2026-11-29 实机定：显示相对原伤害的总量（5 台 = 300%），不显示增量。</summary>
    internal static int DamagePercent(int count) =>
        (int)Math.Round(MultiplierFor(count) * 100f, MidpointRounding.AwayFromZero);

    /// <summary>联动后的攻击力：baseAttack ≤ 0 原样返回（不做乘法）；否则 baseAttack × 倍率，AwayFromZero 取整。</summary>
    internal static int BoostedAttack(int baseAttack, int count)
    {
        if (baseAttack <= 0) return baseAttack;
        return (int)Math.Round(baseAttack * MultiplierFor(count), MidpointRounding.AwayFromZero);
    }

    /// <summary>悬停弹窗联动行：档位 &lt; 2 返回空串；否则 "联动 {档位} 台 · 伤害 {总量百分比}%"（间隔号 U+00B7）。</summary>
    internal static string BuffLine(int count)
    {
        var tier = TierOf(count);
        return tier < 2 ? string.Empty : $"联动 {tier} 台 · 伤害 {DamagePercent(count)}%";
    }
}
