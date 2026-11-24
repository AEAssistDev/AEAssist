using AEAssist4.JobPack.Bard;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 候选域不按战术偏好剪枝：爆发窗外的开关同样留在域里，打不打由收益与约束集回答。
/// 按窗口/歌/诗心剪枝的门不是合法性——只要有一条回到域里，就会出现「某些帧看不到开关」的隐性行为，
/// 读数上只表现为收益对不上。
/// </summary>
public sealed class BardKernelCandidateDomainTests
{
    private const int RagingStrikes = 101;
    private const int BattleVoice = 118;

    [Fact]
    public void TheKernelKeepsBurstSwitchesInTheDomainOutsideTheWindow()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = OutsideBurstWindow(kernel.CreateStart());

        var ids = CandidateIds(kernel, state);

        Assert.Contains(RagingStrikes, ids);
        Assert.Contains(BattleVoice, ids);
    }

    private static PlannerState OutsideBurstWindow(in PlannerState start)
    {
        var state = start;
        state.BurstWindowKnown = true;
        state.InBurstWindow = false;
        return state;
    }

    private static HashSet<int> CandidateIds(BardPlanningKernel kernel, in PlannerState state)
    {
        Span<PlanAction> buffer = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, buffer, out _);
        var ids = new HashSet<int>();
        for (var index = 0; index < count; index++)
            ids.Add(buffer[index].ActionId);
        return ids;
    }
}
