using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 复活后的 DoT 重上门：判据从"复活后 10 秒内一律不重上"换成"剩下超过 3 秒的那条不重上"。
// 这里只读约束集里出现了哪些禁令——"能不能补"这个问题在约束层就已经回答完了。
public sealed class RecoveryDotGuardTests
{
    private const long NowMs = 20_000;
    private const long GuardUntilMs = NowMs + 10_000;
    private const long RefreshBelowMs = 3_000;

    [Fact]
    public void DotsWithMoreThanThreeSecondsRemainingAreNotReappliedAfterResurrection()
    {
        // 两条都在、都还够长：三条禁令全都要在（刁嘴连两条一起续的那条也算一条）。
        var set = Contribute(Target(causticMs: 5_000, stormMs: 20_000));

        Assert.True(set.IsProhibited(NowMs, Id(BardAction.CausticBite), PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(NowMs, Id(BardAction.Stormbite), PlanActionKind.Gcd, PlanTargetId.None));
        Assert.True(set.IsProhibited(NowMs, Id(BardAction.IronJaws), PlanActionKind.Gcd, PlanTargetId.None));
    }

    [Fact]
    public void DotsAboutToFallOffAreReapplied()
    {
        // 黄毒剩 2.5 秒、蓝毒已断：一条都不该禁——续在快掉的那条上不是浪费，是必须。
        var set = Contribute(Target(causticMs: 2_500, stormMs: 0));

        Assert.Equal(0, set.Count);
        Assert.False(set.IsProhibited(NowMs, Id(BardAction.CausticBite), PlanActionKind.Gcd, PlanTargetId.None));
        Assert.False(set.IsProhibited(NowMs, Id(BardAction.Stormbite), PlanActionKind.Gcd, PlanTargetId.None));
    }

    [Fact]
    public void MissingDotIsStillAllowedWhileTheOtherIsHeld()
    {
        // 只有黄毒剩得长：禁黄毒，但蓝毒（缺的那条）必须仍可打——"补焦点缺的 DoT"优先于重建循环。
        var set = Contribute(Target(causticMs: 20_000, stormMs: 0));

        Assert.True(set.IsProhibited(NowMs, Id(BardAction.CausticBite), PlanActionKind.Gcd, PlanTargetId.None));
        Assert.False(set.IsProhibited(NowMs, Id(BardAction.Stormbite), PlanActionKind.Gcd, PlanTargetId.None));
        // 两条都在才禁刁嘴，这里只有一条。
        Assert.False(set.IsProhibited(NowMs, Id(BardAction.IronJaws), PlanActionKind.Gcd, PlanTargetId.None));
    }

    [Fact]
    public void GuardStopsAfterTheRecoveryDotWindow()
    {
        // 门右端点已经过去：剩余判据不再生效，一切回到正常循环。
        var control = new BardControl();
        var source = new BardConstraintSource(control);
        var expired = NowMs - 1;
        source.ObserveDotGuard(Target(causticMs: 20_000, stormMs: 20_000), NowMs, expired, RefreshBelowMs);

        var set = new PlanConstraintSet();
        source.Contribute(NowMs, set, out _);

        Assert.Equal(0, set.Count);
    }

    private static PlanConstraintSet Contribute(in BardTarget target)
    {
        var source = new BardConstraintSource(new BardControl());
        source.ObserveDotGuard(in target, NowMs, GuardUntilMs, RefreshBelowMs);
        var set = new PlanConstraintSet();
        source.Contribute(NowMs, set, out _);
        return set;
    }

    private static int Id(BardAction action) => (int)BardActions.Of(action).CanonicalId;

    private static BardTarget Target(long causticMs, long stormMs) =>
        new(
            Id: "boss",
            ObjectId: 7UL,
            DataId: 3_000U,
            Role: TimelineTargetRole.Focus,
            SpawnMs: 0,
            DespawnMs: null,
            HpPercent: 100,
            IsPresent: true,
            IsTargetable: true,
            IsDotBlacklisted: false,
            EstimatedRemainingLifeMs: null,
            TargetableRemainingMs: null,
            CausticRemainingMs: causticMs,
            StormRemainingMs: stormMs,
            CausticSnapshotMultiplier: 1f,
            StormSnapshotMultiplier: 1f);
}
