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

        var (guidedScore, guidedAction) = LookaheadWithValue(kernel, start, horizon, buffer);

        Assert.True(guidedAction >= 0, "the value-guided policy must pick a real action");
        Assert.False(float.IsNaN(guidedScore));

        // V 引导不能超过已证最优——超了说明它与 oracle 对同一个量有两种口径。
        Assert.True(
            guidedScore <= oracle.Reward.Score + 0.01f,
            $"value guidance ({guidedScore}) must not exceed the proven optimum ({oracle.Reward.Score})");

        // 不劣于贪心。
        Assert.True(
            guidedScore >= greedy.Reward.Score - 0.01f,
            $"value guidance ({guidedScore}) must not be worse than greedy ({greedy.Reward.Score})");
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
    public void TheLayeredReportShowsWhereValueHelpsAndWhereItDoesNot()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizons = new long[] { 1_200, 1_800 };

        var strictlyBetter = 0;
        var tied = 0;
        foreach (var horizonMs in horizons)
        {
            var horizon = start.NowMs + horizonMs;
            var (guidedScore, _) = LookaheadWithValue(kernel, start, horizon, buffer);
            var greedy = new PlanGreedyReferenceSolver().Solve(kernel, start, horizon, PlanOracleLimits.Small);
            var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);

            Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
            Assert.True(oracle.OptimalityProven, $"h={horizonMs} must be provable for this comparison to mean anything");
            Assert.False(float.IsNaN(guidedScore), $"h={horizonMs}: value guidance must be computable");

            if (guidedScore > greedy.Reward.Score + 0.01f)
                strictlyBetter++;
            else if (Math.Abs(guidedScore - greedy.Reward.Score) <= 0.01f)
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
