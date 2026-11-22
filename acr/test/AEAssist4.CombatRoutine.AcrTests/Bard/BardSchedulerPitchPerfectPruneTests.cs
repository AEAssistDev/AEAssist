using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// PP 持层的落点：<see cref="BardScheduler.CollectHeldPitchPerfect"/> 写进裁剪约束，
/// 归因是 <see cref="BardConstraintTag.ScheduledPitchPerfectHold"/>，且安全层要这一发时整条豁免。
///
/// <para>
/// 这一族与窗头扣留同一条通道（<c>BardPruneRules.Note</c>），所以"软禁"必须能被安全层的
/// <c>safetyForced</c> 覆盖：否则快断的 DoT / 收尾的诗心会被排班扣住，而安全层的改判只在
/// 候选域里找动作，找不到就静默退回收益排序。
/// </para>
/// </summary>
public class BardSchedulerPitchPerfectPruneTests
{
    [Fact]
    public void TheHoldWritesPitchPerfectIntoTheHeldBuffer()
    {
        var scheduler = Open();
        var facts = new PitchPerfectHoldFacts(2, 3_900, 500);

        Span<BardAction> buffer = stackalloc BardAction[2];
        Assert.Equal(1, scheduler.CollectHeldPitchPerfect(facts, buffer));
        Assert.Equal(BardAction.PitchPerfect, buffer[0]);

        // 不到"差一层"时什么都不写。
        Span<BardAction> none = stackalloc BardAction[2];
        Assert.Equal(0, scheduler.CollectHeldPitchPerfect(new PitchPerfectHoldFacts(1, 3_900, 500), none));
    }

    [Fact]
    public void ThePruneEntryNamesThePitchPerfectHold()
    {
        var scheduler = Open();
        var ledger = new BardConstraintLedger();
        var pitchPerfect = (int)BardActions.Of(BardAction.PitchPerfect).CanonicalId;

        BardPruneRules.Collect(
            null,
            scheduler,
            BardSong.WanderersMinuet,
            0,
            0,
            ledger,
            safetyForced: null,
            out var exempted,
            new PitchPerfectHoldFacts(2, 3_900, 500));

        Assert.Equal(0, exempted);
        Assert.True(ledger.TryMatch(pitchPerfect, out var tag));
        Assert.Equal(BardConstraintTag.ScheduledPitchPerfectHold, tag);
        Assert.Equal(1, ledger.CountOf(BardConstraintTag.ScheduledPitchPerfectHold));
    }

    [Fact]
    public void TheSafetyLayerReleasesTheHoldForPitchPerfect()
    {
        var scheduler = Open();
        var ledger = new BardConstraintLedger();
        var pitchPerfect = (int)BardActions.Of(BardAction.PitchPerfect).CanonicalId;

        BardPruneRules.Collect(
            null,
            scheduler,
            BardSong.WanderersMinuet,
            0,
            0,
            ledger,
            safetyForced: BardAction.PitchPerfect,
            out var exempted,
            new PitchPerfectHoldFacts(2, 3_900, 500));

        // 安全层要它：只记一次豁免，不登记约束。
        Assert.Equal(1, exempted);
        Assert.False(ledger.TryMatch(pitchPerfect, out _));
        Assert.Equal(0, ledger.CountOf(BardConstraintTag.ScheduledPitchPerfectHold));
    }

    [Fact]
    public void AnUnrelatedSafetyForceLeavesTheHoldAlone()
    {
        var scheduler = Open();
        var ledger = new BardConstraintLedger();
        var pitchPerfect = (int)BardActions.Of(BardAction.PitchPerfect).CanonicalId;

        BardPruneRules.Collect(
            null,
            scheduler,
            BardSong.WanderersMinuet,
            0,
            0,
            ledger,
            safetyForced: BardAction.IronJaws,
            out var exempted,
            new PitchPerfectHoldFacts(2, 3_900, 500));

        // 安全层要的是伶牙俐齿：只豁免 DoT 续期那条软禁（`exempted = 1`），
        // PP 持层这条别的动作的约束不能被顺带放行。
        Assert.Equal(1, exempted);
        Assert.True(ledger.TryMatch(pitchPerfect, out var tag));
        Assert.Equal(BardConstraintTag.ScheduledPitchPerfectHold, tag);
    }

    private static BardScheduler Open()
    {
        var scheduler = new BardScheduler(
            SchedulePlan.Default,
            BardPolicyParameters.Default with { PpMinStacksToHold = 3, PpProcGuardMs = 1_200 });
        scheduler.Observe(new PlannerState { NowMs = 0, InBurstWindow = true, BurstWindowKnown = true });
        return scheduler;
    }
}
