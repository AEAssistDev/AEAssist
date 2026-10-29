using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **学习模型只许辅助排序/估值**（计划 §9.1 / P5 第 2 项）。
///
/// <para>
/// 计划原话要求三件具体的事：保留**非 proposal 候选配额**、**统计剪枝导致的 gap**、
/// **不能因模型低分永久删除某动作**。这组测试把"当前实现有没有越线"变成可断言的事实。
/// </para>
/// <para>
/// 结论先说：**当前唯一的模型用法是给状态排序**——`valueOf` 进 `f`，
/// 估值算不出来时 `f = NaN` 排到队尾但**节点仍然入队**。
/// 也就是说这条约束现在是成立的，但没有任何检查在守护它；
/// 一旦有人加剪枝，它会静默失效。所以先把判据写下来。
/// </para>
/// </summary>
public sealed class PlanModelInfluenceGateTests
{
    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **一个候选都没被模型删掉 ⇒ 分类是"只影响顺序"。**
    /// </summary>
    [Fact]
    public void DroppingNothingMeansOrderingOnly()
    {
        var report = new PlanModelInfluenceReport(
            CandidatesOffered: 33, CandidatesEnqueued: 33,
            DroppedByModel: 0, DroppedButObligationCritical: 0,
            UsedForVerification: false);

        Assert.True(report.IsOrderingOnly);
        Assert.Equal(PlanModelInfluence.OrderingOnly, PlanModelInfluenceGate.Classify(report));
        Assert.Null(PlanModelInfluenceGate.DescribeViolation(report));
    }

    /// <summary>
    /// **删了候选就是更强的那个事实**，不能被"我做过验证"盖住。
    ///
    /// <para>
    /// 这条钉住分类的优先级：删过候选 ⇒ `PrunesCandidates`，哪怕同时做了 V 验证。
    /// 若顺序反了，一个"验证过所以合规"的说辞就能掩护真正的删除。
    /// </para>
    /// </summary>
    [Fact]
    public void DroppingWinsOverVerification()
    {
        var report = new PlanModelInfluenceReport(
            CandidatesOffered: 33, CandidatesEnqueued: 20,
            DroppedByModel: 13, DroppedButObligationCritical: 0,
            UsedForVerification: true);

        Assert.Equal(PlanModelInfluence.PrunesCandidates, PlanModelInfluenceGate.Classify(report));
        Assert.NotNull(PlanModelInfluenceGate.DescribeViolation(report));
    }

    /// <summary>
    /// **删掉"关键义务候选"必然违规**，且理由必须点名那一类。
    ///
    /// <para>
    /// 计划要求保留关键义务候选。这一条独立于配额：即使有配额，
    /// 删掉义务候选也越线——因为那可能让一个必须完成的义务变成无解。
    /// </para>
    /// </summary>
    [Fact]
    public void DroppingObligationCriticalCandidatesIsAlwaysAViolation()
    {
        var report = new PlanModelInfluenceReport(
            CandidatesOffered: 40, CandidatesEnqueued: 39,
            DroppedByModel: 1, DroppedButObligationCritical: 1,
            UsedForVerification: false);

        var reason = PlanModelInfluenceGate.DescribeViolation(report);
        Assert.NotNull(reason);
        Assert.Contains("obligation-critical", reason!, StringComparison.Ordinal);

        // 与"只是掉了普通候选"的理由必须不同，否则读数分不出严重程度。
        var ordinary = report with { DroppedButObligationCritical = 0 };
        var ordinaryReason = PlanModelInfluenceGate.DescribeViolation(ordinary);
        Assert.NotNull(ordinaryReason);
        Assert.NotEqual(reason, ordinaryReason);
    }

