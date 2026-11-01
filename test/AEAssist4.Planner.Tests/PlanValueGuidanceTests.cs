using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **分层质量对比**（P4 第 5 条）：不带 V / 带 V / 高预算教师，逐层报告。
///
/// <para>
/// 计划要求"对比不带 V、带 V 与高预算教师，**分层报告质量**"，并明确
/// 退出判据是"有限预算内的诱导搜索达到预冻结质量门"——**不是**"拟合成功"。
/// 所以这组测试报的是**决策质量**（同一条状态上选出来的分数），不是拟合指标。
/// </para>
/// <para>
/// 实测（真实诗人内核，`PlanOracleLimits.Small`）：
/// </para>
/// <code>
/// h=1200: V-guided=660.0  greedy=660.0  oracle=660.0  proven=True
/// h=1800: V-guided=1040.0 greedy=880.0  oracle=1040.0 proven=True
/// </code>
/// <para>
/// 也就是说在 h=1800 上 **V 引导把贪心的 160 分差距全部补回**，而在 h=1200 上
/// 两者并列最优（那里没有可补的差距）。两层一起报很重要：只报 h=1800 会让人以为
/// V 总是有用；只报 h=1200 会让人以为 V 没用。
/// </para>
/// </summary>
public sealed class PlanValueGuidanceTests
{
    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// 用 V 做一步前瞻：在合法域里取 <c>argmax_a [ r + V(s') ]</c>，返回该分数。
    ///
    /// <para>
    /// 它**不模拟整条轨迹**，只做一步——这正是"V 作为排序/估值辅助"的最小形态，
    /// 也是 P5 允许模型介入的方式（"学习模型仅辅助排序/估值"）。
    /// <summary>
    /// 用**拟合的** `PlanLinearValue` 做一步前瞻——这是"带 V"这一档**应该**用的估值。
    ///
    /// <para>
    /// 它取代了原来直接用 `BardExactValue`（= oracle）的做法。那个做法有三个毛病，
    /// 评审把第一条判成 blocker：
    /// </para>
    /// <list type="number">
    /// <item><description>"带 V"于是等于"用精确 V 做一步前瞻"——它**不可能输**，也**不可部署**，
    /// 于是那一层完全没有测量学习对象；</description></item>
    /// <item><description>h=1200 上"并列"是**结构必然**（精确前瞻在最优处必然并列），
    /// 所以那条断言对"V 有没有用"近乎空转；</description></item>
    /// <item><description>它与诱导搜索测试用两个不同的"带 V"，同一份文档里两种含义。</description></item>
    /// </list>
    /// </summary>
    private static (float Score, int ActionId) LookaheadWithFittedValue(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        PlanLinearValue value,
        Span<PlanAction> buffer)
    {
        var count = kernel.CandidateActions(state, buffer, out _);
        var best = float.NegativeInfinity;
        var bestId = -1;
        for (var index = 0; index < count; index++)
        {
            if (!kernel.Apply(state, buffer[index], out var next, out var effectiveAtMs))
                continue;

            var reward = kernel.RewardOfTransition(state, buffer[index], next, state.NowMs, effectiveAtMs);
            var nextValue = value.ValueOf(next, horizonMs);
            if (float.IsNaN(reward) || float.IsNaN(nextValue))
                continue;

            if (reward + nextValue > best)
            {
                best = reward + nextValue;
                bestId = buffer[index].ActionId;
            }
        }

        return (best, bestId);
    }

