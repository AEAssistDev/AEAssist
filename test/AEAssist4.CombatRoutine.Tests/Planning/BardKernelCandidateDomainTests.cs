using AEAssist4.CombatRoutine.Ai;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

/// <summary>
/// 候选域剪枝开关的行为门：离线求上界时关掉剪枝，生产路径保持逐字节不变。
///
/// <para>
/// 这些门（爆发窗外的开关、锚序、绝峰箭资源门、切歌门……）都是**战术偏好**，不是合法性；
/// 它们只放在候选域。`oracle` 要的是"不被偏好裁掉任何合法选择"，所以需要一个能关掉它们的开关，
/// 而生产路径默认必须是开着的——两条断言一起钉住这件事。
/// </para>
/// </summary>
public sealed class BardKernelCandidateDomainTests
{
    private const int RagingStrikes = 101;
    private const int BattleVoice = 118;

    [Fact]
    public void DefaultKernelPrunesBurstSwitchesOutsideTheWindow()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = OutsideBurstWindow(kernel.CreateStart());

        var ids = CandidateIds(kernel, state);

        Assert.DoesNotContain(RagingStrikes, ids);
        Assert.DoesNotContain(BattleVoice, ids);
    }

    [Fact]
    public void UnprunedKernelOffersBurstSwitchesOutsideTheWindow()
    {
        var kernel = new BardPlanningKernel(120_000, pruneCandidateDomain: false);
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
