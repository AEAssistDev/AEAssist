using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Machinist;
using AEAssist4.Simulation;
using Xunit;
using static AEAssist4.Jobs.Machinist.MachinistJobFacts;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>人偶已在场时，只在能挽回自然收尾的最后安全插槽使用超档。</summary>
public sealed partial class MachinistCombatRunTests
{
    private const int OverdriveNow = 100_000;

    [Theory]
    [InlineData(4_500, 6_200, 0, true)]
    [InlineData(4_500, 6_200, 300, false)]
    [InlineData(4_500, 5_999, 0, false)]
    [InlineData(4_500, 6_500, 0, false)]
    [InlineData(5_500, 6_200, 0, false)]
    [InlineData(0, 6_200, 0, false)]
    public void QueenOverdriveAtFightEndRequiresAPositiveTrade(int robotMs, int remainingMs, int latencyMs, bool use)
    {
        var timeline = new TimelineSchedule(OverdriveNow + remainingMs, [], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, robotMs, latencyMs);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            Assert.Equal(use, result.Intent.ActionKey == MachinistActions.Overdrive.Key);
        }, timeline);
    }

    [Theory]
    [InlineData(TimelineWindowFlags.Untargetable, 4_300, 15_000, true)]
    [InlineData(TimelineWindowFlags.Invulnerable, 4_300, 15_000, true)]
    [InlineData(TimelineWindowFlags.Untargetable, 4_300, 6_000, false)]
    [InlineData(TimelineWindowFlags.ActionLocked, 4_300, 15_000, false)]
    [InlineData(TimelineWindowFlags.Untargetable, 3_900, 15_000, false)]
    [InlineData(TimelineWindowFlags.Untargetable, 5_000, 15_000, true)]
    [InlineData(TimelineWindowFlags.Untargetable, 6_900, 15_000, false)]
    public void QueenOverdriveRequiresLosingTheNaturalFinisherDuringDowntime(
        TimelineWindowFlags flags, int startMs, int endMs, bool use)
    {
        var timeline = new TimelineSchedule(180_000,
            [new TimelineSegment(OverdriveNow + startMs, OverdriveNow + endMs, flags)], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, 5_500);
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            Assert.Equal(use, result.Intent.ActionKey == MachinistActions.Overdrive.Key);
        }, timeline);
    }

    // 第 13 场 04:05.426 确认人偶。超档解锁后的四次预告均来不及打完双收尾。
    [Theory]
    [InlineData(7_043, 1_746)]
    [InlineData(7_270, 1_519)]
    [InlineData(7_329, 1_462)]
    [InlineData(7_531, 1_259)]
    public void QueenOverdriveSkipsLateWarningsAfterDeployment(int deployedMs, int warningMs)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, (int)QueenDurationMs - deployedMs) with
            {
                WorldHints = new WorldHints { IsAvailable = true, NextDowntimeInMs = warningMs }
            };
            rotation.OnUpdate(frame, 1);
            Assert.NotEqual(MachinistActions.Overdrive.Key, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey);
        });
    }

    [Theory]
    [InlineData(4_300, 11_000, 0, true)]
    [InlineData(4_300, 11_000, 50, false)]
    [InlineData(4_300, 16_000, 50, true)]
    [InlineData(4_300, null, 0, false)]
    [InlineData(4_300, int.MaxValue, 0, false)]
    [InlineData(4_300, 5_000, 0, false)]
    [InlineData(null, null, 0, false)]
    public void QueenOverdriveRequiresACompleteExternalHint(int? startMs, int? endMs, byte battery, bool use)
    {
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, 5_500) with
            {
                JobGauge = ActiveQueen(5_500, battery),
                WorldHints = new WorldHints
                {
                    IsAvailable = true, NextDowntimeInMs = startMs, NextDowntimeEndInMs = endMs
                }
            };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            Assert.Equal(use, result.Intent.ActionKey == MachinistActions.Overdrive.Key);
        });
    }

    [Theory]
    [InlineData(QueensGambitLevel - 1, QueenOverdrive, true, true)]
    [InlineData(MaxLevel, RookOverdrive, true, true)]
    [InlineData(MaxLevel, QueenOverdrive, false, true)]
    [InlineData(MaxLevel, QueenOverdrive, true, false)]
    public void QueenOverdriveRequiresAnActiveUpgradedQueenAndUsableAction(
        byte level, uint resolved, bool active, bool usable)
    {
        var timeline = new TimelineSchedule(OverdriveNow + 6_200, [], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, 4_500);
            frame = frame with
            {
                Player = frame.Player with { Level = level },
                JobGauge = active ? frame.JobGauge : BatteryGauge(0),
                ActionStates = BuildAvailableStates(rotation.ActionCatalog.Entries, id => id == RookOverdrive,
                    entry => entry with { ResolvedId = resolved, IsUsable = usable })
            };
            rotation.OnUpdate(frame, 1);
            Assert.NotEqual(MachinistActions.Overdrive.Key, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey);
        }, timeline);
    }

    [Theory]
    [InlineData(ExecutionHistoryState.Submitted, false)]
    [InlineData(ExecutionHistoryState.Confirmed, false)]
    [InlineData(ExecutionHistoryState.Rejected, true)]
    public void QueenOverdriveRetriesOnlyAfterFailure(ExecutionHistoryState state, bool retry)
    {
        var timeline = new TimelineSchedule(OverdriveNow + 6_200, [], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var attempt = Confirmed(1, MachinistActions.Overdrive, DummyId, OverdriveNow - 150)
                with { ActualId = QueenOverdrive, State = state };
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, 4_500) with
            {
                ExecutionHistory = new ExecutionHistory(new[] { attempt })
            };
            rotation.OnUpdate(frame, 1);
            var result = rotation.Resolve(frame, ogcdKey, 1);
            Assert.Equal(retry, result.Intent.ActionKey == MachinistActions.Overdrive.Key);
        }, timeline);
    }

    [Fact]
    public void QueenOverdriveYieldsToPairedHypercharge()
    {
        var timeline = new TimelineSchedule(OverdriveNow + 6_200, [], [], [], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, 4_500) with
            {
                ExecutionHistory = new ExecutionHistory(new[]
                    { Confirmed(1, MachinistActions.Wildfire, DummyId, OverdriveNow - 750) })
            };
            rotation.OnUpdate(frame, 1);
            Assert.Equal(MachinistActions.Hypercharge.Key, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey);
        }, timeline);
    }

    [Fact]
    public void QueenOverdriveDoesNotTreatOneDespawnAsPartyDowntime()
    {
        var timeline = new TimelineSchedule(180_000, [], [],
            [new TimelineTarget("add", (uint)DummyId, TimelineTargetRole.Focus, 0, OverdriveNow + 4_300, [])], []);
        InMachinistRotation((rotation, _, ogcdKey) =>
        {
            var frame = OverdriveFrame(rotation.ActionCatalog.Entries, 5_500) with
            {
                Entities = new[]
                {
                    EnemyEntity(DummyId, new(0, 0, 3)).Snapshot,
                    EnemyEntity(DummyId + 1, new(0, 0, 5)).Snapshot,
                }
            };
            rotation.OnUpdate(frame, 1);
            Assert.NotEqual(MachinistActions.Overdrive.Key, rotation.Resolve(frame, ogcdKey, 1).Intent.ActionKey);
        }, timeline);
    }

    [Theory]
    [InlineData("auto", true)]
    [InlineData("100", false)]
    public void QueenOverdriveSendsOneOrderOnlyInAutomaticMode(string robotBattery, bool use)
    {
        var timeline = new TimelineSchedule(180_000,
            [new TimelineSegment(OverdriveNow + 5_300, OverdriveNow + 16_000, TimelineWindowFlags.Untargetable)],
            [], [], []);
        var trace = Run(3_000, enableBurst: true, robotBattery: robotBattery, timeline: timeline,
            prepare: world =>
            {
                world.SetGauge(ActiveQueen(6_000));
                world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = OverdriveNow });
                world.PutOnRecast(SplitShot, BaseGcdMs - 1_800);
            },
            onFrame: (world, _) => world.SetEncounter(world.Encounter with
                { CombatElapsedMs = OverdriveNow + world.MonotonicTimeMs }));
        Assert.Equal(use ? 1 : 0, trace.Count(x => x.Id == QueenOverdrive));
    }

    private static CombatFrame OverdriveFrame(IReadOnlyList<ActionCatalogEntry> entries, int robotMs, int latencyMs = 0)
    {
        var states = BuildAvailableStates(entries, id => id is RookOverdrive or SplitShot or Hypercharge or HeatBlast);
        var frame = SingleTargetFrame(OverdriveNow, 900, states, HeatCost);
        return frame with
        {
            JobGauge = ActiveQueen(robotMs),
            ExecutionWindow = frame.ExecutionWindow with
            {
                WeaveLockBudgetMs = 600, EstimatedLatencyMs = latencyMs, SafetyMarginMs = 0
            }
        };
    }

    private static JobGaugePayload ActiveQueen(int robotMs, byte battery = 0) => new(JobGaugeKind.Machinist, 1, null)
    {
        Machinist = new MachinistGauge
        {
            Heat = HeatCost, Battery = battery, IsRobotActive = true, RobotRemainingMs = robotMs, LastSummonBatteryPower = 70
        }
    };
}
