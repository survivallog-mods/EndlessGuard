using System;
using System.Linq;
using Xunit;

namespace SurvivalLog.EndlessGuard.Tests;

/// <summary>
/// PrismForwardMath 纯数值内核契约测试。
/// 断言值 = 作者 2026-12-03 定稿数值（docs/superpowers/specs/2026-12-01-prism-tower-design.md §0 修订）。
/// 测试工程按单文件链接 PrismForwardMath.cs（同程序集 internal 直读），不引用主工程。
/// </summary>
public class PrismForwardMathTests
{
    [Theory]
    [InlineData(40, 0, 40)]
    [InlineData(40, 1, 100)]
    [InlineData(40, 2, 160)]
    [InlineData(40, 3, 220)]
    [InlineData(40, 4, 280)]
    [InlineData(40, 5, 340)]
    [InlineData(40, 6, 400)]
    [InlineData(40, 7, 460)]
    [InlineData(40, 8, 520)]
    [InlineData(40, 9, 520)]      // 超 8 座封顶
    [InlineData(0, 5, 0)]         // 非正基础值不变
    [InlineData(-10, 5, -10)]
    [InlineData(7, 1, 18)]        // 17.5 远离零
    public void BoostedAttack_IsSpecTable(int baseAttack, int supportCount, int expected)
    {
        Assert.Equal(expected, PrismForwardMath.BoostedAttack(baseAttack, supportCount));
    }

