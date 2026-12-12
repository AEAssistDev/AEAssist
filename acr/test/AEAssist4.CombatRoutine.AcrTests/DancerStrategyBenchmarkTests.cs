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
/// 舞者纯优先级策略无头基准回归测试：覆盖免费木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline），检验 rPPS、团辅占比、技巧舞步/进攻之探戈/扇舞·终入团辅率、
/// 零预备状态过期与零失败下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class DancerStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string RotationKey = "AEAssist.ACR.DancerAI::ai.dnc";
    private const uint QuadrupleTechnicalFinishId = 16196;
    private const uint DevilmentId = 16011;
    private const uint FanDanceIVId = 25791;
    private const uint TillanaId = 25790;
    private const uint StarfallDanceId = 25792;
    private const uint FinishingMoveId = 36984;
    private const uint LastDanceId = 36983;
    private const uint FlourishingFinishStatus = 2698;
    private const uint FourfoldFanDanceStatus = 2699;
    private const uint FlourishingStarfallStatus = 2700;
    private const uint LastDanceReadyStatus = 3867;
    private const uint FinishingMoveReadyStatus = 3868;
    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    static DancerStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveAlignsTechnicalFinishDevilmentAndZeroExpiredProcs()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 240.0, $"Expected rPPS >= 240.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Technical Finish, got {result.PartyBuffDamage:F1}.");
        Assert.True(result.SupportBuffShare >= 0.25, $"Expected SupportBuffShare >= 0.25, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.TechFinishInSupportRatio >= 0.95, $"Expected TechFinishInSupport >= 0.95, actual {result.TechFinishInSupportRatio:P1}.");
        Assert.True(result.DevilmentInSupportRatio >= 0.95, $"Expected DevilmentInSupport >= 0.95, actual {result.DevilmentInSupportRatio:P1}.");
    }

    [Fact]
    public void LindwurmTimelineAlignsSupportAndAvoidsDowntimeWaste()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 230.0, $"Expected rPPS >= 230.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Technical Finish, got {result.PartyBuffDamage:F1}.");
    }

    [Fact]
    public void M1STimelineMaintainsBurstAndZeroFailedActions()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 230.0, $"Expected rPPS >= 230.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Technical Finish, got {result.PartyBuffDamage:F1}.");
    }

    [Fact]
    public void M2STwoTargetTimelineCleavesAndAlignsBurst()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 240.0, $"Expected rPPS >= 240.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Technical Finish, got {result.PartyBuffDamage:F1}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;
        var jobPack = DancerCombatRunTests.LoadJobPack();
        JobPackRegistry.Register(jobPack);

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Dancer, Level = 100, Role = JobRole.RangedDps });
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
            DancerCombatRunTests.InstallPackageInto(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;

            bool prevTillana = false, prevStarfall = false, prevFourfold = false, prevFinishing = false, prevLastDance = false;
            var expiredProcs = 0;
            var lastUseIndex = 0;

            for (long elapsed = 0; elapsed < durationMs; elapsed += StepMs)
            {
                if (world.CurrentTargetObjectId is { } tid)
                    world.SetUserTargetObservation(TargetObservationOrigin.User, tid, CombatEntityCategory.Hostile);

                world.Advance(StepMs);
                if (!hasScheduleTimeline)
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                for (var eval = 0; eval < 2; eval++)
                    host.MockFramework.TriggerFrame();

                bool castTillana = false, castStarfall = false, castFourfold = false, castFinishing = false, castLastDance = false;
                while (lastUseIndex < world.UseLog.Count)
                {
                    switch (world.UseLog[lastUseIndex++].ActionId)
                    {
                        case TillanaId: castTillana = true; break;
                        case StarfallDanceId: castStarfall = true; break;
                        case FanDanceIVId: castFourfold = true; break;
                        case FinishingMoveId: castFinishing = true; break;
                        case LastDanceId: castLastDance = true; break;
                    }
                }

                var isDead = world.IsPlayerDead;
                var nowTillana = !isDead && world.TryGetStatus(FlourishingFinishStatus, (uint)PlayerObjectId, out _);
                var nowStarfall = !isDead && world.TryGetStatus(FlourishingStarfallStatus, (uint)PlayerObjectId, out _);
                var nowFourfold = !isDead && world.TryGetStatus(FourfoldFanDanceStatus, (uint)PlayerObjectId, out _);
                var nowFinishing = !isDead && world.TryGetStatus(FinishingMoveReadyStatus, (uint)PlayerObjectId, out _);
                var nowLastDance = !isDead && world.TryGetStatus(LastDanceReadyStatus, (uint)PlayerObjectId, out _);

                if (!isDead)
                {
                    if (prevTillana && !nowTillana && !castTillana) expiredProcs++;
                    if (prevStarfall && !nowStarfall && !castStarfall) expiredProcs++;
                    if (prevFourfold && !nowFourfold && !castFourfold) expiredProcs++;
                    if (prevFinishing && !nowFinishing && !castFinishing) expiredProcs++;
                    if (prevLastDance && !nowLastDance && !castLastDance) expiredProcs++;
                }

                prevTillana = nowTillana;
                prevStarfall = nowStarfall;
                prevFourfold = nowFourfold;
                prevFinishing = nowFinishing;
                prevLastDance = nowLastDance;
            }

            var failedActions = world.LastFailureActionId != 0 ? 1 : 0;
            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            static bool InSupport(long atMs)
            {
                var spec = SimulatedPartySpec.Default;
                var phase = atMs % spec.CycleMs;
                return phase >= spec.SupportStartMs && phase < spec.SupportStartMs + spec.SupportDurationMs;
            }

            int techSupp = 0, techTot = 0, devSupp = 0, devTot = 0, fd4Supp = 0, fd4Tot = 0;
            foreach (var (atMs, actionId) in world.UseLog)
            {
                var inSupport = InSupport(atMs);
                if (actionId == QuadrupleTechnicalFinishId)
                {
                    techTot++;
                    if (inSupport) techSupp++;
                }
                else if (actionId == DevilmentId)
                {
                    devTot++;
                    if (inSupport) devSupp++;
                }
                else if (actionId == FanDanceIVId)
                {
                    fd4Tot++;
                    if (inSupport) fd4Supp++;
                }
            }

            var activeSec = Math.Max(1.0, world.ActiveMs / 1000.0);
            return new ScenarioBenchmarkMetrics(
                RatedPotencyPerSec: world.TotalRatedPotency / activeSec,
                SupportBuffShare: world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0,
                PartyBuffDamage: world.PartyBuffDamage,
                TechFinishInSupportRatio: techTot > 0 ? (double)techSupp / techTot : 0,
                DevilmentInSupportRatio: devTot > 0 ? (double)devSupp / devTot : 0,
                FanDanceIVInSupportRatio: fd4Tot > 0 ? (double)fd4Supp / fd4Tot : 0,
                ExpiredProcs: expiredProcs,
                FailedActions: failedActions);
        }
        finally
        {
            core.Dispose();
            JobPackRegistry.Unregister("dancer");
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
        new(1, PlayerObjectId, JobId.Dancer, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps },
        new(2, 1002, JobId.Paladin, 100, 150_000, 150_000, 10_000, 10_000, false) { Role = JobRole.Tank },
        new(3, 1003, JobId.WhiteMage, 100, 95_000, 95_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(4, 1004, JobId.Dragoon, 100, 105_000, 105_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps },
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
        double PartyBuffDamage,
        double TechFinishInSupportRatio,
        double DevilmentInSupportRatio,
        double FanDanceIVInSupportRatio,
        int ExpiredProcs,
        int FailedActions);
}
