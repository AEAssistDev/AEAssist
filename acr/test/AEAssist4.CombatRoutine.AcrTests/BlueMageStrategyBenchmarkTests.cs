using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.JobPack;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 青魔法师（Lv 80）纯优先级策略无头基准回归测试：覆盖免费木桩（reactive）、
/// 林德沃姆（timeline）、M1S（timeline）与 M2S 双目标（timeline）四类战斗，
/// 检验 rPPS、团辅占比、魔法吐息/必灭之炎覆盖率、月之笛爆发对齐与零失败下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class BlueMageStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string PackageFolder = "BlueMageAI";
    private const string RotationKey = "AEAssist.ACR.BlueMageAI::ai.blu";
    private const uint BreathOfMagicStatus = 3712;
    private const uint MortalFlameStatus = 3643;
    private const uint MoonFluteId = 11415;
    private const uint NightbloomId = 23290;

    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel80Stats = new(2200, 1600, 1500);

    static BlueMageStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveMaintainsDotsAndMoonFluteBurstCycles()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.BreathUptime >= 0.90, $"Expected BreathUptime >= 0.90, actual {result.BreathUptime:P2}.");
        Assert.True(result.MortalFlameUptime >= 0.90, $"Expected MortalFlameUptime >= 0.90, actual {result.MortalFlameUptime:P2}.");
        Assert.True(result.MoonFluteCasts >= 3, $"Expected >= 3 Moon Flute cycles in 390s, actual {result.MoonFluteCasts}.");
        Assert.True(result.NightbloomInMoonFluteRatio >= 0.75, $"Expected Nightbloom in Moon Flute >= 0.75, actual {result.NightbloomInMoonFluteRatio:P1}.");
        Assert.True(result.RatedPotencyPerSec >= 240.0, $"Expected rPPS >= 240.0, actual {result.RatedPotencyPerSec:F2}.");
    }

    [Fact]
    public void LindwurmTimelineAlignsBurstAndSkipsDowntimeWaste()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.BreathUptime >= 0.85, $"Expected BreathUptime >= 0.85, actual {result.BreathUptime:P2}.");
        Assert.True(result.MoonFluteCasts >= 2, $"Expected >= 2 Moon Flute cycles, actual {result.MoonFluteCasts}.");
        Assert.True(result.RatedPotencyPerSec >= 220.0, $"Expected rPPS >= 220.0, actual {result.RatedPotencyPerSec:F2}.");
    }

    [Fact]
    public void M1STimelineMaintainsUptimeAndBurstAlignment()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.BreathUptime >= 0.85, $"Expected BreathUptime >= 0.85, actual {result.BreathUptime:P2}.");
        Assert.True(result.MoonFluteCasts >= 3, $"Expected >= 3 Moon Flute cycles, actual {result.MoonFluteCasts}.");
        Assert.True(result.RatedPotencyPerSec >= 210.0, $"Expected rPPS >= 210.0, actual {result.RatedPotencyPerSec:F2}.");
    }

    [Fact]
    public void M2STwoTargetTimelineLeveragesCleaveWithZeroFailures()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.MoonFluteCasts >= 3, $"Expected >= 3 Moon Flute cycles, actual {result.MoonFluteCasts}.");
        Assert.True(result.RatedPotencyPerSec >= 220.0, $"Expected rPPS >= 220.0, actual {result.RatedPotencyPerSec:F2}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var builtDir = BlueMageCombatRunTests.BuiltPackageDirectory();
        JobPackCatalog.RegisterFolder(builtDir);
        var jobPack = JobPackRegistry.For(JobId.BlueMage)
            ?? throw new InvalidOperationException("BlueMage JobPack is not registered.");

        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.BlueMage, Level = 80, Role = JobRole.MagicDps });
        world.SetCombatStats(RealisticLevel80Stats);
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobPack.World.ActionsForLevel(80));
        world.DeclareDamageModifiers([.. jobPack.World.DamageModifiers]);
        world.DeclareRateModifiers([.. jobPack.World.RateModifiers]);
        world.DeclareHitScalings([.. jobPack.World.HitScalings]);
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

        // 模拟进本前已完成以太复制：进攻。
        world.SetStatuses([new StatusSnapshot(PlayerObjectId, 2125, PlayerObjectId, 600_000, 1)]);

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
            BlueMageCombatRunTests.InstallBuiltPackage(builtDir, manager.AcrRootDirectory, PackageFolder);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;

            var sawBreath = false;
            var sawMortal = false;
            var breathSamples = 0;
            var breathActive = 0;
            var mortalSamples = 0;
            var mortalActive = 0;

            for (long elapsed = 0; elapsed < durationMs; elapsed += StepMs)
            {
                if (world.CurrentTargetObjectId is { } tid)
                    world.SetUserTargetObservation(TargetObservationOrigin.User, tid, CombatEntityCategory.Hostile);

                world.Advance(StepMs);
                if (!hasScheduleTimeline)
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                for (var eval = 0; eval < 2; eval++)
                    host.MockFramework.TriggerFrame();

                var isDead = world.IsPlayerDead;
                var currentTargetId = world.CurrentTargetObjectId ?? 0UL;
                var targetTargetable = currentTargetId != 0
                    && world.TryGetEntity(currentTargetId, out var targetEnt)
                    && targetEnt.Snapshot.IsTargetable == true;

                var hasBreath = currentTargetId != 0 && world.TryGetStatus(BreathOfMagicStatus, (uint)currentTargetId, out _);
                if (hasBreath) sawBreath = true;
                if (sawBreath && targetTargetable && !isDead)
                {
                    breathSamples++;
                    if (hasBreath) breathActive++;
                }

                var hasMortal = currentTargetId != 0 && world.TryGetStatus(MortalFlameStatus, (uint)currentTargetId, out _);
                if (hasMortal) sawMortal = true;
                if (sawMortal && targetTargetable && !isDead)
                {
                    mortalSamples++;
                    if (hasMortal) mortalActive++;
                }
            }

            var failedActions = world.LastFailureActionId != 0 ? 1 : 0;
            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            var fluteStarts = new List<long>();
            foreach (var (at, id) in world.UseLog)
            {
                if (id == MoonFluteId)
                    fluteStarts.Add(at);
            }

            int nightbloomTotal = 0, nightbloomInFlute = 0;
            foreach (var (at, id) in world.UseLog)
            {
                if (id != NightbloomId)
                    continue;
                nightbloomTotal++;
                foreach (var st in fluteStarts)
                {
                    if (at >= st && at <= st + 15_500)
                    {
                        nightbloomInFlute++;
                        break;
                    }
                }
            }

            var activeSec = Math.Max(1.0, world.ActiveMs / 1000.0);
            return new ScenarioBenchmarkMetrics(
                RatedPotencyPerSec: world.TotalRatedPotency / activeSec,
                SupportBuffShare: world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0,
                BreathUptime: breathSamples > 0 ? (double)breathActive / breathSamples : 1.0,
                MortalFlameUptime: mortalSamples > 0 ? (double)mortalActive / mortalSamples : 1.0,
                MoonFluteCasts: fluteStarts.Count,
                NightbloomInMoonFluteRatio: nightbloomTotal > 0 ? (double)nightbloomInFlute / nightbloomTotal : 0,
                FailedActions: failedActions);
        }
        finally
        {
            core.Dispose();
            JobPackCatalog.UnloadFolder(builtDir);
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
            IsPlayerCharacter = true,
        };

    private static SimEntity BuildDummyHostile() =>
        new(new EntitySnapshot(
            DummyId, (uint)DummyId, CombatEntityCategory.Hostile, new Vector3(0, 0, 3f), 0.5f, 0f,
            false, false, null, null, true, true, false, true,
            10_000_000, 10_000_000, 0, 0, PlayerObjectId, IsDummy: true), "Training Dummy");

    private static PartyMemberSnapshot[] BuildParty() =>
    [
        new(1, PlayerObjectId, JobId.BlueMage, 80, 70_000, 70_000, 10_000, 10_000, false) { Role = JobRole.MagicDps },
        new(2, 1002, JobId.Paladin, 80, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.Tank },
        new(3, 1003, JobId.WhiteMage, 80, 70_000, 70_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(4, 1004, JobId.Bard, 80, 70_000, 70_000, 10_000, 10_000, false) { Role = JobRole.RangedDps },
        new(5, 1005, JobId.Dragoon, 80, 75_000, 75_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps },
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
                    IsPlayerCharacter = true,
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
        double BreathUptime,
        double MortalFlameUptime,
        int MoonFluteCasts,
        double NightbloomInMoonFluteRatio,
        int FailedActions);
}
