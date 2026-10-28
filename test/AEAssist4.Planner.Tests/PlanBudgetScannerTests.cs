using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **预算扫描**：P3 退出条件"教师质量随预算的变化可测"的执行体。
///
/// <para>
/// <see cref="PlanReconciler.Run"/> 对每个起点只用**一组**上限，于是它能回答
/// "这次对账差距多大"、**回答不了"加预算有没有让差距缩小"**。
/// 后者要的是同一批起点在**多组预算**下的读数，并允许比较它们。
/// </para>
/// <para>
/// 这一组钉三件事：① 扫描只改一个变量（预算必须严格递增）；
/// ② "从不可比到可比"算改善（那是最典型的"加预算有用"）；
/// ③ 变差必须被抓住（反例护栏）。
/// </para>
/// </summary>
public sealed class PlanBudgetScannerTests
{
    /// <summary>
    /// **扫描能跑出逐档读数，"从不可比到可比"判为改善。**
    ///
    /// <para>
    /// 夹具刻意让低预算**算不出结论**（`comparable = 0`）、高预算算得出。
    /// 那是最直接的"加预算有用"的证据——而我第一版判据把它当成"无结论"，
    /// 于是整个扫描在"预算从不够到够"的那一段失效。
    /// </para>
    /// </summary>
    [Fact]
    public void CrossingFromIncomparableToComparableCountsAsImprovement()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanBudgetPoint[6];

        var sweep = PlanBudgetScanner.Run(
            kernel,
            new[] { start },
            5_000,
            new[] { 1, 5, 20, 100, 1_000, 100_000 },
            6,
            buffer,
            PlanGreedyReferenceSolver.Instance,
            destination);

        Assert.Equal(6, sweep.Count);

        // 前置：最低那一档真的算不出结论（否则这条测试验的不是"跨越"）。
        Assert.Equal(0, sweep.Points[0].Report.ComparableCount);

        // 而至少有一档算得出。
        var anyComparable = false;
        for (var index = 0; index < sweep.Count; index++)
        {
            if (sweep.Points[index].Report.ComparableCount > 0)
                anyComparable = true;
        }

