using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 龙骑士纯优先级策略无头基准回归测试：覆盖免费木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline），检验 rPPS、团辅占比、战斗连祷团队增益、
/// 龙枪覆盖率、零预备状态过期与零失败下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class DragoonStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string RotationKey = "AEAssist.ACR.DragoonAI::ai.drg";
    private const uint MirageDiveId = 7399;
    private const uint NastrondId = 7400;
    private const uint RiseOfTheDragonId = 36953;
    private const uint StarcrossId = 36956;
    private const uint DiveReadyStatus = 1243;
    private const uint PowerSurgeStatus = 2720;
    private const uint NastrondReadyStatus = 3844;
    private const uint DragonsFlightStatus = 3845;
    private const uint StarcrossReadyStatus = 3846;
    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    static DragoonStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveMaintainsPowerSurgeLitanyAndZeroExpiredProcs()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.PowerSurgeUptime >= 0.99, $"Expected PowerSurgeUptime >= 0.99, actual {result.PowerSurgeUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 440.0, $"Expected rPPS >= 440.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Battle Litany, got {result.PartyBuffDamage:F1}.");
        Assert.True(result.SupportBuffShare >= 0.31, $"Expected SupportBuffShare >= 0.31, actual {result.SupportBuffShare:P2}.");
    }

    [Fact]
    public void LindwurmTimelineAlignsBurstAndAvoidsProcWaste()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.PowerSurgeUptime >= 0.99, $"Expected PowerSurgeUptime >= 0.99, actual {result.PowerSurgeUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 445.0, $"Expected rPPS >= 445.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Battle Litany, got {result.PartyBuffDamage:F1}.");
    }

    [Fact]
    public void M1STimelineMaintainsBurstAndZeroFailedActions()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.PowerSurgeUptime >= 0.99, $"Expected PowerSurgeUptime >= 0.99, actual {result.PowerSurgeUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 435.0, $"Expected rPPS >= 435.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Battle Litany, got {result.PartyBuffDamage:F1}.");
    }

    [Fact]
    public void M2STwoTargetTimelineCleavesAndPreservesUptime()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.PowerSurgeUptime >= 0.80, $"Expected PowerSurgeUptime >= 0.80, actual {result.PowerSurgeUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 250.0, $"Expected rPPS >= 250.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Battle Litany, got {result.PartyBuffDamage:F1}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;
        var jobPack = DragoonCombatRunTests.LoadJobPack();
        JobPackRegistry.Register(jobPack);

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Dragoon, Level = 100, Role = JobRole.MeleeDps });
        world.SetCombatStats(RealisticLevel100Stats);
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobPack.World.ActionsForLevel(100));
        world.DeclareDamageModifiers([.. jobPack.World.DamageModifiers]);
        world.DeclareRateModifiers([.. jobPack.World.RateModifiers]);
        world.SetGauge(jobPack.World.CreateGaugeModel().GetPayload());
        world.SetEncounter(world.Encounter with { InCombat = true, CombatElapsedMs = 0, DutyState = DutyState.InProgress, IsHighEndDuty = true });

        var party = BuildParty();
        world.SetParty(party);

        if (schedule.Timeline.Targets.Count > 0)
        {
            world.SetEntities([new SimEntity(BuildPlayerSnapshot(world.Player), "SimPlayer"), .. BuildPartyEntities(party)]);
            world.SetSchedule(schedule);
            if (world.CurrentTargetObjectId is { } initialTarget)
                world.SetUserTargetObservation(TargetObservationOrigin.User, initialTarget, CombatEntityCategory.Hostile);
        }
        else
        {
            world.SetEntities([new SimEntity(BuildPlayerSnapshot(world.Player), "SimPlayer"), BuildDummyHostile(), .. BuildPartyEntities(party)]);
            world.SetCurrentTarget(DummyId);
            world.SetUserTargetObservation(TargetObservationOrigin.User, DummyId, CombatEntityCategory.Hostile);
            world.SetSchedule(schedule);
        }

        var hasScheduleTimeline = schedule.LengthMs > 0
            || schedule.Segments.Count > 0
            || schedule.Timeline.Targets.Count > 0;

        using var directory = new TemporaryDirectory();
        var host = new MockDalamudHost(world, directory.Path);
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        using var core = CoreEntry.Initialize(services, overrides =>
        {
            SimulatorEnvironment.Apply(overrides, world);
            overrides.AddSingleton<ICombatHotkeyInput>(new HeadlessHotkeyInput());
            for (var i = overrides.Count - 1; i >= 0; i--)
            {
                if (overrides[i].ServiceType == typeof(ICombatTimeline))
                    overrides.RemoveAt(i);
            }

            overrides.AddSingleton<ICombatTimeline>(new StaticCombatTimeline(timelineForAcr));
        });

        try
        {
            var config = App.Resolve<Configuration>();
            config.Probe.Enabled = false;
            config.TargetSelector.Enabled = false;
            config.TargetSelector.KeepCurrentTarget = false;
            config.TargetSelector.ExcludeTrainingDummies = false;

            var manager = App.Resolve<RotationManager>();
            DragoonCombatRunTests.InstallPackageInto(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;

            var failedActions = 0;
            var sawWorldFailure = false;
            long activeMs = 0;
            var surgeSamples = 0;
            var surgeActive = 0;
            var expiredProcs = 0;
            var prevDive = false;
            var prevNastrond = false;
            var prevFlight = false;
            var prevStarcross = false;
            var lastUseIdx = 0;

            for (long elapsed = 0; elapsed < durationMs; elapsed += StepMs)
            {
                if (world.CurrentTargetObjectId is { } tid)
                    world.SetUserTargetObservation(TargetObservationOrigin.User, tid, CombatEntityCategory.Hostile);

                world.Advance(StepMs);
                if (!hasScheduleTimeline)
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                for (var eval = 0; eval < 2; eval++)
                    host.MockFramework.TriggerFrame();

                if (world.LastFailureActionId != 0 && !sawWorldFailure)
                {
                    sawWorldFailure = true;
                    failedActions++;
                }

                var isDead = world.IsPlayerDead;
                var isIdle = world.IsPlayerActionLocked || world.CurrentWindow.HasFlag(FightWindow.Untargetable);
                if (!isIdle)
                {
                    activeMs += StepMs;
                    if (!isDead && world.CombatElapsedMs > 10_000)
                    {
                        surgeSamples++;
                        if (world.TryGetStatus(PowerSurgeStatus, (uint)PlayerObjectId, out _))
                            surgeActive++;
                    }
                }

                var castInStep = new HashSet<uint>();
                while (lastUseIdx < world.UseLog.Count)
                    castInStep.Add(world.UseLog[lastUseIdx++].ActionId);

                var nowDive = !isDead && world.TryGetStatus(DiveReadyStatus, (uint)PlayerObjectId, out _);
                var nowNastrond = !isDead && world.TryGetStatus(NastrondReadyStatus, (uint)PlayerObjectId, out _);
                var nowFlight = !isDead && world.TryGetStatus(DragonsFlightStatus, (uint)PlayerObjectId, out _);
                var nowStarcross = !isDead && world.TryGetStatus(StarcrossReadyStatus, (uint)PlayerObjectId, out _);
                if (!isDead)
                {
                    if (prevDive && !nowDive && !castInStep.Contains(MirageDiveId)) expiredProcs++;
                    if (prevNastrond && !nowNastrond && !castInStep.Contains(NastrondId)) expiredProcs++;
                    if (prevFlight && !nowFlight && !castInStep.Contains(RiseOfTheDragonId)) expiredProcs++;
                    if (prevStarcross && !nowStarcross && !castInStep.Contains(StarcrossId)) expiredProcs++;
                }

                prevDive = nowDive;
                prevNastrond = nowNastrond;
                prevFlight = nowFlight;
                prevStarcross = nowStarcross;
            }

            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            var effectiveActiveMs = Math.Max(1L, activeMs);
            var rPps = world.TotalRatedPotency / (effectiveActiveMs / 1000.0);
            var supportShare = world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0;

            return new ScenarioBenchmarkMetrics(
                rPps,
                supportShare,
                world.PartyBuffDamage,
                surgeSamples > 0 ? (double)surgeActive / surgeSamples : 1.0,
                expiredProcs,
                failedActions);
        }
        finally
        {
            core.Dispose();
            JobPackRegistry.Unregister("dragoon");
            JobPacks.RegisterAll();
        }
    }

    private static EntitySnapshot BuildPlayerSnapshot(SimulatedPlayer player) =>
        new(
            player.ObjectId, 0, CombatEntityCategory.Friendly, Vector3.Zero, 0.5f, 0f,
            false, false, null, null, true, false, false, false,
            player.CurrentHp, player.MaxHp, 10_000, 10_000, null)
        {
            Role = player.Role,
            IsPlayerCharacter = true
        };

    private static SimEntity BuildDummyHostile() =>
        new(new EntitySnapshot(
            DummyId, (uint)DummyId, CombatEntityCategory.Hostile, new Vector3(0, 0, 2.5f), 0.5f, 0f,
            false, false, null, null, true, true, false, true,
            10_000_000, 10_000_000, 0, 0, PlayerObjectId, IsDummy: true), "Training Dummy");

    private static PartyMemberSnapshot[] BuildParty() =>
    [
        new(1, PlayerObjectId, JobId.Dragoon, 100, 105_000, 105_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps },
        new(2, 1002, JobId.Warrior, 100, 150_000, 150_000, 10_000, 10_000, false) { Role = JobRole.Tank },
        new(3, 1003, JobId.WhiteMage, 100, 95_000, 95_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(4, 1004, JobId.Bard, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps }
    ];

    private static SimEntity[] BuildPartyEntities(PartyMemberSnapshot[] party)
    {
        var list = new List<SimEntity>(party.Length);
        foreach (var member in party)
        {
            if (member.ObjectId == PlayerObjectId)
                continue;
            list.Add(new SimEntity(
                new EntitySnapshot(
                    member.ObjectId, 0, CombatEntityCategory.PartyMember, new Vector3(0, 0, 1), 0.5f, 0f,
                    null, null, null, null, true, false, false, true,
                    member.CurrentHp, member.MaxHp, member.CurrentMp, member.MaxMp, null)
                {
                    Role = member.Role,
                    IsPlayerCharacter = true
                },
                $"Party{member.Slot}"));
        }

        return [.. list];
    }

    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: NoKeys, Control: false, Shift: false, Alt: false);
    }

    private sealed class StaticCombatTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }

    private readonly record struct ScenarioBenchmarkMetrics(
        double RatedPotencyPerSec,
        double SupportBuffShare,
        double PartyBuffDamage,
        double PowerSurgeUptime,
        int ExpiredProcs,
        int FailedActions);
}