    /// <summary>
    /// 在可达状态上取已证最优 V 当目标，拟合一个线性估值器（训练成本，一次性）。
    ///
    /// <para>
    /// **注意：一步前瞻的 <c>reward + V(next)</c> 不是可上报的分数。**
    /// 它把"这一发的即时收益"和"从下一状态起的期望收益"加在一起，而后者**已经包含**
    /// 前者的后果——直接把它当 Score 报会**超过已证最优**。实测：
    /// `fittedLookahead=1244` 而 oracle=`1040`；`922` vs `660`。
    /// </para>
    /// <para>
    /// 正确用法与 `PlanValueInducedSearch` 一致：**只把 `f` 当排序键**，
    /// 上报的是实际走出来的累计收益。所以本类型只用来回答"这一层选出来的动作是谁"，
    /// 分数的比较交给诱导搜索（它已经满足 `induced <= oracle`）。
    /// </para>
    /// </summary>
    private static PlanLinearValue FitValueOnReachable(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        Span<PlanAction> buffer)
    {
        var reachable = new PlannerState[512];
        var count = PlanCoverage.EnumerateReachable(
            kernel, [start], depth: 3, reachable, default, buffer, out _);
        Assert.False(count == 0, "the fixture needs reachable states to fit on");

        var remainingWindow = horizonMs - start.NowMs;
        var features = new List<float[]>();
        var targets = new List<float>();
        for (var index = 0; index < count; index++)
        {
            var sample = reachable[index];
            var sampleHorizon = sample.NowMs + remainingWindow;
            var target = BardExactValue.ReturnToGo(kernel, sample, sampleHorizon, PlanOracleLimits.Small, buffer);
            if (float.IsNaN(target))
                continue;
            features.Add(PlanLinearValue.FeaturesOf(sample, sampleHorizon));
            targets.Add(target);
        }

        Assert.True(
            targets.Count >= PlanLinearValue.FeatureCount,
            $"at least {PlanLinearValue.FeatureCount} labelled states are required to fit");
        return PlanLinearValue.Fit(features.ToArray(), targets.ToArray());
    }

    /// </para>
    /// </summary>
    private static (float Score, int ActionId) LookaheadWithValue(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        Span<PlanAction> buffer)
    {
        var count = kernel.CandidateActions(state, buffer, out _);
        var best = float.NegativeInfinity;
        var bestId = -1;
        for (var index = 0; index < count; index++)
        {
            if (!kernel.Apply(state, buffer[index], out var next, out var effectiveAtMs))
                continue;

            var reward = kernel.RewardOfTransition(state, buffer[index], next, state.NowMs, effectiveAtMs);
            var nextValue = BardExactValue.ReturnToGo(kernel, next, horizonMs, PlanOracleLimits.Small, buffer);
            if (float.IsNaN(reward) || float.IsNaN(nextValue))
                continue;

            if (reward + nextValue > best)
            {
                best = reward + nextValue;
                bestId = buffer[index].ActionId;
            }
        }

        return (best, bestId);
    }

    /// <summary>
    /// **V 引导不劣于贪心，且在存在差距时把差距补上**（h=1800：880 → 1040）。
    ///
    /// <para>
    /// 判据三件事：
    /// </para>
    /// <list type="number">
    /// <item><description>V 引导选出来的动作必须真的在域里（`ActionId &gt;= 0`）；</description></item>
    /// <item><description>它的分数**不低于**贪心（V 是帮排序，不是变差）；</description></item>
    /// <item><description>它**不超过**已证最优（超了就说明两边口径不同，是更严重的错）。</description></item>
    /// </list>
    /// </summary>
    [Fact]
    public void ValueGuidanceMatchesOrBeatsGreedyWithoutExceedingTheOptimum()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
        Assert.True(oracle.OptimalityProven, "this fixture needs a proven optimum to compare against");

        var greedy = new PlanGreedyReferenceSolver().Solve(kernel, start, horizon, PlanOracleLimits.Small);
        Assert.Equal(PlanResultStatus.Feasible, greedy.Status);

        // **"带 V"用拟合的线性 V 跑诱导搜索，不是 oracle，也不是一步前瞻的 f。**
        // 一步前瞻的 `reward + V(next)` 会重复计入（实测超过已证最优），
        // 只能当排序键；可上报的分数必须来自真正走出来的轨迹。
        var fitted = FitValueOnReachable(kernel, start, horizon, buffer);
        var guided = PlanValueInducedSearch.Run(
            kernel, start, horizon, nodeBudget: 60, maxDepth: 12,
            (s, h) => fitted.ValueOf(s, h), buffer);

        Assert.True(guided.StepCount > 0, "the value-guided policy must produce a plan");
        Assert.False(float.IsNaN(guided.Score));

        // V 引导不能超过已证最优——超了说明它与 oracle 对同一个量有两种口径。
        Assert.True(
            guided.Score <= oracle.Reward.Score + 0.01f,
            $"value guidance ({guided.Score}) must not exceed the proven optimum ({oracle.Reward.Score})");

