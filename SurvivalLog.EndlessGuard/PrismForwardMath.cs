using System;
using System.Collections.Generic;
using System.Linq;

namespace SurvivalLog.EndlessGuard;

/// <summary>一座入选的支援塔：Idx = 候选下标；Parent = 它直连的那座已入选塔在结果里的下标（-1 = 直连主塔）。</summary>
internal readonly struct SupportLink
{
    internal readonly int Idx, Parent;
    internal SupportLink(int idx, int parent) { Idx = idx; Parent = parent; }
}

/// <summary>
/// 光棱塔支援网——纯数值内核（作者 2026-12-03 定稿）。支援塔数 N 驱动全部加成：合束攻击力 / 扩散比例 / 射程 / 冷却，
/// 以及接力选网与范围判定；开火补丁与特效全部消费本类，不自带逻辑。
/// 纯托管 BCL 代码：零 BepInEx/Il2Cpp/UnityEngine 引用——Tests 工程按单文件链接（与 CoilLinkMath 同模式）。
/// 原版口径（rulesmd.ini）：伤害 = 主武器 × (1 + 支援塔数 × PrismSupportModifier 150%)，PrismSupportMax=8。
/// 接力支援 / 扩散 / 攻速 / 射程递增是 mod 扩展（作者决议）。
/// 取整一律 Math.Round(..., MidpointRounding.AwayFromZero)。
/// </summary>
internal static class PrismForwardMath
{
    /// <summary>支援塔上限（原版 PrismSupportMax=8，不含主塔；整张支援网一共 8 座）。</summary>
    internal const int MaxSupport = 8;

    /// <summary>每座支援塔为基础攻击加成的比例（原版 PrismSupportModifier=150%）。</summary>
    internal const float SupportBonus = 1.5f;

    /// <summary>触发扩散所需的最少支援塔数（主 1 + 支援 2）。</summary>
    internal const int DiffusionMinSupport = 2;

    /// <summary>扩散比例 = 30% + 5% × N（N=2 时 40%，之后每座 +5 个点，N=8 时 70%）。</summary>
    internal const float DiffusionBase = 0.3f, DiffusionStep = 0.05f;

    /// <summary>扩散半径（格 = 世界单位，含边界）。
    /// 光波终态半径须同值（ModShared/PrismFxGeo.DiffusionRadius，共享源码不能引用 mod 程序集，两处须同步改）。</summary>
    internal const float DiffusionRadius = 2f;

    /// <summary>同层判定：|Δy| ≤ 此值视为同层（每一条支援连线、扩散都按它判）。</summary>
    internal const float FloorTolerance = 1.5f;

    /// <summary>接力支援：相邻两座塔的水平距离 ≤ 此值且同层才连得上。</summary>
    internal const float SupportHop = 5f;

    /// <summary>射程（格）= 6 + 0.75 × N（单塔 6，满配 12）。</summary>
    internal const float RangeBase = 6f, RangeStep = 0.75f;

    /// <summary>冷却：每座支援塔让攻击间隔缩短 5%（N=8 时 40%）。主塔与支援塔共用。</summary>
    internal const float IntervalStep = 0.05f;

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

    /// <summary>扩散比例：支援塔 &lt; DiffusionMinSupport 为 0；否则 30% + 5% × N。</summary>
    internal static float DiffusionRatio(int supportCount) =>
        ClampSupport(supportCount) < DiffusionMinSupport ? 0f : DiffusionBase + DiffusionStep * ClampSupport(supportCount);

    /// <summary>扩散伤害：未触发为 0；否则 Round(boosted × 扩散比例)。</summary>
    internal static int DiffusionDamage(int boostedAttack, int supportCount)
    {
        var ratio = DiffusionRatio(supportCount);
        if (ratio <= 0f) return 0;
        return (int)Math.Round(boostedAttack * ratio, MidpointRounding.AwayFromZero);
    }

    /// <summary>射程（格）：6 + 0.75 × N。</summary>
    internal static float Range(int supportCount) => RangeBase + RangeStep * ClampSupport(supportCount);

    /// <summary>冷却缩短的比例：5% × N。合束后主塔与支援塔的冷却都是 间隔 × (1 − 此值)。</summary>
    internal static float IntervalCut(int supportCount) => IntervalStep * ClampSupport(supportCount);

    /// <summary>主光束宽度 / 亮度倍率：1 + 0.15N（N 夹到 0..MaxSupport）。</summary>
    internal static float BeamScale(int supportCount) => 1f + ThickStep * ClampSupport(supportCount);

    /// <summary>范围判定：同层（|dy| ≤ FloorTolerance）且水平距离 ≤ range（含边界）。支援连线传 SupportHop，扩散传 DiffusionRadius。</summary>
    internal static bool InSupportRange(float dx, float dy, float dz, float range) =>
        Math.Abs(dy) <= FloorTolerance && dx * dx + dz * dz <= range * range;

    /// <summary>扩散范围：同层且水平距离 ≤ DiffusionRadius（含边界）。</summary>
    internal static bool InDiffusionRange(float dx, float dy, float dz) =>
        InSupportRange(dx, dy, dz, DiffusionRadius);

    /// <summary>接力选网：从主塔出发逐层外扩——先收与主塔直连的塔（每跳 ≤ hop 且同层，按离主塔由近到远），
    /// 不满 MaxSupport 再从已入选的塔往外找下一跳（每层同样按离主塔由近到远），满 8 座或连不出去即停。
    /// 候选位 rel(i) = (dx, dy, dz) 相对主塔；eligible(i) 为假的候选整轮不参与。</summary>
    internal static List<SupportLink> PickNetwork(
        int count, Func<int, bool> eligible, Func<int, (float dx, float dy, float dz)> rel, float hop = SupportHop)
    {
        var res = new List<SupportLink>();
        if (count <= 0) return res;
        var taken = new bool[count];
        var queue = new Queue<int>();                      // 待外扩的已入选塔（结果下标）：先进先出 = 逐层
        var layer = new List<int>();
        for (var i = 0; i < count; i++)                    // 第一层：与主塔直连
            if (eligible(i) && InSupportRange(rel(i), hop)) layer.Add(i);
        foreach (var i in NearestFirst(layer, rel)) Add(i, -1);
        while (res.Count < MaxSupport && queue.Count > 0)
        {
            var from = queue.Dequeue();
            var p = rel(res[from].Idx);
            layer.Clear();
            for (var j = 0; j < count; j++)
            {
                if (taken[j] || !eligible(j)) continue;
                var d = rel(j);
                if (InSupportRange(d.dx - p.dx, d.dy - p.dy, d.dz - p.dz, hop)) layer.Add(j);
            }
            foreach (var j in NearestFirst(layer, rel)) Add(j, from);
        }
        return res;

        void Add(int idx, int parent)
        {
            if (res.Count >= MaxSupport) return;
            taken[idx] = true;
            queue.Enqueue(res.Count);
            res.Add(new SupportLink(idx, parent));
        }
    }

    /// <summary>同层候选按离主塔由近到远（OrderBy 稳定排序：同距按下标先后）。</summary>
    private static IEnumerable<int> NearestFirst(List<int> ids, Func<int, (float dx, float dy, float dz)> rel) =>
        ids.OrderBy(i => { var d = rel(i); return d.dx * d.dx + d.dz * d.dz; });

    private static bool InSupportRange((float dx, float dy, float dz) d, float range) =>
        InSupportRange(d.dx, d.dy, d.dz, range);
}