        Assert.True(anyComparable, "the sweep must produce at least one comparable point");
        Assert.True(sweep.ImprovesWithBudget, "crossing from incomparable to comparable is an improvement");
    }

    /// <summary>
    /// **预算不严格递增时拒绝扫描**。
    ///
    /// <para>
    /// 那不是一个扫描：如果两档预算相同，"这一档比上一档好"只能来自别的东西。
    /// 拒绝比静默接受好——静默接受会让一条错读数看起来像趋势。
    /// </para>
    /// </summary>
    [Fact]
    public void ANonIncreasingBudgetListIsRejected()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanBudgetPoint[3];

        Assert.Throws<ArgumentOutOfRangeException>(() => PlanBudgetScanner.Run(
            kernel,
            new[] { start },
            5_000,
            new[] { 100, 100, 200 },
            6,
            buffer,
            PlanGreedyReferenceSolver.Instance,
            destination));

        Assert.Throws<ArgumentOutOfRangeException>(() => PlanBudgetScanner.Run(
            kernel,
            new[] { start },
            5_000,
            new[] { 200, 100 },
            6,
            buffer,
            PlanGreedyReferenceSolver.Instance,
            destination));
    }

    /// <summary>
    /// **只有一档可比时不算"随预算改善"**——反例护栏。
    ///
    /// <para>
    /// "某档以后算得出来了"说明不了趋势。判据要求至少**两个**可比档位，
    /// 否则一个全程只有一档能算的扫描会自称"随预算改善"。
    /// </para>
    /// </summary>
    [Fact]
    public void ASingleComparablePointDoesNotClaimATrend()
    {
        // 所有档位都给同一个极小预算 ⇒ 全都不可比 ⇒ 不可能有趋势。
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanBudgetPoint[3];

        var sweep = PlanBudgetScanner.Run(
            kernel,
            new[] { start },
            5_000,
            new[] { 1, 2, 3 },
            6,
            buffer,
            PlanGreedyReferenceSolver.Instance,
            destination);

        Assert.Equal(3, sweep.Count);
        Assert.False(sweep.ImprovesWithBudget);

        // 空扫描同样不成立。
        Assert.False(PlanBudgetSweep.Empty.ImprovesWithBudget);
    }

    /// <summary>
    /// **档位数反映实际跑了几档**，且每档的预算值如实回填。
    ///
    /// <para>
    /// 一个"永远返回同一个点"的实现能让上面两条恒绿——这条钉住逐档的预算值。
    /// </para>
    /// </summary>
    [Fact]
    public void EachPointReportsItsOwnBudget()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 5_000);
        var start = kernel.CreateStart();
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanBudgetPoint[4];

        var sweep = PlanBudgetScanner.Run(
            kernel,
            new[] { start },
            5_000,
            new[] { 10, 200, 3_000, 40_000 },
            6,
            buffer,
            PlanGreedyReferenceSolver.Instance,
            destination);

        Assert.Equal(4, sweep.Count);
        Assert.Equal(10, sweep.Points[0].NodeBudget);
        Assert.Equal(200, sweep.Points[1].NodeBudget);
        Assert.Equal(3_000, sweep.Points[2].NodeBudget);
        Assert.Equal(40_000, sweep.Points[3].NodeBudget);
        // 动作数上限每档相同（只扫一个变量）。
        for (var index = 0; index < sweep.Count; index++)
            Assert.Equal(6, sweep.Points[index].MaxActions);
    }
    /// <summary>
    /// **真实诗人域上"教师质量随预算可测"有正读数**（P3 第三次评审 B3 的实质修复）。
    ///
    /// <para>
    /// 评审当时说"实质不成立"：`h=600` 四档预算 `meanGap` 全 0。那**不是判据错**——
    /// h=600 的问题只有 88 个节点，**任何**预算下 oracle 都立刻自证，所以 gap 恒 0 是**正确**的。
    /// 真正需要查的是"哪个视界区间上预算才有意义"。
    /// </para>
    /// <para>
    /// 实测（真实诗人域 + 一个可攻击敌人）：
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>h=600</c>：oracle 88 节点自证 ⇒ gap 恒 0（与预算无关，正常）；</description></item>
    /// <item><description><c>h=1800</c>：oracle 需 **182 099** 节点才自证 ⇒ 低预算档不可比、
    /// 20 万档起可比且 `meanGap=160`。</description></item>
    /// </list>
    /// <para>
    /// 所以正确的用法是**在 h=1800 这样的区间做扫描**，而不是在问题太小的 h=600。
    /// 判据：扫描必须在真实域上给出 `ImprovesWithBudget = True` **且至少一档有非零 gap**——
    /// 只断言 `True` 会被"全档不可比也返回 True"骗过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRealDomainBudgetSweepProducesAPositiveReading()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanBudgetPoint[5];

        var sweep = PlanBudgetScanner.Run(
            kernel,
            new[] { seed },
            horizonMs: 1_800,
            budgets: new[] { 100, 5_000, 50_000, 200_000, 500_000 },
            maxActions: 8,
            candidateBuffer: buffer,
            referenceSearch: PlanGreedyReferenceSolver.Instance,
            destination: destination);

        Assert.Equal(5, sweep.Count);

        // 前置：最低档必须不可比（否则这条测试验的不是"预算不够 → 够"）。
        Assert.Equal(0, sweep.Points[0].Report.ComparableCount);

        // 最高档必须可比。
        Assert.True(sweep.Points[^1].Report.ComparableCount > 0, "the largest budget must be reconcilable");

        // 而且那一档的 gap 必须**非零**——否则"随预算可测"没有内容可测。
        Assert.True(
            sweep.Points[^1].Report.MeanGap > 0f,
            $"the reconcilable budget must show a real gap, got {sweep.Points[^1].Report.MeanGap}");

        Assert.True(sweep.ImprovesWithBudget, "more budget must not make the reading worse");

        // **并且必须"确实有响应"。** 上面那条只保证"没变差"——
        // 一个把 `MeanGap` 恒定报成同一个数的实现同样不会变差。P3 退出条件要的是
        // "随预算的**变化**可测"，所以这里还要 `RespondsToBudget`。
        Assert.True(
            sweep.RespondsToBudget,
            "the sweep must show an actual change (coverage grew or gap shrank), not merely a flat curve");
    }

    /// <summary>
    /// **平坦曲线满足"没变差"，但不满足"有响应"。** 这两件事必须能分辨。
    ///
    /// <para>
    /// 第七次评审的 blocker：预算跨 16 倍时 `meanGap` 三次都是 20.00，
    /// 而 `ImprovesWithBudget` 仍返回 `true`（它只拒绝"变差"）。
    /// 于是一个**恒定** gap 的实现与一个**随预算改善**的实现打印完全相同，
    /// 而 P3 的退出条件"教师质量随预算的变化可测"由前者也能满足——那条条件等于没测。
    /// </para>
    /// <para>
    /// 这条直接构造三段**逐字节相同**的报告（同样的可比数、同样的 gap），断言：
    /// `ImprovesWithBudget == true`（确实没变差）而 `RespondsToBudget == false`（确实没响应）。
    /// 只有一个属性时，这两种情形无法区分。
    /// </para>
    /// </summary>
    [Fact]
    public void AFlatCurveIsMonotoneButDoesNotRespond()
    {
        // 同一条报告用三次：可比数与 gap 逐位相同，即"平坦曲线"。
        var flat = MakeReport(comparableCount: 2, meanGap: 20f);
        var sweep = new PlanBudgetSweep(
        [
            new PlanBudgetPoint(500_000, 6, flat),
            new PlanBudgetPoint(2_000_000, 6, flat),
            new PlanBudgetPoint(8_000_000, 6, flat)
        ]);

        Assert.True(sweep.ImprovesWithBudget, "a flat curve never gets worse, so it is monotone");
        Assert.False(sweep.RespondsToBudget, "a flat curve is exactly the case that must not count as a response");

        // 反向：覆盖率从 0 涨到 2 ⇒ 两个属性都为真（这才是"预算真的起作用"）。
        var rising = new PlanBudgetSweep(
        [
            new PlanBudgetPoint(100, 6, MakeReport(0, float.NaN)),
            new PlanBudgetPoint(50_000, 6, MakeReport(2, 20f))
        ]);

        Assert.True(rising.ImprovesWithBudget);
        Assert.True(rising.RespondsToBudget);
    }

    // 造一份对账报告：只填这两个属性需要的那几格，其余用空位。
    private static PlanReconcileReport MakeReport(int comparableCount, float meanGap) => new(
        StartCount: 2,
        ComparableCount: comparableCount,
        OptimalityProvenCount: comparableCount,
        ReferenceFeasibleCount: comparableCount,
        MaxGap: meanGap,
        MinGap: meanGap,
        MeanGap: meanGap,
        ReferenceBeatsOracle: 0);
    /// <summary>
    /// **多起点预算扫描不得把"可比集变大"读成"变差"**（P3 第四次评审 N2）。
    ///
    /// <para>
    /// 评审实测：多起点 `h=1800` 的读数是 `c=0/1/1/4/4`、`mean=NaN/0/0/150/150`，
    /// 而旧判据在此给 `ImprovesWithBudget = False`——因为它在**可比集不同**时也比均值，
    /// 把"覆盖率从 1 涨到 4"读成了"均值变差"。
    /// </para>
    /// <para>
    /// **多起点才是 CLI 的实际形状**（`teacher-labels` 用 4 个采样起点），
    /// 所以单起点测试通过还不够。
    /// </para>
    /// <para>
    /// 判据：真实域 + 4 个异时刻起点 + h=1800，必须 `improves=True`；
    /// 且至少有一档 `ComparableCount` **严格大于**前一档（否则"覆盖率变大"这个前提不成立，
    /// 测试会变成空转）。
    /// </para>
    /// </summary>
    [Fact]
    public void AMultiStartBudgetSweepDoesNotMistakeCoverageForRegression()
    {
        var kernel = new AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel(60_000);
        var seed = kernel.CreateStart();
        AEAssist.ACR.Shared.Planning.Jobs.Bard.BardPlanningKernel.AddTarget(
            ref seed, PlanTargetId.For(7UL, 1));

        var starts = new PlannerState[4];
        var count = new PlanStateSampler(kernel, seed: 11).Sample(seed, 60_000, 4, 6, starts);
        Assert.True(count > 1, $"the fixture needs several sampled starts, got {count}");

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var destination = new PlanBudgetPoint[5];

        var sweep = PlanBudgetScanner.Run(
            kernel,
            starts.AsSpan(0, count),
            horizonMs: 1_800,
            budgets: new[] { 100, 5_000, 50_000, 200_000, 500_000 },
            maxActions: 8,
            candidateBuffer: buffer,
            referenceSearch: PlanGreedyReferenceSolver.Instance,
            destination: destination);

        // 前置：可比集必须真的变大（否则这条测试验的不是那个形状）。
        var grew = false;
        for (var index = 1; index < sweep.Count; index++)
        {
            if (sweep.Points[index].Report.ComparableCount > sweep.Points[index - 1].Report.ComparableCount)
                grew = true;
        }

        Assert.True(grew, "the fixture must show the comparable set growing with budget");

        Assert.True(
            sweep.ImprovesWithBudget,
            "a growing comparable set must not be read as a regression");
    }}
