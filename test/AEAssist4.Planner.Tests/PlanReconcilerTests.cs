using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **多起点对账**：P3 "教师质量随预算的变化可测"这句话的执行体。
///
/// <para>
/// 单个 gap 回答不了那个问题——一个起点差 30%、另一个差 0%，平均之后是 15%，
/// 而"15%"既不告诉你有没有灾难性个案，也不告诉你两者差在哪。
/// 这一组钉的是**分布**与**什么时候不许下结论**。
/// </para>
/// </summary>
public sealed class PlanReconcilerTests
{
    /// <summary>
    /// **多起点跑出分布，且报告自洽。**
    ///
    /// <para>
    /// 判据：起点数对得上、可比数 ≤ 起点数、`MeanGap` 落在 `[MinGap, MaxGap]` 里、
    /// 且**没有任何起点上参照解超过 oracle**。最后一条是口径一致性的守门——
    /// 负 gap 只会出现在两侧用了不同奖励口径时，而那种 bug 在读数上看起来像
    /// "我们的搜索超越了理论最优"。
    /// </para>
    /// </summary>
    [Fact]
    public void ItAggregatesTheGapAcrossSeveralStarts()
    {
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 7_500);

        // 三个起点：默认起点 + 两个时间推进过的起点。
        var starts = new PlannerState[3];
        starts[0] = kernel.CreateStart();
        starts[1] = starts[0].Clone();
        starts[1].AdvanceTo(1_000);
        starts[2] = starts[0].Clone();
        starts[2].AdvanceTo(2_500);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var report = PlanReconciler.Run(
            kernel, starts, 7_500, PlanOracleLimits.Small, buffer, PlanGreedyReferenceSolver.Instance);

        Assert.Equal(3, report.StartCount);
        Assert.InRange(report.ComparableCount, 1, 3);
        Assert.Equal(0, report.ReferenceBeatsOracle);

        if (report.ComparableCount > 0)
        {
            Assert.False(float.IsNaN(report.MeanGap));
            Assert.InRange(report.MeanGap, report.MinGap, report.MaxGap);
        }
    }

    /// <summary>
    /// **空起点集 ⇒ `Empty`，且它不允许任何质量结论。**
    ///
    /// <para>
    /// 反例护栏：`Empty` 的 `MeanGap` 是 `NaN` 而不是 0——"没有数据"与
    /// "差距为零"是两件事，而后者会被当成好消息。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEmptyStartSetYieldsEmptyAndSupportsNoClaim()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var report = PlanReconciler.Run(
            kernel,
            ReadOnlySpan<PlannerState>.Empty,
            5_000,
            PlanOracleLimits.Small,
            buffer,
            PlanGreedyReferenceSolver.Instance);

        Assert.Equal(0, report.StartCount);
        Assert.Equal(0, report.ComparableCount);
        Assert.True(float.IsNaN(report.MeanGap));
        Assert.False(report.SupportsQualityClaim);
    }

    /// <summary>
    /// **大半起点不可比时不许下质量结论。**
    ///
    /// <para>
    /// 不可比意味着那一侧没自证（截断 / 不可行 / 没分数）。半数以上不可比时，
    /// "平均差距"只代表一小撮起点，把它当"教师质量"是过度解读——
    /// 而那正是这一整个类要防的事。
    /// </para>
    /// <para>
    /// 构造：把 oracle 的节点预算压到极小，让多数起点上它无法自证最优。
    /// </para>
    /// </summary>
    [Fact]
    public void ATinyBudgetMakesMostStartsIncomparableAndBlocksTheClaim()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 30_000);
        var baseState = kernel.CreateStart();
        var starts = new PlannerState[4];
        for (var index = 0; index < starts.Length; index++)
        {
            starts[index] = baseState.Clone();
            starts[index].AdvanceTo(index * 5_000L);
        }

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        // 预算 2 个节点：多动作问题上 oracle 无法自证。
        var tiny = PlanOracleLimits.Small with { NodeBudget = 2 };
        var report = PlanReconciler.Run(
            kernel, starts, 30_000, tiny, buffer, PlanGreedyReferenceSolver.Instance);

        Assert.Equal(4, report.StartCount);
        // 大多数起点不可比 ⇒ 结论不成立（这一句是这条测试的核心判据）。
        Assert.True(
            report.ComparableCount * 2 < report.StartCount || report.ComparableCount == 0,
            $"a 2-node budget must leave most starts incomparable, got {report.ComparableCount}/{report.StartCount}");
        Assert.False(report.SupportsQualityClaim);
    }

    /// <summary>
    /// **`SupportsQualityClaim` 的第三条判据单独成立**：可比过半数才够。
    ///
    /// <para>
    /// 直接用值构造，不去驱动搜索：这条钉的是算术，不是搜索行为。
    /// 三条判据各自独立可红——只测其中一条会让另两条变成注释。
    /// </para>
    /// </summary>
    [Fact]
    public void TheQualityClaimNeedsAComparableMajority()
    {
        // 多数可比 ⇒ 成立。
        Assert.True(new PlanReconcileReport(4, 3, 3, 3, 10f, 0f, 5f, 0).SupportsQualityClaim);

        // 恰好一半 ⇒ 成立（判据是 ">= 一半"，不是 "> 一半"）。
        Assert.True(new PlanReconcileReport(4, 2, 2, 2, 10f, 0f, 5f, 0).SupportsQualityClaim);

        // 少数可比 ⇒ 不成立。
        Assert.False(new PlanReconcileReport(4, 1, 1, 1, 10f, 0f, 5f, 0).SupportsQualityClaim);

        // 参照解超过 oracle ⇒ 一律不成立（口径一致性优先于样本量）。
        Assert.False(new PlanReconcileReport(4, 4, 4, 4, 10f, 0f, 5f, 1).SupportsQualityClaim);

        // 没有可比起点 ⇒ 不成立。
        Assert.False(new PlanReconcileReport(4, 0, 0, 0, float.NaN, float.NaN, float.NaN, 0).SupportsQualityClaim);
    }
}
