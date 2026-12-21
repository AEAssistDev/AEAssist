using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 血量阈值退场（hp-below + 不可选中）的停手预测：以 Boss 血量斜率把「转阶段收尾」提前暴露给 ACR 的停手判定。
/// </summary>
public sealed class AcrTimelineRetireForecastTests
{
    private const uint BossDataId = 15708;
    private const uint BossMaxHp = 1_000_000;

    private sealed class FakeTimeline : ICombatTimeline
    {
        public TimelineSchedule? Current { get; init; }
        public TimelinePhaseState PhaseState { get; set; }
        public TimelineBurstState BurstState => default;
    }

    private static TimelinePhaseTrigger RetireTrigger(float hpPercent = 2f) =>
        TimelinePhaseTrigger.All(new[]
        {
            TimelinePhaseTrigger.HpBelow(hpPercent, entityDataId: BossDataId),
            TimelinePhaseTrigger.TargetableChanged(false, entityDataId: BossDataId),
        });

    private static TimelineSchedule BuildRetireSchedule(params TimelinePhaseTransition[] transitions)
    {
        var p1 = new TimelinePhase(
            "p1", null, null,
            Array.Empty<TimelinePhaseScript>(),
            Array.Empty<TimelineEncounterEvent>(),
            transitions.Length > 0
                ? transitions
                : new[] { new TimelinePhaseTransition("p1-end", RetireTrigger(), 3) },
            Array.Empty<TimelinePhaseSyncPoint>());
        var p1End = new TimelinePhase(
            "p1-end", null, null,
            new[] { new TimelinePhaseScript(0, 3_000, TimelineWindowFlags.Untargetable) },
            Array.Empty<TimelineEncounterEvent>(),
            Array.Empty<TimelinePhaseTransition>(),
            Array.Empty<TimelinePhaseSyncPoint>());

        var graph = new TimelinePhaseGraph("p1", new[] { p1, p1End });
        return new TimelineSchedule(300_000, [], [], [], [], [], graph);
    }

    private static CombatFrame Frame(long combatElapsedMs, float hpPercent, bool targetable = true)
    {
        var boss = new EntitySnapshot(
            999UL, BossDataId, CombatEntityCategory.Hostile, new Vector3(0, 0, 5), 1f, 0f,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsTargetable: targetable, IsHostile: true, IsDead: false, InCombat: true,
            CurrentHp: (uint)(BossMaxHp * hpPercent / 100), MaxHp: BossMaxHp, CurrentMp: 0, MaxMp: 0,
            CurrentTargetObjectId: null)
        {
            IsBoss = true,
        };

        return default(CombatFrame) with
        {
            Header = new CombatFrameHeader(1_000 + combatElapsedMs, 1, 1),
            Encounter = new EncounterSnapshot(
                true, combatElapsedMs, null, 1, 1, DutyState.InProgress, 1, false, true, false, null),
            Entities = new[] { boss },
        };
    }

    [Fact]
    public void RetireForecast_ExposesHpThresholdDowntimeBeforeTargetableEdge()
    {
        var schedule = BuildRetireSchedule();
        var timeline = new FakeTimeline
        {
            Current = schedule,
            PhaseState = new TimelinePhaseState("p1", 60_000, 0),
        };
        var view = new AcrTimelineView();

        // 无血量样本：没有可用的停手预测。
        var first = Frame(60_000, 10f);
        view.Refresh(timeline, first);
        Assert.Equal(long.MaxValue, view.NextDowntimeInMs(60_000));

        // 血量以 1% / 1s 匀速下降：8s 后恰好到 2% 阈值。
        for (var t = 60_250L; t <= 66_000L; t += 250)
        {
            var hp = 10f - (t - 60_000L) / 1_000f;
            view.Refresh(timeline, Frame(t, hp));
        }

        // t=66s 时剩 4%：预计 2s 后跨过 2% 退场阈值。
        var eta = view.NextDowntimeInMs(66_000);
        Assert.InRange(eta, 2_000L - 250, 2_000L + 250);

        // 同一帧重复刷新不得重复采样或改变预测。
        view.Refresh(timeline, Frame(66_000, 4f));
        Assert.Equal(eta, view.NextDowntimeInMs(66_000));

        // 血量已到阈值但仍可选中：退场在即，交出最近 1ms。
        view.Refresh(timeline, Frame(68_000, 2f));
        Assert.Equal(1L, view.NextDowntimeInMs(68_000));

        // 进入停手阶段后走原有阶段窗口（不再依赖预测）。
        timeline.PhaseState = new TimelinePhaseState("p1-end", 0, 1);
        view.Refresh(timeline, Frame(68_100, 2f, targetable: false));
        Assert.Equal(0L, view.NextDowntimeInMs(68_100));
    }

