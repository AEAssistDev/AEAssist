using AEAssist.ACR.BardAI.Policy;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 窗尾 DoT 排班（<see cref="SchedulePlan.WindowTailDot"/>）的到期判据只认当帧事实：
/// 本圈有窗、猛者剩余掉进窗尾宽度、目标身上有 DoT 进了机制门、本圈还没交过。
///
/// <para>
/// 四道门缺一不可，其中两道最容易写错：没有时间轴的场次必须已经由歌轴周期起点建过锚点
/// （否则"窗尾"是无源之水），以及 <c>RefreshWithinMs</c> 是**机制门**而不是收益判断——
/// DoT 还剩很久时即使猛者已经在收尾也不排，因为这一发买不到"覆盖窗关之后的 45 秒"。
/// </para>
/// </summary>
public class BardSchedulerWindowTailTests
{
    private const long NowMs = 10_000;
    private const uint CausticStatus = 1_200;

    [Fact]
    public void FiresOnceTheRagingTailAndTheDotGateBothHold()
    {
        var scheduler = OpenWindow(out var state);

        Assert.True(scheduler.TryDueWindowTail(in state, out var step));
        Assert.Equal(WindowTailAction, step.ActionId);
    }

    [Fact]
    public void DoesNotFireWhileTheRagingWindowStillHasRoom()
    {
        // 猛者剩余 2000 > TailLead 1500：还在窗中段，不是窗尾。
        var scheduler = OpenWindow(out var state, ragingMs: 2_000);

        Assert.False(scheduler.TryDueWindowTail(in state, out _));

        // 边界取"以内"：恰好 1500 到期。
        state = State(ragingMs: 1_500, dotMs: 6_000);
        Assert.True(scheduler.TryDueWindowTail(in state, out _));
    }

    [Fact]
    public void DoesNotFireWithoutRagingStrikes()
    {
        // 猛者没挂（0）：窗其实没开，这一发锁不进猛者那一档，排它没有意义。
        var scheduler = OpenWindow(out var state, ragingMs: 0);

        Assert.False(scheduler.TryDueWindowTail(in state, out _));
    }

    [Fact]
    public void DoesNotFireWhileTheDotsAreStillFarFromRefresh()
    {
        // 猛者已在窗尾，但两条 DoT 都还剩 20 秒：机制门 12000 没进，不排。
        var scheduler = OpenWindow(out var state, ragingMs: 800, dotMs: 20_000);

        Assert.False(scheduler.TryDueWindowTail(in state, out _));

        // 进了门（等于门槛也算）就排。
        state = State(ragingMs: 800, dotMs: 12_000);
        Assert.True(scheduler.TryDueWindowTail(in state, out _));
    }

    [Fact]
    public void DoesNotFireOutsideTheBurstWindowWhenTheTimelineKnowsTheWindow()
    {
        var scheduler = OpenWindow(out var state);
        state.InBurstWindow = false;
        state.NowMs += 100;

        Assert.False(scheduler.TryDueWindowTail(in state, out _));
    }

    [Fact]
    public void NeedsAnAnchorThatWasAlreadyEstablished()
    {
        // 无时间轴、也还没唱过轴首曲：没有锚点，窗尾无从谈起。
        var scheduler = new BardScheduler(TailPlan, BardPolicyParameters.Default);
        var state = State(ragingMs: 800, dotMs: 6_000, windowKnown: false, inWindow: false);

        Assert.False(scheduler.TryDueWindowTail(in state, out _));
    }

    [Fact]
    public void UsesTheSongCycleAnchorWhenThereIsNoTimeline()
    {
        // 无时间轴场次：轴首曲起唱那一帧就是锚点，窗尾按观察到的猛者剩余判。
        var scheduler = new BardScheduler(TailPlan, BardPolicyParameters.Default);
        var state = State(ragingMs: 800, dotMs: 6_000, windowKnown: false, inWindow: false);
        Assert.True(state.SetGauge(PlanGaugeField.ActiveSong, (int)BardSong.WanderersMinuet, 0, PlanFactStamp.Observed));
        scheduler.Observe(in state);

        Assert.True(scheduler.TryDueWindowTail(in state, out var step));
        Assert.Equal(WindowTailAction, step.ActionId);
    }

    [Fact]
    public void FiresOncePerWindowAndRearmsOnTheNextOne()
    {
        var scheduler = OpenWindow(out var state);

        Assert.True(scheduler.TryDueWindowTail(in state, out var step));
        scheduler.NoteSubmitted(step);

        // 本圈已经交过：同一圈内不再排。
        Assert.False(scheduler.TryDueWindowTail(in state, out _));

        // 关窗（下降沿）→ 开窗（上升沿）：新的一圈重新放开。
        state.NowMs += 100;
        state.InBurstWindow = false;
        scheduler.Observe(in state);

        state.NowMs += 100;
        state.InBurstWindow = true;
        scheduler.Observe(in state);

        Assert.True(scheduler.TryDueWindowTail(in state, out _));
    }

    private const uint WindowTailAction = 3_560;

    private static readonly SchedulePlan TailPlan = new()
    {
        SongAxis =
        [
            new SongAxisStep(3_559, 2_000),
            new SongAxisStep(114, 2_000),
            new SongAxisStep(116, 11_000),
        ],
        BurstHead = [new BurstHeadStep(101, 0)],
        WindowTailDot = new WindowTailDotStep(WindowTailAction, 1_500, 12_000),
    };

    private static BardScheduler OpenWindow(out PlannerState state, long ragingMs = 800, long dotMs = 6_000)
    {
        var scheduler = new BardScheduler(TailPlan, BardPolicyParameters.Default);
        state = State(ragingMs, dotMs);
        scheduler.Observe(in state);
        return scheduler;
    }

    private static PlannerState State(
        long ragingMs,
        long dotMs,
        bool windowKnown = true,
        bool inWindow = true)
    {
        var state = new PlannerState
        {
            NowMs = NowMs,
            BurstWindowKnown = windowKnown,
            InBurstWindow = inWindow,
            EnemyCount = 1,
        };

        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(400UL, 1),
            IsTargetable = true,
            HasKnownHp = true,
            MaxHp = 1_000_000,
            Hp = 1_000_000,
        };

        if (dotMs > 0)
        {
            state.Enemies[0].Statuses[0] = new PlanStatusSlot
            {
                StatusId = CausticStatus,
                ExpiresAtMs = NowMs + dotMs,
                Stamp = PlanFactStamp.Observed,
            };
        }

        if (ragingMs > 0)
        {
            state.SelfStatuses[0] = new PlanStatusSlot
            {
                StatusId = BardStatusIds.RagingStrikes,
                Stacks = 1,
                SourceObjectId = 0,
                ExpiresAtMs = NowMs + ragingMs,
                Stamp = PlanFactStamp.Applied,
            };
            state.SelfStatusCount = 1;
        }

        return state;
    }
}
