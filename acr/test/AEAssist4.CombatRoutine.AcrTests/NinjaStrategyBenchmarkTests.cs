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
/// 忍者纯优先级策略无头基准回归测试：覆盖木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline）四类代表性战斗，检验 rPPS、团辅窗占比、
/// 百雷铳与天理人道对齐率及零失败动作下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class NinjaStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string PackageFolder = "NinjaAI";
    private const string RotationKey = "AEAssist.ACR.NinjaAI::ai.nin";
    private const uint KunaisBaneId = 36958;
    private const uint TenriJindoId = 36961;
    private const uint ZeshoMeppoId = 36960;
    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    static NinjaStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveAlignsBurstsWithinSupportWindows()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.RatedPotencyPerSec >= 400.0, $"Expected rPPS >= 400.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.25, $"Expected SupportBuffShare >= 0.25, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.KunaiInSuppRatio >= 0.40, $"Expected KunaiInSuppRatio >= 0.40, actual {result.KunaiInSuppRatio:P1}.");
        Assert.True(result.TenriInSuppRatio >= 0.50, $"Expected TenriInSuppRatio >= 0.50, actual {result.TenriInSuppRatio:P1}.");
    }

    [Fact]
    public void LindwurmTimelineAlignsBurstCooldowns()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.RatedPotencyPerSec >= 380.0, $"Expected rPPS >= 380.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.25, $"Expected SupportBuffShare >= 0.25, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.TenriInSuppRatio >= 0.50, $"Expected TenriInSuppRatio >= 0.50, actual {result.TenriInSuppRatio:P1}.");
    }

    [Fact]
    public void M1STimelineMaintainsHighPotencyAndBurstAlignment()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.RatedPotencyPerSec >= 350.0, $"Expected rPPS >= 350.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.25, $"Expected SupportBuffShare >= 0.25, actual {result.SupportBuffShare:P2}.");
    }

    [Fact]
    public void M2STwoTargetTimelinePreservesBaselineContribution()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.RatedPotencyPerSec >= 200.0, $"Expected rPPS >= 200.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.12, $"Expected SupportBuffShare >= 0.12, actual {result.SupportBuffShare:P2}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;
        var jobPack = EnsureNinjaJobPack();

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Ninja, Level = 100, Role = JobRole.MeleeDps });
        world.SetCombatStats(RealisticLevel100Stats);
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobPack.World.ActionsForLevel(100));
        world.DeclareGaugeRules([.. jobPack.World.GaugeRules]);
        world.DeclareDamageModifiers([.. jobPack.World.DamageModifiers]);
        world.DeclareRateModifiers([.. jobPack.World.RateModifiers]);
        world.DeclarePotencyScalings([.. jobPack.World.PotencyScalings]);
        world.DeclareLinearPotencyScalings([.. jobPack.World.LinearPotencyScalings]);
        world.DeclareHitScalings([.. jobPack.World.HitScalings]);
        if (jobPack.World.Potion is { } potion)
            world.Declare(potion);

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
            InstallBuiltNinjaPackage(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;

            for (long elapsed = 0; elapsed < durationMs; elapsed += StepMs)
            {
                if (world.CurrentTargetObjectId is { } tid)
                    world.SetUserTargetObservation(TargetObservationOrigin.User, tid, CombatEntityCategory.Hostile);

                world.Advance(StepMs);
                if (!hasScheduleTimeline)
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                for (var eval = 0; eval < 2; eval++)
                    host.MockFramework.TriggerFrame();
            }

            var failedActions = world.LastFailureActionId != 0 ? 1 : 0;
            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            int kunaiSupp = 0, kunaiTot = 0, tenriSupp = 0, tenriTot = 0, zeshoSupp = 0, zeshoTot = 0;
            foreach (var (at, id) in world.UseLog)
            {
                var supp = InSupport(at);
                if (id == KunaisBaneId)
                {
                    kunaiTot++;
                    if (supp) kunaiSupp++;
                }
                else if (id == TenriJindoId)
                {
                    tenriTot++;
                    if (supp) tenriSupp++;
                }
                else if (id == ZeshoMeppoId)
                {
                    zeshoTot++;
                    if (supp) zeshoSupp++;
                }
            }

            var activeSec = Math.Max(1.0, world.ActiveMs / 1000.0);
            return new ScenarioBenchmarkMetrics(
                RatedPotencyPerSec: world.TotalRatedPotency / activeSec,
                SupportBuffShare: world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0,
                KunaiInSuppRatio: kunaiTot > 0 ? (double)kunaiSupp / kunaiTot : 0,
                TenriInSuppRatio: tenriTot > 0 ? (double)tenriSupp / tenriTot : 0,
                ZeshoInSuppRatio: zeshoTot > 0 ? (double)zeshoSupp / zeshoTot : 0,
                FailedActions: failedActions);
        }
        finally
        {
            core.Dispose();
            JobPacks.RegisterAll();
            EnsureNinjaJobPack();
        }
    }

    private static IJobPack EnsureNinjaJobPack()
    {
        if (JobPackRegistry.For(JobId.Ninja) is { } existing)
            return existing;

        var packDir = BuiltPackageDirectory();
        AEAssist4.Framework.JobPackCatalog.RegisterFolder(
            packDir,
            message => throw new InvalidOperationException(message));
        return JobPackRegistry.For(JobId.Ninja)
            ?? throw new InvalidOperationException($"Ninja JobPack could not be loaded from '{packDir}'.");
    }

    private static void InstallBuiltNinjaPackage(string acrRootDirectory)
    {
        var sourceRoot = BuiltPackageDirectory();
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
        }
    }

    private static string BuiltPackageDirectory() =>
        Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);

    private static bool InSupport(long atMs)
    {
        var spec = SimulatedPartySpec.Default;
        var phase = atMs % spec.CycleMs;
        return phase >= spec.SupportStartMs && phase < spec.SupportStartMs + spec.SupportDurationMs;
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
            DummyId, (uint)DummyId, CombatEntityCategory.Hostile, new Vector3(0, 0, 2.5f), 0.5f, 0f,
            false, false, null, null, true, true, false, true,
            10_000_000, 10_000_000, 0, 0, PlayerObjectId, IsDummy: true), "Training Dummy");

    private static PartyMemberSnapshot[] BuildParty() =>
    [
        new(1, PlayerObjectId, JobId.Ninja, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps },
        new(2, 1002, JobId.WhiteMage, 100, 95_000, 95_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(3, 1003, JobId.Bard, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps },
        new(4, 1004, JobId.Warrior, 100, 120_000, 120_000, 10_000, 10_000, false) { Role = JobRole.Tank },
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

    /// <summary>无头环境热键空输入。</summary>
    private sealed class HeadlessHotkeyInput : ICombatHotkeyInput
    {
        private static readonly HashSet<int> NoKeys = [];
        public HostInputState Capture(bool isPaused, bool inCombat) =>
            new(IsFocused: true, IsTyping: false, IsPaused: isPaused, InCombat: inCombat,
                PressedKeys: NoKeys, Control: false, Shift: false, Alt: false);
    }

    /// <summary>向模拟器宿主注入只读时间轴的测试替身。</summary>
    private sealed class StaticCombatTimeline(TimelineSchedule? current) : ICombatTimeline
    {
        public TimelineSchedule? Current => current;
        public TimelinePhaseState PhaseState => default;
    }

    /// <summary>单场基准回归指标快照。</summary>
    private readonly record struct ScenarioBenchmarkMetrics(
        double RatedPotencyPerSec,
        double SupportBuffShare,
        double KunaiInSuppRatio,
        double TenriInSuppRatio,
        double ZeshoInSuppRatio,
        int FailedActions);
}
