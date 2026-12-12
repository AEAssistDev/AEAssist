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
/// 钐镰客纯优先级策略无头基准回归测试：覆盖免费木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline）四类代表性战斗，检验 rPPS、团辅占比、
/// 神秘环团队增伤收益、死亡烙印覆盖率、零预备过期与零失败下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class ReaperStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string RotationKey = "AEAssist.ACR.ReaperAI::ai.rpr";
    private const uint DeathsDesignStatus = 2586;
    private const uint SoulReaverStatus = 2587;
    private const uint ImmortalSacrificeStatus = 2592;
    private const uint EnshroudedStatus = 2593;
    private const uint ExecutionerStatus = 3858;
    private const uint PerfectioParataStatus = 3860;
    private const uint GibbetId = 24382;
    private const uint GallowsId = 24383;
    private const uint GuillotineId = 24384;
    private const uint PlentifulHarvestId = 24385;
    private const uint CommunioId = 24398;
    private const uint ExecutionersGibbetId = 36970;
    private const uint ExecutionersGallowsId = 36971;
    private const uint ExecutionersGuillotineId = 36972;
    private const uint PerfectioId = 36973;

    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    static ReaperStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveMaintainsDeathsDesignAndHighRPps()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.DeathsDesignUptime >= 0.985, $"Expected DeathsDesignUptime >= 0.985, actual {result.DeathsDesignUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 460.0, $"Expected rPPS >= 460.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Arcane Circle, got {result.PartyBuffDamage:F1}.");
        Assert.True(result.SupportBuffShare >= 0.295, $"Expected SupportBuffShare >= 0.295, actual {result.SupportBuffShare:P2}.");
    }

    [Fact]
    public void LindwurmTimelineAlignsArcaneCircleAndZeroProcWaste()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.DeathsDesignUptime >= 0.98, $"Expected DeathsDesignUptime >= 0.98, actual {result.DeathsDesignUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 465.0, $"Expected rPPS >= 465.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Arcane Circle, got {result.PartyBuffDamage:F1}.");
    }

    [Fact]
    public void M1STimelineMaintainsBurstAndZeroFailedActions()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.DeathsDesignUptime >= 0.98, $"Expected DeathsDesignUptime >= 0.98, actual {result.DeathsDesignUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 460.0, $"Expected rPPS >= 460.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Arcane Circle, got {result.PartyBuffDamage:F1}.");
    }

    [Fact]
    public void M2STwoTargetTimelineCleavesAndAlignsBurst()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.DoesNotContain("Plentiful", result.ExpiredDetails, StringComparison.Ordinal);
        Assert.DoesNotContain("Perfectio", result.ExpiredDetails, StringComparison.Ordinal);
        Assert.DoesNotContain("Enshroud", result.ExpiredDetails, StringComparison.Ordinal);
        Assert.True(result.ExpiredProcs <= 1, $"Expected <= 1 unreachable melee proc expiration in m2s, actual {result.ExpiredProcs}: {result.ExpiredDetails}");
        Assert.True(result.RatedPotencyPerSec >= 200.0, $"Expected rPPS >= 200.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Arcane Circle, got {result.PartyBuffDamage:F1}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;
        var jobPack = JobPackRegistry.For(JobId.Reaper) ?? ReaperCombatRunTests.LoadJobPack();
        JobPackRegistry.Register(jobPack);

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Reaper, Level = 100, Role = JobRole.MeleeDps });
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
            ReaperCombatRunTests.InstallPackageInto(manager.AcrRootDirectory);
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
            var ddSamples = 0;
            var ddActive = 0;
            var expiredProcs = 0;
            var expiredDetails = new List<string>();
            var prevPerfectio = false;
            var prevPlentiful = false;
            var prevExecutioner = false;
            var prevReaver = false;
            var prevEnshroud = false;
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
                    activeMs += StepMs;

                if (!isIdle && !isDead && world.CombatElapsedMs > 4_000 && world.CurrentTargetObjectId is > 0 and var activeTarget)
                {
                    ddSamples++;
                    if (world.TryGetStatus(DeathsDesignStatus, (uint)activeTarget, out _))
                        ddActive++;
                }

                var castInStep = new HashSet<uint>();
                while (lastUseIdx < world.UseLog.Count)
                    castInStep.Add(world.UseLog[lastUseIdx++].ActionId);

                var nowPerfectio = !isDead && world.TryGetStatus(PerfectioParataStatus, (uint)PlayerObjectId, out _);
                var nowPlentiful = !isDead && world.TryGetStatus(ImmortalSacrificeStatus, (uint)PlayerObjectId, out _);
                var nowExecutioner = !isDead && world.TryGetStatus(ExecutionerStatus, (uint)PlayerObjectId, out _);
                var nowReaver = !isDead && world.TryGetStatus(SoulReaverStatus, (uint)PlayerObjectId, out _);
                var nowEnshroud = !isDead && world.TryGetStatus(EnshroudedStatus, (uint)PlayerObjectId, out _);
                if (!isDead)
                {
                    if (prevPerfectio && !nowPerfectio && !castInStep.Contains(PerfectioId)) { expiredProcs++; expiredDetails.Add($"Perfectio@{elapsed}"); }
                    if (prevPlentiful && !nowPlentiful && !castInStep.Contains(PlentifulHarvestId)) { expiredProcs++; expiredDetails.Add($"Plentiful@{elapsed}"); }
                    if (prevExecutioner && !nowExecutioner
                        && !(castInStep.Contains(ExecutionersGibbetId) || castInStep.Contains(ExecutionersGallowsId) || castInStep.Contains(ExecutionersGuillotineId)))
                        { expiredProcs++; expiredDetails.Add($"Executioner@{elapsed}"); }
                    if (prevReaver && !nowReaver
                        && !(castInStep.Contains(GibbetId) || castInStep.Contains(GallowsId) || castInStep.Contains(GuillotineId)))
                        { expiredProcs++; expiredDetails.Add($"Reaver@{elapsed}"); }
                    if (prevEnshroud && !nowEnshroud && !castInStep.Contains(CommunioId)) { expiredProcs++; expiredDetails.Add($"Enshroud@{elapsed}"); }
                }

                prevPerfectio = nowPerfectio;
                prevPlentiful = nowPlentiful;
                prevExecutioner = nowExecutioner;
                prevReaver = nowReaver;
                prevEnshroud = nowEnshroud;
            }

            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            var activeSec = Math.Max(1.0, world.ActiveMs / 1000.0);
            return new ScenarioBenchmarkMetrics(
                RatedPotencyPerSec: world.TotalRatedPotency / activeSec,
                SupportBuffShare: world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0,
                PartyBuffDamage: world.PartyBuffDamage,
                DeathsDesignUptime: ddSamples > 0 ? (double)ddActive / ddSamples : 1.0,
                ExpiredProcs: expiredProcs,
                ExpiredDetails: string.Join(", ", expiredDetails),
                FailedActions: failedActions);
        }
        finally
        {
            core.Dispose();
            JobPackRegistry.Unregister("reaper");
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
            DummyId, (uint)DummyId, CombatEntityCategory.Hostile, new Vector3(0, 0, 3f), 0.5f, 0f,
            false, false, null, null, true, true, false, true,
            10_000_000, 10_000_000, 0, 0, PlayerObjectId, IsDummy: true), "Training Dummy");

    private static PartyMemberSnapshot[] BuildParty() =>
    [
        new(1, PlayerObjectId, JobId.Reaper, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps },
        new(2, 1002, JobId.Paladin, 100, 150_000, 150_000, 10_000, 10_000, false) { Role = JobRole.Tank },
        new(3, 1003, JobId.WhiteMage, 100, 95_000, 95_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(4, 1004, JobId.Bard, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps },
        new(5, 1005, JobId.Pictomancer, 100, 105_000, 105_000, 10_000, 10_000, false) { Role = JobRole.MagicDps }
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
        double DeathsDesignUptime,
        int ExpiredProcs,
        string ExpiredDetails,
        int FailedActions);
}
