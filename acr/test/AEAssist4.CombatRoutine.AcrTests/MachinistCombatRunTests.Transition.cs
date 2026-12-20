using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Machinist;
using AEAssist4.Simulation;
using Xunit;
using static AEAssist4.Jobs.Machinist.MachinistJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>以停手前真实可见的提示、战技冷却和回场首拍重建自动召唤选择。</summary>
public sealed partial class MachinistCombatRunTests
{
    // 终战不能带电，但即使将要溢电，也不应让打不出首击的召唤抢掉最后一个插槽。
    [Theory]
    [InlineData(1_222, 0, false)]
    [InlineData(6_000, 0, false)]
    [InlineData(6_001, 0, true)]
    [InlineData(6_100, 100, false)]
    [InlineData(6_101, 100, true)]
    public void QueenAtFightEndNeedsTimeForTheFirstHit(int remainingMs, int latencyMs, bool summon)
    {
        var schedule = new TimelineSchedule(100_000 + remainingMs, [], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or HotShot or SplitShot);
            var frame = SingleTargetFrame(100_000, 1_300, states, 0);
            frame = frame with
            {
                JobGauge = BatteryGauge(GaugeMax),
                ExecutionWindow = frame.ExecutionWindow with { EstimatedLatencyMs = latencyMs, SafetyMarginMs = 0 }
            };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(summon, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        }, schedule);
    }

    // 只剩七秒能打首击，真正终战仍要用掉人偶，暂离则带电回场。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QueenDistinguishesSevenSecondsUntilFightEndFromIntermission(bool terminal)
    {
        var schedule = terminal
            ? new TimelineSchedule(107_000, [], [], [], [])
            : new TimelineSchedule(180_000,
                [new TimelineSegment(107_000, 125_000, TimelineWindowFlags.Untargetable)], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or SplitShot);
            var frame = SingleTargetFrame(100_000, 1_300, states, 0) with
            {
                Party = BuildMachinistBardParty(),
                JobGauge = BatteryGauge(60)
            };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(terminal, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        }, schedule);
    }

    // 按第 3、4 场的战技与回电次序构造完整时间轴。70 电先放，停手前 40、短接敌 40、回场 20。
    [Fact]
    public void QueenSpendsSeventyThenRefillsOnTheReturningAnchorWithoutWaste()
    {
        var schedule = new TimelineSchedule(180_000, [
            new TimelineSegment(17_000, 27_000, TimelineWindowFlags.Untargetable),
            new TimelineSegment(34_000, 54_000, TimelineWindowFlags.Untargetable),
        ], [], [], []);
        var trace = Run(56_000, enableBurst: false, timeline: schedule, stepMs: 50,
            prepare: world =>
            {
                world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0 });
                world.SetGauge(BatteryGauge(70));
                world.PutOnRecast(SplitShot, BaseGcdMs);
                world.PutOnRecast(Drill, 0);
                world.PutOnRecast(AirAnchor, AirAnchorRecastMs - 12_000);
                world.PutOnRecast(ChainSaw, ChainSawRecastMs - 27_000);
            },
            onFrame: (world, elapsed) =>
            {
                world.SetEncounter(world.Encounter with { CombatElapsedMs = elapsed });
                var available = elapsed is < 17_000 or >= 27_000 and < 34_000 or >= 54_000;
                var enemy = EnemyEntity(DummyId, new(0, 0, 3));
                world.SetEntities([PlayerEntity(), enemy with { Snapshot = enemy.Snapshot with { IsTargetable = available } }]);
            });

        var gains = trace.Where(x => x.Id is AutomatonQueen or AirAnchor or HeatedCleanShot or ChainSaw or Excavator).ToArray();
        Assert.Equal(new[] { AutomatonQueen, HeatedCleanShot, AirAnchor, HeatedCleanShot,
            ChainSaw, Excavator, AirAnchor, AutomatonQueen }, gains.Select(x => x.Id));
        Assert.InRange(gains[0].Ms, 0, 1_000);
        Assert.InRange(gains[4].Ms, 27_000, 27_200);
        Assert.InRange(gains[6].Ms, 54_000, 54_200);
        AssertNoBatteryWaste(trace, 70);
    }

    // 第 3、4 场在 03:49.501 / 03:50.000 可插人偶。较早的停手时间是后续预告才给出的。
    [Theory]
    [InlineData(229_501, 1_845, 10_762, 18_247, 33_455, false)]
    [InlineData(230_000, 2_118, 10_591, 18_069, 33_055, false)]
    [InlineData(229_501, 1_845, 10_762, 18_247, -1, false)]
    [InlineData(229_501, 1_845, 10_762, 18_247, 17_932, true)]
    [InlineData(230_000, 2_118, 10_591, 18_069, 17_370, true)]
    public void QueenOnlyBringsSummonForwardWithAdvanceWarning(
        int now, int gcdMs, int anchorMs, int sawMs, int warningMs, bool summon)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or SplitShot or SlugShot or CleanShot or HotShot or ChainSaw,
                state => state.CanonicalId is HotShot or ChainSaw
                    ? state with { IsUsable = false, IsOffCooldown = false,
                        CooldownRemainingMs = state.CanonicalId == HotShot ? anchorMs : sawMs }
                    : state);
            var frame = SingleTargetFrame(now, gcdMs, states, 0);
            frame = frame with
            {
                Player = frame.Player with { Combo = new ComboSnapshot(HeatedSplitShot, 29_000) },
                JobGauge = BatteryGauge(70),
                Party = BuildMachinistBardParty(),
                WorldHints = new WorldHints { IsAvailable = true, NextDowntimeInMs = warningMs },
            };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(summon, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        });
    }

    // 预告变更时已过自然末击的安全点。原连击、空气锚及下一套连击共回 40 电。
    [Theory]
    [InlineData(232_531, 1_225, 7_732, 14_902, 70, HeatedSlugShot, true)]
    [InlineData(235_500, 1_426, 5_091, 11_870, 80, 0, true)]
    [InlineData(232_531, 1_225, 7_732, 14_902, 60, HeatedSlugShot, false)]
    [InlineData(235_500, 1_426, 5_091, 11_870, 50, 0, false)]
    public void QueenReevaluatesLateHintsUsingRemainingWeaponskills(
        int now, int gcdMs, int anchorMs, int warningMs, byte battery, uint combo, bool summon)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or SplitShot or SlugShot or CleanShot or HotShot,
                state => state.CanonicalId == HotShot
                    ? state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = anchorMs }
                    : state);
            var frame = SingleTargetFrame(now, gcdMs, states, 0);
            frame = frame with
            {
                Player = frame.Player with { Combo = new ComboSnapshot(combo, combo == 0 ? 0 : 28_000) },
                JobGauge = BatteryGauge(battery),
                Party = BuildMachinistBardParty(),
                WorldHints = new WorldHints { IsAvailable = true, NextDowntimeInMs = warningMs },
            };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(summon, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        });
    }

    // 临停前还有十二秒，只能打部分。回场首个 GCD 才能打锚时，也要计入这 20 电。
    [Theory]
    [InlineData(80, 30_000, false)]
    [InlineData(90, 30_000, true)]
    [InlineData(90, 30_001, false)]
    public void QueenCountsTheFirstBatteryGainBeforeTheReturnWeave(byte battery, int anchorMs, bool summon)
    {
        var schedule = new TimelineSchedule(300_000,
            [new TimelineSegment(112_000, 130_000, TimelineWindowFlags.Untargetable)], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or SplitShot or HotShot,
                state => state.CanonicalId == HotShot
                    ? state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = anchorMs }
                    : state);
            var frame = SingleTargetFrame(100_000, 1_500, states, 0) with { JobGauge = BatteryGauge(battery) };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(summon, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        }, schedule);
    }

    [Theory]
    [InlineData(80, 121_000, false)]
    [InlineData(90, 121_000, true)]
    [InlineData(90, 121_000, true, 124_000)]
    [InlineData(90, 128_000, false)]
    public void QueenCarriesBatteryPastAShortReengagement(
        byte battery, int secondStopMs, bool summon, int secondReturnMs = 140_000)
    {
        var schedule = new TimelineSchedule(300_000, [
            new TimelineSegment(112_000, 118_000, TimelineWindowFlags.Untargetable),
            new TimelineSegment(secondStopMs, secondReturnMs, TimelineWindowFlags.Untargetable),
        ], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or SplitShot or HotShot,
                state => state.CanonicalId == HotShot
                    ? state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = 22_000 }
                    : state);
            var frame = SingleTargetFrame(100_000, 1_500, states, 0) with { JobGauge = BatteryGauge(battery) };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(summon, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        }, schedule);
    }

    [Theory]
    [InlineData(30_000L, true)]
    [InlineData(29_999L, false)]
    [InlineData(11_999L, false)]
    [InlineData(null, false)]
    public void QueenOnlyProjectsAnObservedReturnWhenItFollowsTheStop(long? endInMs, bool summon)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or SplitShot or HotShot,
                state => state.CanonicalId == HotShot
                    ? state with { IsUsable = false, IsOffCooldown = false, CooldownRemainingMs = 30_000 }
                    : state);
            var frame = SingleTargetFrame(100_000, 1_500, states, 0) with
            {
                JobGauge = BatteryGauge(90),
                WorldHints = new WorldHints { IsAvailable = true, NextDowntimeInMs = 12_000, NextDowntimeEndInMs = endInMs }
            };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(summon, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        });
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, false)]
    public void QueenOnlyCountsTheRemainingShortShotsBeforeReturningToNormalGcd(byte stacks, bool summon)
    {
        // 剩一发时连击落在 2.4/4.9/7.4 秒，剩三发时第三段要到 10.4 秒。
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var states = BuildAvailableStates(rotation.ActionCatalog.Entries,
                id => id is RookAutoturret or SplitShot or SlugShot or CleanShot or HeatBlast);
            var player = SimulatedPlayer.Default.ObjectId;
            var frame = SingleTargetFrame(100_000, 900, states, 0, gcdDurationMs: BlazingGcdMs) with
            {
                Statuses = new[] { new StatusSnapshot(player, OverheatedStatus, player, 8_000, stacks) },
                JobGauge = new JobGaugePayload(JobGaugeKind.Machinist, 1, null)
                {
                    Machinist = new MachinistGauge(0, GaugeMax, true, false, 8_000, 0, 0),
                },
                WorldHints = new WorldHints { IsAvailable = true, NextDowntimeInMs = 9_000 }
            };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(summon, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey == MachinistActions.Robot.Key);
        });
    }

    [Theory]
    [InlineData(100_000, false, null)]
    [InlineData(102_000, false, 116_000L)]
    [InlineData(104_000, true, 113_000L)]
    [InlineData(113_000, true, null)]
    [InlineData(114_000, false, 116_000L)]
    [InlineData(115_999, false, 116_000L)]
    [InlineData(116_000, false, null)]
    [InlineData(117_000, false, null)]
    [InlineData(122_000, false, 135_000L)]
    public void DowntimeEndIncludesOnlyContiguousGlobalAndCurrentPhaseWindows(
        long atMs, bool targetOnly, long? expectedEndMs)
    {
        var view = new AcrTimelineView();
        Assert.Null(view.DowntimeEndMs(100_000, atMs, targetOnly));
        // 现在是 100 秒，阶段已过 1 秒。偏移 15 秒的两秒死亡窗应为全局 [114s, 116s)。
        var graph = new TimelinePhaseGraph("p2", [
            new TimelinePhase("p2", null, null, [
                new TimelinePhaseScript(6_000, 5_000, TimelineWindowFlags.Untargetable),
                new TimelinePhaseScript(15_000, 2_000, TimelineWindowFlags.PlayerDead),
                new TimelinePhaseScript(17_000, 10_000, TimelineWindowFlags.Invulnerable, "add"),
            ], [], [], []),
        ]);
        var timeline = new TimelineSchedule(130_000, [
            new TimelineSegment(122_000, 135_000, TimelineWindowFlags.Untargetable),
            new TimelineSegment(113_000, 115_000, TimelineWindowFlags.ActionLocked),
            new TimelineSegment(108_000, 113_000, TimelineWindowFlags.Invulnerable),
            new TimelineSegment(102_000, 105_000, TimelineWindowFlags.Untargetable),
        ], [], [], [], [], graph);
        view.Refresh(new QueenTransitionTimeline(timeline));
        Assert.Equal(expectedEndMs, view.DowntimeEndMs(100_000, atMs, targetOnly));
    }

    private sealed class QueenTransitionTimeline(TimelineSchedule schedule) : ICombatTimeline
    {
        public TimelineSchedule Current => schedule;
        public TimelinePhaseState PhaseState => new("p2", 1_000, 1);
    }
}
