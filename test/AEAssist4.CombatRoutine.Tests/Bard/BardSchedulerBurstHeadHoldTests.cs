using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 窗头扣留只认一条排班事实：这一圈有窗，且窗头还有没交出的件。
///
/// <para>
/// 判据与 <see cref="BardScheduler.CollectHeldApex"/> 同一性质——描述"什么时候值得等"，
/// 不描述"该打什么"，所以没有力量、没有优先级，也没有自己的门槛数值：
/// 窗头交齐、没有窗、或排班表里不列这一项，都必须立刻放行。
/// </para>
/// </summary>
public class BardSchedulerBurstHeadHoldTests
{
    [Fact]
    public void HoldsTheDotRefreshWhileTheWindowHeadIsStillBeingHandedOut()
    {
        var scheduler = OpenWindow();

        Span<BardAction> buffer = stackalloc BardAction[4];
        Assert.Equal(1, scheduler.CollectHeldBurstHead(buffer));
        Assert.Equal(BardAction.IronJaws, buffer[0]);
    }

    [Fact]
    public void ReleasesOnceEveryHeadSwitchHasBeenSubmitted()
    {
        // 窗头只列一件：它交出之后就没有"未交齐"这回事。
        var plan = SchedulePlan.Default with { BurstHead = [new BurstHeadStep(101, 0)] };
        var scheduler = new BardScheduler(plan, BardPolicyParameters.Default);
        var state = new PlannerState { NowMs = 5_000, InBurstWindow = true, BurstWindowKnown = true };
        scheduler.Observe(state);

        Span<BardAction> buffer = stackalloc BardAction[4];
        Assert.Equal(1, scheduler.CollectHeldBurstHead(buffer));

        Assert.True(scheduler.TryDue(state, out var step));
        scheduler.NoteSubmitted(step);
        Assert.Equal(0, scheduler.CollectHeldBurstHead(buffer));
    }

    [Fact]
    public void DoesNothingWithoutAWindow()
    {
        // 没有时间轴窗、也没有歌轴周期起点：锚点为空，扣留无从谈起。
        var scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);

        Span<BardAction> buffer = stackalloc BardAction[4];
        Assert.Equal(0, scheduler.CollectHeldBurstHead(buffer));
    }

    [Fact]
    public void AnEmptyListHoldsNothing()
    {
        var noHold = new BardScheduler(
            SchedulePlan.Default with { BurstHeadHold = [] },
            BardPolicyParameters.Default);
        var state = new PlannerState { NowMs = 0, InBurstWindow = true, BurstWindowKnown = true };
        noHold.Observe(state);

        Span<BardAction> buffer = stackalloc BardAction[4];
        Assert.Equal(0, noHold.CollectHeldBurstHead(buffer));
    }

    [Fact]
    public void ThePruneEntryNamesTheHeadHold()
    {
        var scheduler = OpenWindow();
        var ledger = new BardConstraintLedger();
        var ironJaws = (int)BardActions.Of(BardAction.IronJaws).CanonicalId;

        BardPruneRules.Collect(null, scheduler, BardSong.WanderersMinuet, 0, 0, ledger);

        // 归因要分得开：这一条属于"窗头扣留"，不是恢复期、不是换歌、也不是绝峰箭暂缓。
        Assert.True(ledger.TryMatch(ironJaws, out var tag));
        Assert.Equal(BardConstraintTag.ScheduledBurstHeadHold, tag);
        Assert.Equal(1, ledger.CountOf(BardConstraintTag.ScheduledBurstHeadHold));
    }

    private static BardScheduler OpenWindow()
    {
        var scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);
        scheduler.Observe(new PlannerState { NowMs = 0, InBurstWindow = true, BurstWindowKnown = true });
        return scheduler;
    }
}
