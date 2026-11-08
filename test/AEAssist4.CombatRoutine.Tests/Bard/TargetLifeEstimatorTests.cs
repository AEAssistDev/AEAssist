using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// P2：目标预计寿命是纯函数，证据不足必须返回 null，不能猜成 0 或满血。
public sealed class TargetLifeEstimatorTests
{
    [Fact]
    public void NoEvidenceReturnsUnknown()
    {
        var estimate = TargetLifeEstimator.Estimate(10_000, null, null, null, null, 0);

        Assert.False(estimate.IsKnown);
        Assert.Null(estimate.RemainingMs);
        Assert.Equal(TargetLifeSource.None, estimate.Source);
        Assert.Equal(0f, estimate.Confidence);
    }

    [Fact]
    public void DespawnIsAnUpperBoundWhenThereIsNoHealthEvidence()
    {
        var estimate = TargetLifeEstimator.Estimate(
            5_000, despawnMs: 20_000, currentHp: null, maxHp: null, earlierHp: null, observedWindowMs: 0);

        Assert.True(estimate.IsKnown);
        Assert.Equal(15_000L, estimate.RemainingMs);
        Assert.Equal(TargetLifeSource.Despawn, estimate.Source);
        Assert.Equal(TargetLifeEstimator.DespawnConfidence, estimate.Confidence);
    }

    [Fact]
    public void HealthRateWinsWhenItSaysTheTargetDiesBeforeDespawn()
    {
        // 5 秒里从 10 000 掉到 5 000：每秒 1 000，当前 5 000 → 还剩 5 秒；
        // 时间轴说到 50 000 才消失（还剩 40 秒），取更早的 5 秒。
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000,
            despawnMs: 50_000,
            currentHp: 5_000,
            maxHp: 10_000,
            earlierHp: 10_000,
            observedWindowMs: 5_000);

        Assert.Equal(5_000L, estimate.RemainingMs);
        Assert.Equal(TargetLifeSource.EarlierOfBoth, estimate.Source);
        Assert.True(estimate.Confidence > TargetLifeEstimator.DespawnConfidence);
    }

    [Fact]
    public void HealthRateAloneIsUsedWhenThereIsNoDespawn()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000,
            despawnMs: null,
            currentHp: 6_000,
            maxHp: 10_000,
            earlierHp: 8_000,
            observedWindowMs: 4_000);

        // 4 秒掉 2 000 = 500/秒，当前 6 000 → 12 秒。
        Assert.Equal(12_000L, estimate.RemainingMs);
        Assert.Equal(TargetLifeSource.HealthRate, estimate.Source);
    }

    [Fact]
    public void TooShortObservationWindowFallsBackToDespawnInsteadOfGuessing()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000,
            despawnMs: 50_000,
            currentHp: 9_000,
            maxHp: 10_000,
            earlierHp: 10_000,
            observedWindowMs: TargetLifeEstimator.MinimumHealthWindowMs - 1);

        Assert.Equal(40_000L, estimate.RemainingMs);
        Assert.Equal(TargetLifeSource.Despawn, estimate.Source);
    }

    [Fact]
    public void ZeroHpIsAnImmediateDeathEstimate()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000, despawnMs: 50_000, currentHp: 0, maxHp: 10_000, earlierHp: 10_000, observedWindowMs: 0);

        Assert.Equal(0L, estimate.RemainingMs);
        Assert.Equal(1f, estimate.Confidence);
        Assert.Equal(TargetLifeSource.EarlierOfBoth, estimate.Source);

        var noDespawn = TargetLifeEstimator.Estimate(
            nowMs: 10_000, despawnMs: null, currentHp: 0, maxHp: 10_000, earlierHp: 10_000, observedWindowMs: 0);
        Assert.Equal(0L, noDespawn.RemainingMs);
        Assert.Equal(1f, noDespawn.Confidence);
        Assert.Equal(TargetLifeSource.HealthRate, noDespawn.Source);
    }

    [Fact]
    public void HealingDoesNotProduceANegativeOrInfiniteLifeEstimate()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000,
            despawnMs: 20_000,
            currentHp: 10_000,
            maxHp: 10_000,
            earlierHp: 8_000,
            observedWindowMs: 4_000);

        Assert.Equal(10_000L, estimate.RemainingMs);
        Assert.Equal(TargetLifeSource.Despawn, estimate.Source);
    }

    [Fact]
    public void DespawnInThePastIsZeroNotNegative()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000, despawnMs: 9_000, currentHp: null, maxHp: null, earlierHp: null, observedWindowMs: 0);

        Assert.Equal(0L, estimate.RemainingMs);
    }

    /// <summary>
    /// 用户 2026-11-08：爆发期掉血比平稳期快得多，只看 10 秒平均会把"还有 40 秒"算得过于乐观。
    /// 10 秒窗口说 40 秒、最近 4 秒说 5 秒时，必须取更早的 5 秒——预测只许更保守。
    /// </summary>
    [Fact]
    public void TheRecentWindowShortensAnOptimisticLongWindow()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000,
            despawnMs: null,
            currentHp: 4_000,
            maxHp: 10_000,
            earlierHp: 6_000,
            observedWindowMs: 10_000,
            recentHp: 5_000,
            recentWindowMs: 4_000);

        // 10 秒：2 000 损失 / 10 秒 = 200/秒 → 20 秒；4 秒：1 000 / 4 秒 = 250/秒 → 16 秒。
        Assert.Equal(16_000L, estimate.RemainingMs);
    }

    /// <summary>近期窗口比长期窗口更乐观时不采用它（不许把将死的目标算得更晚）。</summary>
    [Fact]
    public void TheRecentWindowNeverLengthensTheEstimate()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000,
            despawnMs: null,
            currentHp: 4_000,
            maxHp: 10_000,
            earlierHp: 8_000,
            observedWindowMs: 10_000,
            recentHp: 3_000,
            recentWindowMs: 4_000);

        // 10 秒：4 000 / 10 秒 = 400/秒 → 10 秒；4 秒：1 000 / 4 秒 = 250/秒 → 16 秒 → 取 10 秒。
        Assert.Equal(10_000L, estimate.RemainingMs);
    }

    /// <summary>近期窗口不足最小窗口时退回长期窗口，不能拿两帧的抖动外推。</summary>
    [Fact]
    public void ATooShortRecentWindowIsIgnored()
    {
        var estimate = TargetLifeEstimator.Estimate(
            nowMs: 10_000,
            despawnMs: null,
            currentHp: 4_000,
            maxHp: 10_000,
            earlierHp: 6_000,
            observedWindowMs: 10_000,
            recentHp: 3_999,
            recentWindowMs: TargetLifeEstimator.MinimumHealthWindowMs - 1);

        Assert.Equal(20_000L, estimate.RemainingMs);
    }
}

