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

        BardPruneRules.Collect(null, scheduler, BardSong.WanderersMinuet, 0, 0, ledger, safetyForced: null, out _);

        // 归因要分得开：这一条属于"窗头扣留"，不是恢复期、不是换歌、也不是绝峰箭暂缓。
        Assert.True(ledger.TryMatch(ironJaws, out var tag));
        Assert.Equal(BardConstraintTag.ScheduledBurstHeadHold, tag);
        Assert.Equal(1, ledger.CountOf(BardConstraintTag.ScheduledBurstHeadHold));
    }

    // 安全层这一拍要伶牙俐齿时，扣留不许把它登记进ledger。
    //
    // 两道门对同一发动作给出相反结论：扣留说"等窗头交齐再续"，安全层说"再晚就断"。
    // 后者是硬事实，必须赢——否则候选门会把它剔出域，而安全层的改判只在域里找它，
    // 找不到就静默退回收益排序（B1：reference 集 3/20 副本 dot-uptime 掉到 0.95 以下）。
    [Fact]
    public void TheSafetyLayerReleasesTheHoldForTheActionItWants()
    {
        var scheduler = OpenWindow();
        var ledger = new BardConstraintLedger();
        var ironJaws = (int)BardActions.Of(BardAction.IronJaws).CanonicalId;

        // 基线：没有安全层判决时，扣留把伶牙俐齿登记进去。
        var baseline = BardPruneRules.Collect(
            null, scheduler, BardSong.WanderersMinuet, 0, 0, ledger, safetyForced: null, out var noExemption);
        Assert.Equal(0, noExemption);
        Assert.True(ledger.TryMatch(ironJaws, out _));

        // 安全层要它：同一条扣留不再登记，且正好少一条。
        var written = BardPruneRules.Collect(
            null,
            scheduler,
            BardSong.WanderersMinuet,
            0,
            0,
            ledger,
            safetyForced: BardAction.IronJaws,
            out var exempted);

        Assert.Equal(1, exempted);
        Assert.Equal(baseline - 1, written);
        Assert.False(ledger.TryMatch(ironJaws, out _));
    }

    // 豁免按动作判，不是按"安全层有判决"整批放行：安全层要的是单补某一条时，
    // 扣留里的伶牙俐齿照样要被裁掉——否则豁免面太大，等于把这次收益让回给安全层。
    [Fact]
    public void AnUnrelatedSafetyForceLeavesTheHoldAlone()
    {
        var scheduler = OpenWindow();
        var ledger = new BardConstraintLedger();
        var ironJaws = (int)BardActions.Of(BardAction.IronJaws).CanonicalId;

        BardPruneRules.Collect(
            null,
            scheduler,
            BardSong.WanderersMinuet,
            0,
            0,
            ledger,
            safetyForced: BardAction.CausticBite,
            out var exempted);

        Assert.Equal(0, exempted);
        Assert.True(ledger.TryMatch(ironJaws, out var tag));
        Assert.Equal(BardConstraintTag.ScheduledBurstHeadHold, tag);
    }

    private static BardScheduler OpenWindow()
    {
        var scheduler = new BardScheduler(SchedulePlan.Default, BardPolicyParameters.Default);
        scheduler.Observe(new PlannerState { NowMs = 0, InBurstWindow = true, BurstWindowKnown = true });
        return scheduler;
    }
}
