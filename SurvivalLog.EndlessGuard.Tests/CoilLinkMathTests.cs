using Xunit;

namespace SurvivalLog.EndlessGuard.Tests;

/// <summary>
/// CoilLinkMath 纯数值内核契约测试（Task 1）。
/// 断言值 = 设计 spec 定稿数值（docs/superpowers/specs/2026-11-29-coil-link-damage-design.md §2.1/§2.2/§2.4/§5.3，task-1-brief Step 1）。
/// 测试工程按单文件链接 CoilLinkMath.cs（同程序集 internal 直读），不引用主工程。
/// </summary>
public class CoilLinkMathTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(5, 5)]
    [InlineData(6, 5)]
    [InlineData(7, 5)]
    [InlineData(int.MaxValue, 5)]
    public void TierOf_ClampsToOneToFive(int count, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.TierOf(count));
    }

    [Theory]
    [InlineData(0, 1.0f)]
    [InlineData(1, 1.0f)]
    [InlineData(2, 1.2f)]
    [InlineData(3, 1.5f)]
    [InlineData(4, 2.0f)]
    [InlineData(5, 3.0f)]
    [InlineData(9, 3.0f)]
    public void MultiplierFor_IsSpecTable(int count, float expected)
    {
        Assert.Equal(expected, CoilLinkMath.MultiplierFor(count));
    }

    // 钉死 MultiplierFor 的下标安全：倍率表长度必须等于档位上限（下标 = TierOf − 1，取值 0..MaxCount−1）
    [Fact]
    public void Multipliers_LengthEqualsMaxCount()
    {
        Assert.Equal(CoilLinkMath.MaxCount, CoilLinkMath.Multipliers.Length);
    }

    [Theory]
    [InlineData(1, 100)]
    [InlineData(2, 120)]
    [InlineData(3, 150)]
    [InlineData(4, 200)]
    [InlineData(5, 300)]      // 作者 2026-11-29 定：显示总量，5 台 = 300%
    [InlineData(12, 300)]
    public void DamagePercent_IsTotalPercent(int count, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.DamagePercent(count));
    }

    [Theory]
    [InlineData(24, 1, 24)]
    [InlineData(24, 2, 29)]      // 28.8 进位
    [InlineData(24, 3, 36)]
    [InlineData(24, 4, 48)]
    [InlineData(24, 5, 72)]
    [InlineData(24, 8, 72)]      // 超 5 台封顶
    [InlineData(7, 3, 11)]       // 10.5 远离零
    [InlineData(0, 5, 0)]        // 非正基础值不变
    [InlineData(-10, 5, -10)]
    public void BoostedAttack_RoundsAwayFromZero(int baseAttack, int count, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.BoostedAttack(baseAttack, count));
    }

    [Theory]
    [InlineData(3, true, 3)]
    [InlineData(0, true, 1)]
    [InlineData(9, true, 5)]
    [InlineData(3, false, 1)]    // 关开关=下一步按 1 档还原
    public void TargetTier_DisabledForcesOne(int count, bool enabled, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.TargetTier(count, enabled));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "")]
    [InlineData(2, "联动 2 台 · 伤害 120%")]
    [InlineData(3, "联动 3 台 · 伤害 150%")]
    [InlineData(5, "联动 5 台 · 伤害 300%")]
    [InlineData(7, "联动 5 台 · 伤害 300%")]
    public void BuffLine_IsSpecText(int count, string expected)
    {
        Assert.Equal(expected, CoilLinkMath.BuffLine(count));
    }
}
