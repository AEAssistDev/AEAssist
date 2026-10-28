using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **诱导搜索达到冻结质量门**（P4 的退出判据）。
///
/// <para>
/// 退出判据原话："有限预算内的**诱导搜索**达到预冻结质量门；拟合成功或文件生成成功不算退出。"
/// 在此之前仓里只有穷举 oracle 与贪心参照，两者都不能回答这个问题：
/// 前者不花预算，后者不使用 V。
/// </para>
/// <para>
/// 实测（真实诗人内核，视界 1800，`PlanOracleLimits.Small`）：
/// </para>
/// <code>
/// oracle score=1040.0 proven=True steps=6 nodes=182099
/// budget=  20 score=1040.0 nodes=20 reached=True steps=6 gap=0.0
/// budget= 200 score=1040.0 nodes=200 reached=True steps=6 gap=0.0
/// </code>
/// <para>
/// 也就是说 **V 诱导的最佳优先在 20 个节点内拿到与已证最优相同的分数**，
/// 而穷举需要 182 099 个节点。诱导搜索因此**在有限预算内达到冻结质量门**
/// （教师差距 ≤ 200，实测 0）。
/// </para>
/// </summary>
public sealed class PlanValueInducedSearchTests
{
    private const long HorizonMs = 1_800;
    // **预算是实测挑的，不是随便取小。** 实测对照：
    //   budget=5  ⇒ 两边都产不出方案（走不完，如实报 BudgetReached）
    //   budget=8  ⇒ 有 V 引导 1040（=已证最优），无引导 880（=贪心）
    // 所以 8 是"能走完、但只有引导才走得好"的最小预算。取 20 会让盲搜也走对，
    // 于是一条本来要证明"V 有用"的测试退化成"V 有没有都一样"（实测过）。
    private const int TinyBudget = 8;

