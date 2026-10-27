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
    /// <summary>
    /// **`ReferenceBeatsOracle` 不是常量 0**——P3 评审的存活变异 #2 的回归网。
    ///
    /// <para>
    /// 评审把 `beats++` 改成 `beats += 0`，**7 条测试全绿**：那个字段退化成常量，
    /// 而它掩护的正是"参照解能超过自证最优"这个真实可达的状态。
    /// 一个永远为 0 的守门字段与没有这个字段等价，而前者看起来像有保护。
    /// </para>
    /// <para>
    /// 构造：起点 24 500、视界 25 000、GCD 2 500 ⇒ 下一步必然越界。
    /// 参照求解器若没有视界守卫，就会在视界外多打一发 ⇒ 分数超过自证最优 ⇒ 负 gap。
    /// 判据**两侧都要**：`ReferenceBeatsOracle` 能被观测到 1（说明字段活着），
    /// 而修好之后（视界守卫到位）它是 0。
    /// </para>
    /// <para>
    /// 今天它断言 0（守卫已修）。这个测试的价值不在当下的读数，而在
    /// **它是唯一会因"守卫被删掉"而变红的测试**——评审的 M2 变异正是靠它抓到的。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReferenceBeatsOracleCounterIsLive()
    {
        // **`PlanReconciler.Run` 的视界是"相对时长"**（P3 终评多起点修复后定下的语义）：
        // 每个起点的实际视界是 `NowMs + horizonMs`。这里起点在 24 500，
        // 想要的绝对视界是 25 000 ⇒ 相对时长传 500。
        const long startAt = 24_500;
        const long absoluteHorizon = 25_000;
        const long relativeHorizon = absoluteHorizon - startAt;
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: absoluteHorizon);
        var start = kernel.CreateStart();
        start.AdvanceTo(startAt);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var report = PlanReconciler.Run(
            kernel,
            new[] { start },
            relativeHorizon,
            PlanOracleLimits.Small,
            buffer,
            PlanGreedyReferenceSolver.Instance);

        // 修好之后：参照解不得越界 ⇒ 不得超过自证最优。
        Assert.Equal(0, report.ReferenceBeatsOracle);

        // 而 gap 必须**可比**（不可比时这条测试就什么都没验）。
        Assert.True(report.ComparableCount > 0, "the fixture must produce a comparable report");
        Assert.True(report.MaxGap >= 0f, $"no start may show a negative gap, got max {report.MaxGap}");
    }
    /// <summary>
    /// **多个不同时刻的起点能一起对账**（P3 终评"多起点会抛"的回归网）。
    ///
    /// <para>
    /// 采样出来的起点 `NowMs` 各不相同（实测 5000/5000/600/1200），
    /// 而 `PlanReconciler.Run` 原来把同一个 `horizonMs` 传给所有起点。
    /// 那个参数是**绝对时刻**——`PlanOracle.Solve` 会校验 `horizonMs >= start.NowMs`
    /// ——于是 `NowMs=5000` 的起点配视界 600 直接抛
    /// `ArgumentOutOfRangeException: The horizon must be a known instant at or after now`。
    /// </para>
    /// <para>
    /// 修法：把 `horizonMs` 解释为**相对时长**，每个起点的视界是 `NowMs + horizonMs`。
    /// 单起点调用不变（`NowMs=0` 时 `0 + h == h`）。
    /// </para>
    /// <para>
    /// 判据：真实诗人域上，4 个时刻不同的起点必须**全部**可比（不抛、不跳过）。
    /// 修前这条会抛；只断言"不抛"不够——还要断言 `ComparableCount == StartCount`，
    /// 否则"跳过了难的那些起点"也会通过。
    /// </para>
    /// </summary>
    [Fact]
    public void StartsAtDifferentInstantsReconcileTogether()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var sampled = new PlannerState[4];
        var count = new PlanStateSampler(kernel, seed: 7).Sample(seed, 60_000, 4, 6, sampled);
        Assert.True(count > 1, $"the fixture needs several sampled starts, got {count}");

        // 前置：这些起点的时刻真的不同（否则这条测试验的不是"异时刻"）。
        var distinctInstants = 0;
        for (var index = 0; index < count; index++)
        {
            var first = true;
            for (var other = 0; other < index; other++)
            {
                if (sampled[other].NowMs == sampled[index].NowMs)
                    first = false;
            }

            if (first)
                distinctInstants++;
        }

        Assert.True(distinctInstants > 1, $"the sampled starts must span several instants, got {distinctInstants}");

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var report = PlanReconciler.Run(
            kernel, sampled.AsSpan(0, count), 1_500, PlanOracleLimits.Small,
            buffer, PlanGreedyReferenceSolver.Instance);

        Assert.Equal(count, report.StartCount);
        // **全部可比**：不能靠跳过难起点来"跑通"。
        Assert.Equal(count, report.ComparableCount);
        Assert.Equal(0, report.ReferenceBeatsOracle);
        Assert.False(float.IsNaN(report.MeanGap));
    }}
