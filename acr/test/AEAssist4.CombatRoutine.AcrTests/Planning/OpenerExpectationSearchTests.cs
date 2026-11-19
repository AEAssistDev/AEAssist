using System.Linq;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 起手期望作为一等约束进入搜索时的离线实验臂（D30）：只回答「给定第 N 拍的期望，
/// 搜索会不会自己推出满足它的序列」。零生产装配改动，也不改 Contracts。
/// </summary>
public sealed class OpenerExpectationSearchTests
{
    private const int RagingStrikesActionId = 101;

    private static PlanDeadlineSearch.Result Run(in PlannerState start)
    {
        var kernel = new BardPlanningKernel(120_000);
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];
        return PlanDeadlineSearch.Run(
            kernel,
            start,
            start.NowMs + 15_000,
            PlanDeadline.Unbounded,
            maxDepth: 8,
            valueOf: (s, h) => kernel.HorizonScore(s, h),
            candidateBuffer: candidates,
            nodeBudget: 200);
    }

    private static int[] ActionsOf(PlanDeadlineSearch.Result result) =>
        result.Steps.Where(step => step.IsAction).Select(step => step.Action.ActionId).ToArray();

    private static PlannerState WithExpectation(in PlannerState start)
    {
        var state = start;
        Assert.True(state.TryAddObligation(
            PlanConstraintKind.ActionObligation,
            RagingStrikesActionId,
            startMs: 0,
            endMs: 3 * state.GcdDurationMs,
            PlanFactStamp.Observed));
        return state;
    }

    [Fact]
    public void AnActionObligationIsSatisfiedWhenTheActionLandsInsideItsWindow()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = WithExpectation(kernel.CreateStart());

        BardMechanics.AdvanceObligations(ref state, RagingStrikesActionId, effectiveAtMs: 1_000, nowMs: 1_000);

        Assert.True(state.Obligations[0].IsSatisfied);
        Assert.Equal(0, state.MissedObligationCount);
    }

    [Fact]
    public void AnActionObligationMissedByItsWindowBecomesInfeasibilityEvidence()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = WithExpectation(kernel.CreateStart());

        state.NowMs = 3 * state.GcdDurationMs;
        state.MarkMissedObligations();

        Assert.Equal(1, state.MissedObligationCount);
    }

    [Fact]
    public void TheExpectationChangesWhatTheSearchHandsBack()
    {
        var kernel = new BardPlanningKernel(120_000);
        var plain = kernel.CreateStart();
        var expected = WithExpectation(plain);

        var without = Run(plain);
        var with = Run(expected);

        Assert.True(without.HasPlan);
        Assert.True(with.HasPlan);
        Assert.NotEqual(ActionsOf(without), ActionsOf(with));
        Assert.True(with.Score < without.Score);

        // 当前缺口的可执行证据（见计划文档 §P1.5.6）：义务只经
        // `BardPlanningKernel.CandidateActions` 的 `MissedObligationCount` 门做可行性剪枝，
        // `PlanDeadlineSearch.LedgerScore` 不读义务 ⇒ 零威力开关没有任何收益，
        // 搜索不会主动把它排进序列。补上「期望 → 分数」接线后这条断言应当反转。
        Assert.DoesNotContain(RagingStrikesActionId, ActionsOf(with));
    }

    /// <summary>
    /// 补线形态的正面探测：把「期望已满足」写进节点排序值，看搜索会不会自己把那件零威力开
    /// 关排进序列。这是 D30 里「期望 → 分数」接线的最小可运行形状，仍然只在离线臂里。
    /// </summary>
    [Fact]
    public void ARewardForTheSatisfiedExpectationMovesTheSearchTowardTheBuff()
    {
        var kernel = new BardPlanningKernel(120_000);
        var expected = WithExpectation(kernel.CreateStart());
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel,
            expected,
            expected.NowMs + 15_000,
            PlanDeadline.Unbounded,
            maxDepth: 8,
            valueOf: (s, h) => kernel.HorizonScore(s, h)
                               + (s.ObligationCount > 0 && s.Obligations[0].IsSatisfied ? 5_000f : 0f),
            candidateBuffer: candidates,
            nodeBudget: 200);

        Assert.True(result.HasPlan);
        Assert.Contains(RagingStrikesActionId, ActionsOf(result));
    }
}