    /// <summary>
    /// **没做验证但也没删 ⇒ 仍是"只影响顺序"**，不是 `ValueWithVerification`。
    ///
    /// <para>
    /// 三档必须真的分得开：若"不删"总被归到 `ValueWithVerification`，
    /// 那"模型有没有参与验收"这个读数就没有意义。
    /// </para>
    /// </summary>
    [Fact]
    public void VerificationIsItsOwnTier()
    {
        var ordering = new PlanModelInfluenceReport(33, 33, 0, 0, UsedForVerification: false);
        var verified = new PlanModelInfluenceReport(33, 33, 0, 0, UsedForVerification: true);

        Assert.Equal(PlanModelInfluence.OrderingOnly, PlanModelInfluenceGate.Classify(ordering));
        Assert.Equal(PlanModelInfluence.ValueWithVerification, PlanModelInfluenceGate.Classify(verified));
        Assert.NotEqual(PlanModelInfluenceGate.Classify(ordering), PlanModelInfluenceGate.Classify(verified));
    }

    /// <summary>**没有候选时删除占比是 0**，不是除零。</summary>
    [Fact]
    public void NoCandidatesMeansZeroFraction()
    {
        var report = new PlanModelInfluenceReport(0, 0, 0, 0, UsedForVerification: false);
        Assert.Equal(0f, report.DroppedFraction);
        Assert.True(report.IsOrderingOnly);
    }

    /// <summary>
    /// **真实搜索只动顺序，不动候选集合。**
    ///
    /// <para>
    /// 这是本文件最重要的一条：它对**真实内核**跑一次搜索，然后逐步核对
    /// 「每个被展开的节点的候选，是否都被入队」。当前实现的答案是"是"——
    /// `valueOf` 只影响 `f`，估不出来就 `NaN` 排后面，**不剪**。
    /// </para>
    /// <para>
    /// 判据用"展开节点数 × 候选数"与"结果报告"对不上时的具体数字，
    /// 而不是笼统的"没崩溃"。若将来有人加入剪枝，这条会红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRealSearchChangesOrderButNeverTheCandidateSet()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        // 一个**恒为 NaN** 的估值器：最极端的"模型什么也没说"。
        // 若实现有"估不出来就剪掉"的逻辑，这条会立刻暴露。
        static float NoValue(PlannerState _, long __) => float.NaN;

        var withNoValue = PlanValueInducedSearch.Run(
            kernel, start, start.NowMs + 1_800, nodeBudget: 60, maxDepth: 12, NoValue, buffer);

        // 恒零估值器：模型"说了话"但内容无用。
        static float ZeroValue(PlannerState _, long __) => 0f;
        var withZeroValue = PlanValueInducedSearch.Run(
            kernel, start, start.NowMs + 1_800, nodeBudget: 60, maxDepth: 12, ZeroValue, buffer);

        // 两者都必须产出方案：**"估不出来"不等于"没有可行路线"**。
        Assert.True(withNoValue.StepCount > 0, "an unestimable model must not eliminate the plan");
        Assert.True(withZeroValue.StepCount > 0, "a useless model must not eliminate the plan");