    [Theory]
    [InlineData(40, 0, 0)]
    [InlineData(100, 1, 0)]
    [InlineData(160, 2, 64)]      // 40%
    [InlineData(220, 3, 99)]      // 45%
    [InlineData(280, 4, 140)]     // 50%
    [InlineData(340, 5, 187)]     // 55%
    [InlineData(400, 6, 240)]     // 60%
    [InlineData(460, 7, 299)]     // 65%
    [InlineData(520, 8, 364)]     // 70%
    [InlineData(520, 12, 364)]    // 超 8 座封顶
    [InlineData(7, 2, 3)]         // 2.8 远离零
    [InlineData(5, 2, 2)]         // 2.0
    public void DiffusionDamage_OnlyWhenTwoOrMoreSupporters(int boosted, int supportCount, int expected)
    {
        Assert.Equal(expected, PrismForwardMath.DiffusionDamage(boosted, supportCount));
    }

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 0f)]
    [InlineData(2, 0.4f)]
    [InlineData(8, 0.7f)]
    [InlineData(9, 0.7f)]
    public void DiffusionRatio_ThirtyPlusFivePerSupporter(int supportCount, float expected)
    {
        Assert.Equal((double)expected, (double)PrismForwardMath.DiffusionRatio(supportCount), 5);
    }

    [Theory]
    [InlineData(0, 6f)]
    [InlineData(1, 6.75f)]
    [InlineData(4, 9f)]
    [InlineData(8, 12f)]
    [InlineData(9, 12f)]
    public void Range_SixPlusQuarterPerSupporter(int supportCount, float expected)
    {
        Assert.Equal((double)expected, (double)PrismForwardMath.Range(supportCount), 5);
    }

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 0.05f)]
    [InlineData(4, 0.2f)]
    [InlineData(8, 0.4f)]
    [InlineData(9, 0.4f)]
    public void IntervalCut_FivePercentPerSupporter(int supportCount, float expected)
    {
        Assert.Equal((double)expected, (double)PrismForwardMath.IntervalCut(supportCount), 5);
    }

    [Theory]
    [InlineData(0, 1.0f)]
    [InlineData(1, 1.15f)]
    [InlineData(2, 1.30f)]
    [InlineData(3, 1.45f)]
    [InlineData(4, 1.60f)]
    [InlineData(8, 2.2f)]
    [InlineData(9, 2.2f)]
    public void BeamScale_IsLinearCapped(int supportCount, float expected)
    {
        Assert.Equal((double)expected, (double)PrismForwardMath.BeamScale(supportCount), 3);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(8, 8)]
    [InlineData(9, 8)]
    public void ClampSupport_ZeroToEight(int n, int expected)
    {
        Assert.Equal(expected, PrismForwardMath.ClampSupport(n));
    }

    [Fact]
    public void InSupportRange_InclusiveAtBoundary()
    {
        // 恰 5.0 含、5.01 不含；dy 恰 1.5 含、−1.51 不含；3-4-5=5 含、5-5≈7.07 不含
        Assert.True(PrismForwardMath.InSupportRange(5f, 0f, 0f, PrismForwardMath.SupportHop));
        Assert.False(PrismForwardMath.InSupportRange(5.01f, 0f, 0f, PrismForwardMath.SupportHop));
        Assert.True(PrismForwardMath.InSupportRange(0f, 1.5f, 0f, PrismForwardMath.SupportHop));
        Assert.False(PrismForwardMath.InSupportRange(0f, -1.51f, 0f, PrismForwardMath.SupportHop));
        Assert.True(PrismForwardMath.InSupportRange(3f, 0f, 4f, PrismForwardMath.SupportHop));
        Assert.False(PrismForwardMath.InSupportRange(5f, 0f, 5f, PrismForwardMath.SupportHop));
    }

    [Fact]
    public void InDiffusionRange_InclusiveAtBoundary()
    {
        // 恰 2.0 含、2.01 不含；dy 边界按同层容差 1.5
        Assert.True(PrismForwardMath.InDiffusionRange(2f, 0f, 0f));
        Assert.False(PrismForwardMath.InDiffusionRange(2.01f, 0f, 0f));
        Assert.True(PrismForwardMath.InDiffusionRange(1.6f, 0f, 0f));
        Assert.True(PrismForwardMath.InDiffusionRange(0f, 1.5f, 0f));
        Assert.False(PrismForwardMath.InDiffusionRange(0f, 1.51f, 0f));
        Assert.True(PrismForwardMath.InDiffusionRange(0f, 0f, 0f));
    }

    [Fact]
    public void PickNetwork_DirectOnly_SortsByDistance_CapsAtEight()
    {
        // 12 个候选都直连主塔，距离 = 0.1×(12−i)（i 越大越近）；结果 = 最近 8 个，上家都是主塔
        var xs = new float[12];
        for (var i = 0; i < 12; i++) xs[i] = 0.1f * (12 - i);
        var r = PrismForwardMath.PickNetwork(12, _ => true, Line(xs));
        Assert.Equal(new[] { 11, 10, 9, 8, 7, 6, 5, 4 }, r.Select(l => l.Idx));
        Assert.All(r, l => Assert.Equal(-1, l.Parent));
    }

    [Fact]
    public void PickNetwork_LongLine_RelayFillsUpToEight()
    {
        // 12 座排成一条线，距离 = 12−i：直连只有 5 座（≤ 5 格），其余经邻座接力补满 8 座；上家依次是主塔 ×5、11 号、10 号、9 号
        var r = PrismForwardMath.PickNetwork(12, _ => true, Line(12));
        Assert.Equal(new[] { 11, 10, 9, 8, 7, 6, 5, 4 }, r.Select(l => l.Idx));
        Assert.Equal(new[] { -1, -1, -1, -1, -1, 0, 1, 2 }, r.Select(l => l.Parent));
    }

    [Fact]
    public void PickNetwork_RelayReachesBeyondHop()
    {
        // 主塔在原点；0 号在 5 格（直连），1 号在 10 格（离主塔超 5 格，但离 0 号 5 格 → 经 0 号接力），2 号在 30 格（连不上）
        var r = PrismForwardMath.PickNetwork(3, _ => true, Line(new[] { 5f, 10f, 30f }));
        Assert.Equal(2, r.Count);
        Assert.Equal((0, -1), (r[0].Idx, r[0].Parent));
        Assert.Equal((1, 0), (r[1].Idx, r[1].Parent));
    }

    [Fact]
    public void PickNetwork_ChainsHopByHop()
    {
        // 5 / 9 / 13 格：每座只连得上前一座（相距 4 格）→ 三跳链，上家依次是主塔 / 0 号 / 1 号
        var r = PrismForwardMath.PickNetwork(3, _ => true, Line(new[] { 5f, 9f, 13f }));
        Assert.Equal(new[] { (0, -1), (1, 0), (2, 1) }, r.Select(l => (l.Idx, l.Parent)));
    }

    [Fact]
    public void PickNetwork_DirectFirst_RelayOnlyWhenRoom()
    {
        // 8 座直连 + 1 座只能接力：满 8 座后不再往外接
        var xs = new float[9];
        for (var i = 0; i < 8; i++) xs[i] = 1f + i * 0.5f;
        xs[8] = 9f;
        var r = PrismForwardMath.PickNetwork(9, _ => true, Line(xs));
        Assert.Equal(8, r.Count);
        Assert.All(r, l => Assert.True(l.Idx != 8));
        // 直连减到 1 座（在 1 格）时，6 格那座离主塔超 5 格，经它接力进来
        xs[1] = 40f; xs[2] = 41f; xs[3] = 42f; xs[4] = 43f; xs[5] = 44f; xs[6] = 45f; xs[7] = 46f;
        xs[8] = 6f;
        r = PrismForwardMath.PickNetwork(9, _ => true, Line(xs));
        Assert.Equal(new[] { (0, -1), (8, 0) }, r.Select(l => (l.Idx, l.Parent)));
    }

    [Fact]
    public void PickNetwork_ExcludesIneligibleAndOtherFloor()
    {
        // 0 号在 5 格但隔层（dy=2）；1 号不可选（ineligible）；2 号离主塔 9 格、离 1 号 4 格 → 没有 1 号就连不上
        (float, float, float)[] pos = { (5f, 2f, 0f), (5f, 0f, 0f), (9f, 0f, 0f) };
        Assert.Empty(PrismForwardMath.PickNetwork(3, i => i != 1, i => pos[i]));
        // 1 号可选后：1 号直连主塔，2 号经 1 号接力；隔层的 0 号始终不参与
        var r = PrismForwardMath.PickNetwork(3, _ => true, i => pos[i]);
        Assert.Equal(new[] { (1, -1), (2, 0) }, r.Select(l => (l.Idx, l.Parent)));
    }

    [Fact]
    public void PickNetwork_TiesKeepLowerIndexFirst()
    {
        // 0 与 2 同距(0)、1 与 3 同距(1)：结果 0, 2, 1, 3
        var r = PrismForwardMath.PickNetwork(4, _ => true, Line(new[] { 0f, 1f, 0f, 1f }));
        Assert.Equal(new[] { 0, 2, 1, 3 }, r.Select(l => l.Idx));
    }

    /// <summary>候选 i 在 x 轴正方向 dists[i] 格（同层）。</summary>
    private static Func<int, (float dx, float dy, float dz)> Line(float[] dists) =>
        i => (dists[i], 0f, 0f);

    /// <summary>n 个候选在 x 轴上，距离 = n − i。</summary>
    private static Func<int, (float dx, float dy, float dz)> Line(int n) =>
        i => (n - i, 0f, 0f);
}