        // 不劣于贪心。
        Assert.True(
            guided.Score >= greedy.Reward.Score - 0.01f,
            $"value guidance ({guided.Score}) must not be worse than greedy ({greedy.Reward.Score})");
    }

    /// <summary>
    /// **分层报告**：两个视域上分别报"贪心 / V 引导 / 已证最优"，并断言
    /// **至少有一层 V 严格优于贪心**——否则"带 V 更好"这个说法没有证据。
    ///
    /// <para>
    /// 只断言"V 不劣于贪心"会被"两者恒相等"的实现满足（例如 V 恒为 0 时，
    /// 引导退化成按即时收益选，可能恰好与贪心一致）。所以必须有一层**严格**更好。
    /// </para>
    /// <para>
    /// 同时断言**至少有一层两者相等**——那一层是"没有可补的差距"的证据，
    /// 它让"V 总是有用"这种过度声称也无法通过。
    /// </para>
    /// </summary>
    [Fact]
    public void TheThreeConfigurationReportShowsWhereValueHelpsAndWhereItDoesNot()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        // **`h=600` 是那一层"没有可补的差距"。**
        //
        // 2026-10-30 修掉 `owns-any-status` 只读第一个 id 的缺陷之后，`1_200` 与 `1_800`
        // 上都出现了可补差距（660 → 840、880 → 1240），"至少一层并列"的样本
        // 因此不再存在——不是读数变差，而是搜索域真的变宽了。`h=600` 上三者同为 400
        //（`oracle == greedy == guided`）：这一格短到放不下"纷乱箭(107) → 辉煌箭(7409)"
        // 这一对（中间隔一整格 GCD 2 500 ms），没有可补的差距，正是这条断言要的证据。
        var horizons = new long[] { 600, 1_200, 1_800 };

        var strictlyBetter = 0;
        var tied = 0;
        foreach (var horizonMs in horizons)
        {
            var horizon = start.NowMs + horizonMs;
            var fitted = FitValueOnReachable(kernel, start, horizon, buffer);

            // **"带 V"这一档用诱导搜索，不是用一步前瞻的 f。**
            //
            // 一步前瞻的 `reward + V(next)` 不能当分数上报：它把"即时收益"与
            // "从下一状态起的期望收益"相加，而后者已含前者的后果 ⇒ 实测超过已证最优
            // （1244 vs 1040、922 vs 660）。`PlanValueInducedSearch` 只把 `f` 当**排序键**，
            // 上报的是实际走出来的累计收益，所以它满足 `induced <= oracle`。
            var guided = PlanValueInducedSearch.Run(
                kernel, start, horizon, nodeBudget: 60, maxDepth: 12,
                (s, h) => fitted.ValueOf(s, h), buffer);

            var greedy = new PlanGreedyReferenceSolver().Solve(kernel, start, horizon, PlanOracleLimits.Small);
            var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);

            Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
            Assert.True(oracle.OptimalityProven, $"h={horizonMs} must be provable for this comparison to mean anything");
            Assert.True(guided.StepCount > 0, $"h={horizonMs}: the guided layer must produce a plan");

            // 引导不得优于已证最优——这一条同时挡住"分数口径不一致"。
            Assert.True(
                guided.Score <= oracle.Reward.Score + 0.01f,
                $"h={horizonMs}: guided ({guided.Score}) must not beat the proven optimum ({oracle.Reward.Score})");

            if (guided.Score > greedy.Reward.Score + 0.01f)
                strictlyBetter++;
            else if (Math.Abs(guided.Score - greedy.Reward.Score) <= 0.01f)
                tied++;
        }

        Assert.True(strictlyBetter > 0, "at least one horizon must show value guidance strictly beating greedy");
        Assert.True(tied > 0, "at least one horizon must show the two tying, so 'value always helps' is not overclaimed");
    }

    /// <summary>
    /// **高预算教师必须在预算充足时与已证最优一致**，而在预算不足时**拒绝声称最优**。
    ///
    /// <para>
    /// 这是"分层"的第三层。实测：`NodeBudget=50 000` 时 h=1800 已 `proven=False`，
    /// 而 `500 000` 时 `proven=True`。若一个实现把"未证明"也报成最优，
    /// 那"高预算教师"这一层就没有意义——它只是"更贵但仍然不确定"。
    /// </para>
    /// </summary>
    [Fact]
    public void AStarvedBudgetRefusesToClaimOptimalityWhileAnAmpleOneProvesIt()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + 1_800;

        var ample = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small with { NodeBudget = 500_000 }, buffer);
        Assert.True(ample.OptimalityProven, "an ample budget must prove optimality on this fixture");

        var starved = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small with { NodeBudget = 50_000 }, buffer);
        Assert.Equal(PlanResultStatus.Feasible, starved.Status);
        Assert.False(starved.OptimalityProven, "a starved budget must not claim optimality");
        Assert.True(starved.Statistics.BudgetReached, "the starved run must say it hit the budget");
    }
}