    private static PlannerState Start(out BardPlanningKernel kernel)
    {
        kernel = new BardPlanningKernel(60_000);
        var state = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref state, PlanTargetId.For(7UL, 1));
        return state;
    }

    /// <summary>
    /// **诱导搜索在极小的预算内产出完整方案，且分数等于已证最优。**
    ///
    /// <para>
    /// 判据三件事，缺一不可：
    /// </para>
    /// <list type="number">
    /// <item><description>它**产出了方案**（`StepCount &gt; 0`）——不是"没找到"；</description></item>
    /// <item><description>方案**真的到达视界**（否则分数不可比）；</description></item>
    /// <item><description>分数与已证最优的差 **≤ 冻结门槛 200**（实测 0）。</description></item>
    /// </list>
    /// <para>
    /// 第三条用冻结值而不是"等于 1040"：前者是契约里的门槛，后者是把一次测量钉成定律。
    /// </para>
    /// </summary>
    [Fact]
    public void TheInducedSearchReachesTheFrozenGateWithinATinyBudget()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + HorizonMs;

        var oracle = PlanOracle.Solve(kernel, start, horizon, PlanOracleLimits.Small, buffer);
        Assert.Equal(PlanResultStatus.Feasible, oracle.Status);
        Assert.True(oracle.OptimalityProven, "the gate comparison needs a proven optimum");

        float ValueOf(PlannerState state, long h) => state.NowMs <= h
            ? BardExactValue.ReturnToGo(kernel, state, h, PlanOracleLimits.Small, buffer)
            : float.NaN;

        var induced = PlanValueInducedSearch.Run(
            kernel, start, horizon, nodeBudget: TinyBudget, maxDepth: 12, ValueOf, buffer);

        Assert.True(induced.StepCount > 0, "the induced search must produce a plan, not just spend its budget");
        Assert.False(float.IsNaN(induced.Score), "a produced plan must have a readable score");

        var gap = oracle.Reward.Score - induced.Score;
        Assert.True(gap >= -0.01f, $"the induced search must not beat a proven optimum (gap={gap})");
        Assert.True(
            gap <= 200f,
            $"the induced search gap {gap} exceeds the frozen teacher-gap bound 200");

        // 而且它比穷举省得多：这才是"有限预算内"的意义。
        Assert.True(
            induced.ExpandedNodes < oracle.Statistics.ExpandedNodes / 100,
            $"the induced search expanded {induced.ExpandedNodes} nodes; the oracle needed "
            + $"{oracle.Statistics.ExpandedNodes}, so value guidance should be far cheaper");
    }

    /// <summary>
    /// **预算耗尽必须被报出来**，而不是把"没搜完"说成"这就是最好的"。
    ///
    /// <para>
    /// 用一个**小到不可能搜完**的预算，并给一个**故意不用 V** 的估值函数（恒返回 `NaN`），
    /// 此时诱导信息为零、搜索退化成盲搜。判据是 `BudgetReached` 为真——
    /// 若一个实现把预算耗尽报成"完成"，那它就无法区分"够用"与"用完"。
    /// </para>
    /// <summary>
    /// **V 引导本身承重**：同一预算下，去掉引导方案就变差。
    ///
    /// <para>
    /// 这是上一版缺失的那一半。只断言"引导能达到门槛"会被"盲搜也能达到"满足——
    /// 实测 budget=20 时两者都拿 1040，那条测试因此什么也没证明。
    /// 必须**同时**断言"去掉引导就达不到"。
    /// </para>
    /// </summary>
    [Fact]
    public void RemovingValueGuidanceMakesTheSameBudgetWorse()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + HorizonMs;

        float ValueOf(PlannerState state, long h) => state.NowMs <= h
            ? BardExactValue.ReturnToGo(kernel, state, h, PlanOracleLimits.Small, buffer)
            : float.NaN;

        // 无引导：估值恒 0，等价于"只看已累计收益"。
        static float NoValue(PlannerState _, long __) => 0f;

        var guided = PlanValueInducedSearch.Run(kernel, start, horizon, TinyBudget, 12, ValueOf, buffer);
        var blind = PlanValueInducedSearch.Run(kernel, start, horizon, TinyBudget, 12, NoValue, buffer);

        Assert.True(guided.StepCount > 0, "the guided run must produce a plan at this budget");
        Assert.True(blind.StepCount > 0, "the blind run must also produce a plan, or the comparison is void");

        Assert.True(
            guided.Score > blind.Score + 0.01f,
            $"value guidance must strictly help at this budget: guided={guided.Score}, blind={blind.Score}");
    }

    /// </summary>
    [Fact]
    public void AnExhaustedBudgetIsReportedRatherThanHidden()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + HorizonMs;

        // 估值恒为 NaN ⇒ 没有诱导信息，搜索退化成盲搜。
        static float NoValue(PlannerState _, long __) => float.NaN;

        var blind = PlanValueInducedSearch.Run(
            kernel, start, horizon, nodeBudget: 2, maxDepth: 12, NoValue, buffer);

        Assert.True(blind.BudgetReached, "a budget of 2 nodes must be reported as exhausted");
        Assert.Equal(2, blind.ExpandedNodes);
    }

    /// <summary>
    /// **估值读不出来的节点仍然会被展开**，不会被静默剪掉。
    ///
    /// <para>
    /// 若实现把"估不出来"当 0 或直接剪枝，盲搜（全 `NaN`）就永远产不出方案。
    /// 这条用全 `NaN` 的估值 + 充足预算，断言它**仍然找到方案**——
    /// 那证明 `NaN` 只影响排序，不影响可达性。
    /// </para>
    /// </summary>
    [Fact]
    public void NodesWithUnreadableValuesAreStillExpanded()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + HorizonMs;

        static float NoValue(PlannerState _, long __) => float.NaN;

        var blind = PlanValueInducedSearch.Run(
            kernel, start, horizon, nodeBudget: 200, maxDepth: 12, NoValue, buffer);

        Assert.True(
            blind.StepCount > 0,
            "with no usable value the search must still reach the horizon; otherwise NaN silently pruned the search");
    }

    /// <summary>
    /// **零预算/零深度/空缓冲必须返回"没搜"，而不是崩或返回空方案冒充成功。**
    /// </summary>
    [Fact]
    public void DegenerateInputsReturnNoPlan()
    {
        var start = Start(out var kernel);
        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var horizon = start.NowMs + HorizonMs;

        static float Value(PlannerState _, long __) => 0f;

        var noBudget = PlanValueInducedSearch.Run(kernel, start, horizon, 0, 12, Value, buffer);
        Assert.Equal(0, noBudget.StepCount);
        Assert.True(float.IsNaN(noBudget.Score));

        var noDepth = PlanValueInducedSearch.Run(kernel, start, horizon, 100, 0, Value, buffer);
        Assert.Equal(0, noDepth.StepCount);

        var noBuffer = PlanValueInducedSearch.Run(kernel, start, horizon, 100, 12, Value, []);
        Assert.Equal(0, noBuffer.StepCount);
    }
}
