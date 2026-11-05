extern alias bardai;
using AEAssist4.BardAI.Trainer.Learned;
using Xunit;
using BardDotValuation = bardai::AEAssist.ACR.BardAI.Ai.BardDotValuation;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>
/// 学习策略 P0 ②：特征与掩码纯函数的闭式对账（计划 §2、§4 D1–D3）。
/// 钉三件事：有效跳数的 floor 与存活截断；M* 阈值与生产 <see cref="BardDotValuation"/> 的 1.216 同源；
/// 时间轴掩码的半开区间语义。
/// </summary>
public sealed class LearnedFeaturesTests
{
    // ── D3 有效跳数 ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(45_000, long.MaxValue, 15)]
    [InlineData(44_999, long.MaxValue, 14)]
    [InlineData(3_000, long.MaxValue, 1)]
    [InlineData(2_999, long.MaxValue, 0)]
    [InlineData(45_000, 10_000, 3)]   // 存活 10 s 截断：floor(10000/3000)=3
    [InlineData(45_000, 2_999, 0)]    // 存活不足一跳
    [InlineData(0, long.MaxValue, 0)] // 不在场
    [InlineData(-5, long.MaxValue, 0)]
    [InlineData(45_000, 0, 0)]        // 目标已不在
    public void EffectiveTicksIsFloorOfMinRemainingAndAlive(long remainingMs, long aliveMs, int expected)
    {
        Assert.Equal(expected, LearnedDotFeatures.EffectiveTicks(remainingMs, aliveMs));
    }

    // 与生产 `TicksLeftForDamage`（floor，世界口径）逐点一致：存活无限时有效跳数就是世界跳数。
    [Theory]
    [InlineData(0)]
    [InlineData(2_999)]
    [InlineData(3_000)]
    [InlineData(29_999)]
    [InlineData(45_000)]
    [InlineData(60_000)]
    public void UnboundedAliveMatchesWorldFloorTicks(long remainingMs)
    {
        Assert.Equal(
            BardDotValuation.TicksLeftForDamage(remainingMs),
            LearnedDotFeatures.EffectiveTicks(remainingMs, long.MaxValue));
    }

    // ── M* 阈值 ─────────────────────────────────────────────────────────────

    // M_old = 1 时 n 被约掉，阈值就是生产判据 1.216（675/555 = 45/37）。
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(15)]
    public void ThresholdAgainstFillerIsTheProductionRatioWhenSnapshotIsOne(int ticks)
    {
        Assert.Equal(45f / 37f, LearnedDotFeatures.RefreshThresholdAgainstFiller(ticks, 1f), 5);
        Assert.Equal(BardDotValuation.RefreshRatioThreshold,
            LearnedDotFeatures.RefreshThresholdAgainstFiller(ticks, 1f), 3);
    }

    // 闭式对账：在 M* 上刷新后的伶牙俐齿等价威力恰为 220（爆发射击），高于 M* 才超过。
    [Theory]
    [InlineData(11, 1.00f)]
    [InlineData(11, 1.32f)]
    [InlineData(15, 1.54f)]
    [InlineData(3, 1.10f)]
    public void ThresholdIsTheCrossingPointWithTheFillerBurst(int ticks, float mOld)
    {
        var mStar = LearnedDotFeatures.RefreshThresholdAgainstFiller(ticks, mOld);
        var atStar = BardDotValuation.RefreshEquivalentPotency(ticks, ticks, mStar, mOld, mOld);
        Assert.Equal(220f, atStar, 2);

        var above = BardDotValuation.RefreshEquivalentPotency(ticks, ticks, mStar * 1.01f, mOld, mOld);
        var below = BardDotValuation.RefreshEquivalentPotency(ticks, ticks, mStar * 0.99f, mOld, mOld);
        Assert.True(above > 220f);
        Assert.True(below < 220f);
    }

    [Fact]
    public void ThresholdFallsBackToOneForInvalidSnapshot()
    {
        Assert.Equal(
            LearnedDotFeatures.RefreshThresholdAgainstFiller(11, 1f),
            LearnedDotFeatures.RefreshThresholdAgainstFiller(11, float.NaN), 5);
        Assert.Equal(
            LearnedDotFeatures.RefreshThresholdAgainstFiller(11, 1f),
            LearnedDotFeatures.RefreshThresholdAgainstFiller(11, -1f), 5);
    }

    // ── 溢出比 ─────────────────────────────────────────────────────────────

    [Fact]
    public void OverflowRatioIsZeroWhenAlreadyOverflowing()
    {
        Assert.Equal(0d, LearnedOverflowFeature.OverflowToWindowRatio(0d, 5_000d));
        Assert.Equal(0d, LearnedOverflowFeature.OverflowToWindowRatio(-1d, 5_000d));
        Assert.Equal(0d, LearnedOverflowFeature.OverflowToWindowRatio(double.NaN, 5_000d));
    }

    [Fact]
    public void OverflowRatioCapsUnboundedOverflowAndFloorsWindowAtOneMs()
    {
        Assert.Equal(LearnedOverflowFeature.OverflowCapMs / 1_000d,
            LearnedOverflowFeature.OverflowToWindowRatio(double.PositiveInfinity, 1_000d), 9);
        // 距窗口 0 或负：按 1 ms 计，结果仍有限。
        Assert.Equal(6_000d, LearnedOverflowFeature.OverflowToWindowRatio(6_000d, 0d), 9);
        Assert.Equal(6_000d, LearnedOverflowFeature.OverflowToWindowRatio(6_000d, -50d), 9);
    }

    [Fact]
    public void OverflowRatioIsDistanceQuotient()
    {
        Assert.Equal(2d, LearnedOverflowFeature.OverflowToWindowRatio(10_000d, 5_000d), 9);
        Assert.True(LearnedOverflowFeature.OverflowToWindowRatio(3_000d, 6_000d) < 1d);
    }

    // ── 时间轴掩码 ─────────────────────────────────────────────────────────

    private static readonly (long StartMs, long EndMs)[] Forbidden = [(10_000, 20_000), (30_000, 31_000)];

    [Theory]
    [InlineData(9_999, false)]
    [InlineData(10_000, true)]   // 起点含
    [InlineData(19_999, true)]
    [InlineData(20_000, false)]  // 终点不含（半开）
    [InlineData(30_500, true)]
    public void ForbiddenIsHalfOpen(long tMs, bool expected)
    {
        Assert.Equal(expected, LearnedTimelineMask.IsForbidden(tMs, Forbidden));
    }

    [Theory]
    [InlineData(5_000L, 10_000L)]       // 下一个 Forbidden 起点
    [InlineData(12_000L, 12_000L)]      // 已在 Forbidden 内：立即不可行动
    [InlineData(20_000L, 30_000L)]
    [InlineData(31_000L, long.MaxValue)] // 之后再无 Forbidden
    public void PermitUntilIsNextForbiddenStart(long tMs, long expected)
    {
        Assert.Equal(expected, LearnedTimelineMask.PermitUntil(tMs, Forbidden));
    }

    [Fact]
    public void PermitUntilWithoutForbiddenIsUnbounded()
    {
        Assert.Equal(long.MaxValue, LearnedTimelineMask.PermitUntil(0, []));
    }
}
