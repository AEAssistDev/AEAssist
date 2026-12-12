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
/// 赤魔法师纯优先级策略无头基准回归测试：覆盖木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline）四类代表性战斗，检验 rPPS、团辅占比、
/// 零预备过期浪费及零动作失败下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class RedMageStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string PackageFolder = "RedMageAI";
    private const string RotationKey = "AEAssist.ACR.RedMageAI::ai.rdm";
    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    private const uint EmboldenId = 7520;
    private const uint GrandImpactId = 37006;
    private const uint ViceOfThornsId = 37005;
    private const uint PrefulgenceId = 37007;
    private const uint ThornedFlourishStatus = 3876;
    private const uint GrandImpactReadyStatus = 3877;
    private const uint PrefulgenceReadyStatus = 3878;

    static RedMageStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveAchievesHighRPpsAndZeroProcWaste()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 315.0, $"Expected rPPS >= 315.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.24, $"Expected SupportBuffShare >= 0.24, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.EmboldenCount >= 3, $"Expected EmboldenCount >= 3, actual {result.EmboldenCount}.");
    }

    [Fact]
    public void LindwurmTimelineMaintainsHighRPpsAndZeroProcWaste()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 330.0, $"Expected rPPS >= 330.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.27, $"Expected SupportBuffShare >= 0.27, actual {result.SupportBuffShare:P2}.");
    }

    [Fact]
    public void M1STimelineMaximizesUptimeAndSupportAlignment()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 305.0, $"Expected rPPS >= 305.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.26, $"Expected SupportBuffShare >= 0.26, actual {result.SupportBuffShare:P2}.");
    }

    [Fact]
    public void M2STwoTargetTimelinePreservesCasterUptimeAndZeroFailures()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 265.0, $"Expected rPPS >= 265.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.16, $"Expected SupportBuffShare >= 0.16, actual {result.SupportBuffShare:P2}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var jobPack = RedMageCombatRunTests.EnsureRedMageJobPackRegistered();
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.RedMage, Level = 100, Role = JobRole.MagicDps });
        world.SetCombatStats(RealisticLevel100Stats);
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobPack.World.ActionsForLevel(100));
        world.DeclareGaugeRules([.. jobPack.World.GaugeRules]);
        world.DeclareDamageModifiers([.. jobPack.World.DamageModifiers]);
        world.DeclareRateModifiers([.. jobPack.World.RateModifiers]);
        world.DeclarePotencyScalings([.. jobPack.World.PotencyScalings]);
        world.DeclareLinearPotencyScalings([.. jobPack.World.LinearPotencyScalings]);
        world.DeclareHitScalings([.. jobPack.World.HitScalings]);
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
            RedMageCombatRunTests.InstallBuiltPackage(manager.AcrRootDirectory, PackageFolder);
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
            var expiredProcs = 0;
            var prevGrand = false;
            var prevThorns = false;
            var prevPrefulgence = false;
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

                var castInStep = new HashSet<uint>();
                while (lastUseIdx < world.UseLog.Count)
                    castInStep.Add(world.UseLog[lastUseIdx++].ActionId);

                var nowGrand = !isDead && world.TryGetStatus(GrandImpactReadyStatus, (uint)PlayerObjectId, out _);
                var nowThorns = !isDead && world.TryGetStatus(ThornedFlourishStatus, (uint)PlayerObjectId, out _);
                var nowPrefulgence = !isDead && world.TryGetStatus(PrefulgenceReadyStatus, (uint)PlayerObjectId, out _);
                if (!isDead)
                {
                    if (prevGrand && !nowGrand && !castInStep.Contains(GrandImpactId)) expiredProcs++;
                    if (prevThorns && !nowThorns && !castInStep.Contains(ViceOfThornsId)) expiredProcs++;
                    if (prevPrefulgence && !nowPrefulgence && !castInStep.Contains(PrefulgenceId)) expiredProcs++;
                }

                prevGrand = nowGrand;
                prevThorns = nowThorns;
                prevPrefulgence = nowPrefulgence;
            }

            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            var effectiveActiveMs = Math.Max(1L, activeMs);
            var rPps = world.TotalRatedPotency / (effectiveActiveMs / 1000.0);
            var supportShare = world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0;
            var emboldenCount = world.UseLog.Count(x => x.ActionId == EmboldenId);

            return new ScenarioBenchmarkMetrics(rPps, supportShare, emboldenCount, expiredProcs, failedActions);
        }
        finally
        {
            core.Dispose();
            JobPacks.RegisterAll();
            if (!JobPackRegistry.Has(JobId.RedMage))
                JobPackRegistry.Register(jobPack);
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
            10_000_000, 10_000_000, 0, 0, null, IsDummy: true), "Dummy0");

    private static PartyMemberSnapshot[] BuildParty() =>
    [
        new(1, PlayerObjectId, JobId.RedMage, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.MagicDps },
        new(2, 1002, JobId.Paladin, 100, 150_000, 150_000, 10_000, 10_000, false) { Role = JobRole.Tank },
        new(3, 1003, JobId.WhiteMage, 100, 95_000, 95_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(4, 1004, JobId.Bard, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps },
        new(5, 1005, JobId.Dragoon, 100, 105_000, 105_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps }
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
        int EmboldenCount,
        int ExpiredProcs,
        int FailedActions);
}
