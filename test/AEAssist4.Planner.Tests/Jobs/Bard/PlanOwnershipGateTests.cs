using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **归属三档在行为上真的不同**（G14 的回归网）。
///
/// <para>
/// 一直有一份 <see cref="PlanOwnershipGate"/>（`IsSelfSelectable` /
/// `IsOverridableByEmergencyPolicy` / `CountsAsInfeasibilityEvidence`），
/// 而它**零调用点**：<c>BardConstraintSource</c> 只产出 `PlayerHeld`，没有任何一处读归属。
/// 于是三档在行为上只有一档——类型在、语义不在。
/// </para>
/// <para>
/// 这一组钉住"玩家按住的动作不进候选，但仍然是合法的（玩家自己会打）"。
/// 而**前置条件**才是这条测试真正的价值：动作必须**本来就在**候选域里，
/// 否则"它不在域里"验的会是某条无关的前置（歌/资源/射程），而不是归属门。
/// 本仓反复出现过这种假绿，所以这里从真实目录里挑，并在断言之前显式验它先在域里。
/// </para>
/// </summary>
public sealed class PlanOwnershipGateTests
{
    /// <summary>**`PlayerHeld` 的义务 ⇒ 该动作不进候选，但 `IsLegal` 仍为真。**</summary>
    [Fact]
    public void PlayerHeldObligationLeavesTheCandidateSetButStaysLegal()
    {
        var actionId = FirstSelectableActionId();
        var set = new PlanConstraintSet();
        set.Add(Obligation(actionId, PlanConstraintOwnership.PlayerHeld));

        var kernel = new BardPlanningKernel(30_000, constraints: set);
        var state = kernel.CreateStart();

        // ① 前置：**没有那条约束时**它本来在域里。缺这一句，"不在域里"什么都证明不了。
        var plain = new BardPlanningKernel(30_000);
        Assert.True(InDomain(plain, state, actionId), $"{actionId} must be in the domain before any ownership gate");

        // ② 有 `PlayerHeld` 义务 ⇒ 不进候选。
        Assert.False(InDomain(kernel, state, actionId), "a player-held obligation must leave the candidate set");

        // ③ 但**仍然合法**：玩家自己会打，这一发不是"打不出去"。
        Assert.True(kernel.IsLegal(state, PlanAction.Of(actionId, KindOf(actionId), PlanTarget.Self), out var why), why);

        // ④ 归属判据自己也认得它（不是靠别的路径碰巧通过）。
        Assert.True(
            set.IsHeldByPlayerOrExternal(state.NowMs, actionId, KindOf(actionId), PlanTargetId.None),
            "the fixture must actually register a player-held obligation for this action");
    }

    /// <summary>
    /// **`Automatic` 的义务不影响候选**——反例护栏。
    ///
    /// <para>
    /// 规划器自己推的约束**应当**可以被自选。一个"只要有义务就排除"的实现
    /// 会在上面那条里绿、在这里红。
    /// </para>
    /// </summary>
    [Fact]
    public void AutomaticObligationKeepsTheActionSelectable()
    {
        var actionId = FirstSelectableActionId();
        var set = new PlanConstraintSet();
        set.Add(Obligation(actionId, PlanConstraintOwnership.Automatic));

        var kernel = new BardPlanningKernel(30_000, constraints: set);
        var state = kernel.CreateStart();

        Assert.True(InDomain(kernel, state, actionId), "an automatic obligation must not remove the action from the domain");
    }

    /// <summary>
    /// **`ExternalHeld` 同样不进候选**，且**不可被紧急策略覆盖**。
    ///
    /// <para>
    /// 与 `PlayerHeld` 同一档（都不是规划器能自选的），但来源不同。
    /// 两档在 `IsSelfSelectable` 上相同、在 `IsOverridableByEmergencyPolicy` 上**分开**
    /// ——后者是这一条要钉的另一半。
    /// </para>
    /// </summary>
    [Fact]
    public void ExternalHeldObligationAlsoLeavesTheCandidateSet()
    {
        var actionId = FirstSelectableActionId();
        var set = new PlanConstraintSet();
        set.Add(Obligation(actionId, PlanConstraintOwnership.ExternalHeld));

        var kernel = new BardPlanningKernel(30_000, constraints: set);
        var state = kernel.CreateStart();

        Assert.False(InDomain(kernel, state, actionId), "an externally held obligation must leave the candidate set");

        // 而"能不能被紧急策略覆盖"这一档与 `PlayerHeld` 不同。
        Assert.False(PlanOwnershipGate.IsOverridableByEmergencyPolicy(PlanConstraintOwnership.ExternalHeld));
        Assert.True(PlanOwnershipGate.IsOverridableByEmergencyPolicy(PlanConstraintOwnership.PlayerHeld));
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static PlanConstraint Obligation(int actionId, PlanConstraintOwnership ownership) =>
        PlanConstraint.Create(
            PlanConstraintKind.ActionObligation,
            PlanHardness.Hard,
            ownership,
            actionId,
            0,
            30_000,
            "测试：归属门夹具");

    // 从真实目录里挑一个**在起点状态下本来就在候选域里**的动作。
    // 手挑一个 id 很容易挑到被歌/资源前置挡住的动作，于是"它不在域里"
    // 验的会是那条前置、不是归属门。
    private static int FirstSelectableActionId()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = kernel.CreateStart();
        Span<PlanAction> domain = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, domain, out _);
        for (var index = 0; index < count; index++)
        {
            if (!domain[index].IsWait)
                return domain[index].ActionId;
        }

        throw new InvalidOperationException("the candidate domain must contain at least one action");
    }

    private static PlanActionKind KindOf(int actionId) =>
        BardActionTable.Find(actionId) is { } spec ? spec.Kind : PlanActionKind.Ogcd;

    private static bool InDomain(BardPlanningKernel kernel, in PlannerState state, int actionId)
    {
        Span<PlanAction> domain = stackalloc PlanAction[PlanCapacity.CandidateActions];
        var count = kernel.CandidateActions(state, domain, out _);
        for (var index = 0; index < count; index++)
        {
            if (domain[index].ActionId == actionId)
                return true;
        }

        return false;
    }
}
