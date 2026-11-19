using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 搜索引擎在活树里仍可运行的烟测：生产与训练器都不调用它，接进每帧决策前先证明它能产出方案。
/// </summary>
public sealed class PlanDeadlineSearchSmokeTests
{
    [Fact]
    public void RunExpandsNodesAndHandsBackAPlanOnAShortHorizon()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        var horizonMs = state.NowMs + 15_000;
        Span<PlanAction> candidates = stackalloc PlanAction[PlanCapacity.CandidateActions];

        var result = PlanDeadlineSearch.Run(
            kernel,
            state,
            horizonMs,
            PlanDeadline.Unbounded,
            maxDepth: 8,
            valueOf: (s, h) => kernel.HorizonScore(s, h),
            candidateBuffer: candidates,
            nodeBudget: 200);

        Assert.True(result.ExpandedNodes > 0);
        Assert.NotEqual(PlanSearchStopReason.None, result.StopReason);
        Assert.True(result.HasPlan);
        Assert.NotEmpty(result.Steps);
        Assert.Equal(result.StepCount, result.Steps.Length);
    }
}
