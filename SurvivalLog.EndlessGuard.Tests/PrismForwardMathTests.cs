using Xunit;

namespace SurvivalLog.EndlessGuard.Tests;

/// <summary>
/// PrismForwardMath 纯数值内核契约测试（Task 1）。
/// 断言值 = 设计 spec 定稿数值（docs/superpowers/specs/2026-12-01-prism-tower-design.md §3.3 / §3.4 / §5.2）。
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
    [InlineData(160, 2, 64)]
    [InlineData(220, 3, 88)]
    [InlineData(280, 4, 112)]
    [InlineData(520, 8, 208)]
    [InlineData(7, 2, 3)]         // 2.8 远离零
    [InlineData(5, 2, 2)]         // 2.0
    public void DiffusionDamage_OnlyWhenTwoOrMoreSupporters(int boosted, int supportCount, int expected)
    {
        Assert.Equal(expected, PrismForwardMath.DiffusionDamage(boosted, supportCount));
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
        // 恰 7.0 含、7.01 不含；dy 恰 1.5 含、−1.51 不含；3-4-5=5 含、5-5≈7.07 不含
        Assert.True(PrismForwardMath.InSupportRange(7f, 0f, 0f, 7f));
        Assert.False(PrismForwardMath.InSupportRange(7.01f, 0f, 0f, 7f));
        Assert.True(PrismForwardMath.InSupportRange(0f, 1.5f, 0f, 7f));
        Assert.False(PrismForwardMath.InSupportRange(0f, -1.51f, 0f, 7f));
        Assert.True(PrismForwardMath.InSupportRange(3f, 0f, 4f, 7f));
        Assert.False(PrismForwardMath.InSupportRange(5f, 0f, 5f, 7f));
    }

    [Fact]
    public void InDiffusionRange_InclusiveAtBoundary()
    {
        // 恰 2.0 含、2.01 不含；旧半径 1.5~2.0 之间现在也算（作者 2026-12-02 调大）；dy 边界仍按同层容差 1.5
        Assert.True(PrismForwardMath.InDiffusionRange(2f, 0f, 0f));
        Assert.False(PrismForwardMath.InDiffusionRange(2.01f, 0f, 0f));
        Assert.True(PrismForwardMath.InDiffusionRange(1.6f, 0f, 0f));
        Assert.True(PrismForwardMath.InDiffusionRange(0f, 1.5f, 0f));
        Assert.False(PrismForwardMath.InDiffusionRange(0f, 1.51f, 0f));
        Assert.True(PrismForwardMath.InDiffusionRange(0f, 0f, 0f));
    }

    [Fact]
    public void PickSupporters_SortsByDistance_ExcludesIneligible_CapsAtEight()
    {
        // 12 个候选，距离 = 12−i（i 越大越近）；i==3 锁定不可用；结果 = 最近 8 个且不含 3
        var r = PrismForwardMath.PickSupporters(12, i => i != 3, i => 12 - i);
        Assert.Equal(new[] { 11, 10, 9, 8, 7, 6, 5, 4 }, r);
    }

    [Fact]
    public void PickSupporters_TiesKeepLowerIndexFirst()
    {
        // 0 与 2 同距(0)，1 与 3 同距(1)
        var r = PrismForwardMath.PickSupporters(4, _ => true, i => i % 2);
        Assert.Equal(new[] { 0, 2, 1, 3 }, r);
    }
}