        // 展开数应当相同——排序键不影响"展开多少个"，只影响"先展开哪个"。
        Assert.Equal(withZeroValue.ExpandedNodes, withNoValue.ExpandedNodes);
    }

    /// <summary>
    /// **线性拟合模型的价值只体现在顺序上**：与恒零估值相比，
    /// 它应当产出**不更差**的方案，而展开数不该因此改变。
    ///
    /// <para>
    /// 这条把"仅辅助排序"的效果量化：允许分数更好（排序有用），
    /// 不允许展开数变化（那不是排序而是剪枝）。
    /// </para>
    /// </summary>
    [Fact]
    public void AFittedModelOnlyReordersWithinTheSameNodeBudget()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        // 在可达状态上拟合一个线性 V。
        var reachable = new PlannerState[512];
        var count = PlanCoverage.EnumerateReachable(
            kernel, [start], depth: 3, reachable, default, buffer, out _);
        var features = new List<float[]>();
        var targets = new List<float>();
        for (var index = 0; index < count; index++)
        {
            var sample = reachable[index];
            var sampleHorizon = sample.NowMs + 1_800;
            var target = BardExactValue.ReturnToGo(
                kernel, sample, sampleHorizon, PlanOracleLimits.Small, buffer);
            if (float.IsNaN(target))
                continue;
            features.Add(PlanLinearValue.FeaturesOf(sample, sampleHorizon));
            targets.Add(target);
        }

        Assert.True(targets.Count >= PlanLinearValue.FeatureCount);
        var value = PlanLinearValue.Fit(features.ToArray(), targets.ToArray());

        var guided = PlanValueInducedSearch.Run(
            kernel, start, horizon, nodeBudget: 60, maxDepth: 12,
            (state, h) => value.ValueOf(state, h), buffer);
        var blind = PlanValueInducedSearch.Run(
            kernel, start, horizon, nodeBudget: 60, maxDepth: 12, static (_, _) => 0f, buffer);

        // **展开数相同 ⇒ 模型只改了顺序。** 若它剪枝，这里会不等。
        Assert.Equal(blind.ExpandedNodes, guided.ExpandedNodes);

        // 而排序确实有价值：不劣于盲搜。
        Assert.True(
            guided.Score >= blind.Score - 0.01f,
            $"the fitted model must not make ordering worse; guided={guided.Score} blind={blind.Score}");
    }

    /// <summary>
    /// **候选必须守恒**：`offered == enqueued + rejectedByKernel + droppedByModel`。
    ///
    /// <para>
    /// 这条把"模型只排序、不剪枝"从**同义反复**变成**可失败的不变量**。
    /// 上一版只报 `dropped == 0`，而那个字段**从未自增**——断言它等于 0 什么也证明不了。
    /// </para>
    /// <para>
    /// 现在任何在候选循环里新加的、不计数的 `continue` 都会让等式失衡。
    /// 这是唯一能抓住"剪枝写在别的行上"的判据——它不依赖我把每个出口都手工数对。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryOfferedCandidateIsAccountedFor()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        foreach (var budget in new[] { 10, 60, 200 })
        {
            var result = PlanValueInducedSearch.Run(
                kernel, start, start.NowMs + 1_800, budget, maxDepth: 12,
                static (_, _) => 0f, buffer);

            Assert.True(result.CandidatesOffered > 0, $"budget={budget}: the fixture must offer candidates");
            Assert.True(
                result.CandidatesAreAccountedFor,
                $"budget={budget}: offered={result.CandidatesOffered} but "
                + $"enqueued={result.CandidatesEnqueued} + rejected={result.CandidatesRejectedByKernel} "
                + "-- a candidate went somewhere uncounted");
        }
    }

    /// <summary>
    /// **守恒式必须真的会失衡**——否则它又是一个结构性恒真。
    /// </summary>
    [Fact]
    public void TheConservationCheckCanActuallyFail()
    {
        var leaked = new PlanValueInducedSearch.Result(
            Score: 0f, ExpandedNodes: 1, BudgetReached: false, StepCount: 0, Steps: [],
            CandidatesOffered: 34, CandidatesEnqueued: 33,
            CandidatesRejectedByKernel: 0);

        Assert.False(leaked.CandidatesAreAccountedFor);
        Assert.False(leaked.RespectsModelOrderingOnly);

        var balanced = leaked with { CandidatesOffered = 33 };
        Assert.True(balanced.CandidatesAreAccountedFor);
    }

    /// <summary>
    /// **候选计数的含义必须说清**：`dropped` 恒为 0 是设计保证，而 `rejected`
    /// 在诗人内核上**也是** 0，因为候选域与 `Apply` 一致。
    ///
    /// <para>
    /// 这条替掉我先前写错的一版：我原想断言"`rejected` 能非零"来证明计数器接上了，
    /// 实测做不到——诗人内核 `CandidateActions` 与 `Apply` 一致：基线 33 候选、
    /// 动画锁 1、GCD 锁 22、无敌人 28，**`applyFails` 全是 0**。
    /// </para>
    /// <para>
    /// 两个 0 的来源不同，必须分开说：
    /// </para>
    /// <list type="bullet">
    /// <item><description>`dropped == 0`：搜索里**没有任何一处读 `valueOf` 来决定跳过候选**，
    /// 所以它不可能非零——这正是计划 §9.1 要的性质，也是本条真正守住的东西。</description></item>
    /// <item><description>`rejected == 0`：这是**内核**的性质（域与 `Apply` 一致），不是搜索的性质。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void TheSearchNeverDropsCandidatesForItsModelAndTheKernelNeverRejectsItsOwnDomain()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var normal = PlanValueInducedSearch.Run(
            kernel, start, start.NowMs + 1_800, nodeBudget: 60, maxDepth: 12,
            static (_, _) => 0f, buffer);

        // **这是要守住的性质**：搜索不因估值删候选。
        // **如实说明证据等级**：`ModelPruningNotImplemented` 在当前实现里恒真——
        // 循环里没有一处读 `valueOf` 决定跳过候选，所以它是**读代码可知**，不是测试验过的。
        // 真正的可失败判据是上面的守恒式。这条断言保留是为了让"该属性被改名/被删"有迹可循；
        // 它原来叫 `CandidatesDroppedByModelIsZero`，那个名字读起来像"数过了几个"。
        Assert.True(normal.ModelPruningNotImplemented);
        Assert.True(normal.RespectsModelOrderingOnly);

        // 内核一致时 rejected 也必然是 0；它不是"被验证的性质"，是前提的结果。
        Assert.Equal(0, normal.CandidatesRejectedByKernel);

        // 直接验证那个前提，而不是只依赖读数：若哪天内核不一致，这条会红，
        // 届时 rejected 才是有意义的信号。
        var count = kernel.CandidateActions(start, buffer, out _);
        var applyFailures = 0;
        for (var index = 0; index < count; index++)
        {
            if (!kernel.Apply(start, buffer[index], out _, out _))
                applyFailures++;
        }

        Assert.Equal(0, applyFailures);
    }

    /// <summary>
    /// **守恒在深度截断与更大预算下仍然成立。**
    ///
    /// <para>
    /// 这条补的是我自己的一个盲区：我先前的守恒测试只跑 `budget=60`、`maxDepth=12`。
    /// 换成更大的预算后立刻看到过 `offered=183 enqueued=109 accounted=False`——
    /// 那不是剪枝，而是**深度上限用尽后不再枚举候选**的路径。
    /// 只在一个预算上看一个不变量，等于没测它的边界。
    /// </para>
    /// <para>
    /// 判据：多种 `maxDepth` × 多种预算下 `offered == enqueued`（内核一致时 rejected 为 0），
    /// 且**至少有一个用例真的触发了深度截断**（否则这条测不到那个路径）。
    /// </para>
    /// </summary>
    [Fact]
    public void ConservationHoldsAcrossDepthsAndBudgets()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];

        var sawTruncation = false;
        foreach (var maxDepth in new[] { 2, 6, 12, 24 })
        {
            foreach (var budget in new[] { 20, 200, 1000 })
            {
                var result = PlanValueInducedSearch.Run(
                    kernel, start, start.NowMs + 3_600, budget, maxDepth,
                    static (_, _) => 0f, buffer);

                Assert.True(
                    result.CandidatesAreAccountedFor,
                    $"maxDepth={maxDepth} budget={budget}: offered={result.CandidatesOffered} "
                    + $"enqueued={result.CandidatesEnqueued} rejected={result.CandidatesRejectedByKernel} "
                    + "");

                // 深度截断的判据：有候选但方案步数正好等于 maxDepth。
                if (result.StepCount == maxDepth)
                    sawTruncation = true;
            }
        }

        // 若没有任何用例触发截断，这条测试就没测到它想去的那条路径。
        Assert.True(sawTruncation, "the fixture must exercise a depth truncation, or this proves nothing");
    }
}