    [Fact]
    public void RetireForecast_DoesNotPredictWhenHpIsFlatOrRefreshHasNoFrame()
    {
        var schedule = BuildRetireSchedule();
        var timeline = new FakeTimeline
        {
            Current = schedule,
            PhaseState = new TimelinePhaseState("p1", 10_000, 0),
        };
        var view = new AcrTimelineView();

        // 只调用不带帧的 Refresh：不产生预测，保持旧行为。
        view.Refresh(timeline);
        Assert.Equal(long.MaxValue, view.NextDowntimeInMs(10_000));

        // 血量不下降（无斜率）时不给出停手预测。
        for (var t = 10_000L; t <= 14_000L; t += 250)
        {
            view.Refresh(timeline, Frame(t, 5f));
            Assert.Equal(long.MaxValue, view.NextDowntimeInMs(t));
        }

        // 换到不存在的阶段：预测必须失效。
        timeline.PhaseState = new TimelinePhaseState("unknown", 0, 0);
        view.Refresh(timeline, Frame(14_250, 5f));
        Assert.Equal(long.MaxValue, view.NextDowntimeInMs(14_250));
    }

    [Fact]
    public void RetireForecast_ClearsOnPhaseChangeWithoutFrame()
    {
        var schedule = BuildRetireSchedule();
        var timeline = new FakeTimeline
        {
            Current = schedule,
            PhaseState = new TimelinePhaseState("p1", 60_000, 0),
        };
        var view = new AcrTimelineView();
        for (var t = 60_000L; t <= 64_000L; t += 250)
            view.Refresh(timeline, Frame(t, 10f - (t - 60_000L) / 1_000f));
        Assert.InRange(view.NextDowntimeInMs(64_000), 3_700L, 4_300L);

        // 不带帧的 Refresh 也必须立刻作废旧阶段预测（p1-end 入口即停手窗）。
        timeline.PhaseState = new TimelinePhaseState("p1-end", 0, 1);
        view.Refresh(timeline);
        Assert.Equal(0L, view.NextDowntimeInMs(64_100));

        // 回到同 id 的新一轮阶段（transitionCount 变化）时不得复用旧样本。
        timeline.PhaseState = new TimelinePhaseState("p1", 0, 2);
        view.Refresh(timeline);
        Assert.Equal(long.MaxValue, view.NextDowntimeInMs(65_000));
    }

    [Fact]
    public void RetireForecast_RespectsTimeGate()
    {
        var retire = TimelinePhaseTrigger.All(new[]
        {
            TimelinePhaseTrigger.Time(12_000),
            TimelinePhaseTrigger.All(new[]
            {
                TimelinePhaseTrigger.HpBelow(2f, entityDataId: BossDataId),
                TimelinePhaseTrigger.TargetableChanged(false, entityDataId: BossDataId),
            }),
        });
        var schedule = BuildRetireSchedule(new TimelinePhaseTransition("p1-end", retire, 3));
        var timeline = new FakeTimeline
        {
            Current = schedule,
            PhaseState = new TimelinePhaseState("p1", 0, 0),
        };
        var view = new AcrTimelineView();
        for (var t = 0L; t <= 5_000L; t += 250)
        {
            timeline.PhaseState = new TimelinePhaseState("p1", t, 0);
            view.Refresh(timeline, Frame(t, 20f - t * 2f / 1_000f));
        }

        // t=5s：按血量 4s 后到 2%，但 12s 时间门还剩 7s 才到。
        var eta = view.NextDowntimeInMs(5_000);
        Assert.InRange(eta, 6_700L, 7_300L);
    }

    [Fact]
    public void RetireForecast_PrefersHighestPriorityRetireEdge()
    {
        // 低优先级边阈值 10%（若误选会在血量 5% 时给出“已到阈值”），高优先级边才是真正的 2% 阈值。
        var schedule = BuildRetireSchedule(
            new TimelinePhaseTransition("p1-end", RetireTrigger(10f), 0),
            new TimelinePhaseTransition("p1-end", RetireTrigger(2f), 3));
        var timeline = new FakeTimeline
        {
            Current = schedule,
            PhaseState = new TimelinePhaseState("p1", 0, 0),
        };
        var view = new AcrTimelineView();
        for (var t = 0L; t <= 15_000L; t += 250)
        {
            timeline.PhaseState = new TimelinePhaseState("p1", t, 0);
            view.Refresh(timeline, Frame(t, 20f - t / 1_000f));
        }

        var eta = view.NextDowntimeInMs(15_000);
        Assert.InRange(eta, 2_700L, 3_300L);
    }
}
