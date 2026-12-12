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
/// 暗黑骑士纯优先级策略无头基准回归测试：覆盖木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline）四类代表性战斗，检验 rPPS、团辅窗占比、
/// 暗影使者与血溅团辅对齐率、暗黑覆盖率及零失败动作下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class DarkKnightStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string PackageFolder = "DarkKnightAI";
    private const string RotationKey = "AEAssist.ACR.DarkKnightAI::ai.drk";
    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    static DarkKnightStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    private static string BuiltDarkKnightDir =>
        Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);

    [Fact]
    public void Free390ReactiveAlignsShadowbringerAndDarkside()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.DarksideUptime >= 0.985, $"Expected DarksideUptime >= 0.985, actual {result.DarksideUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 340.0, $"Expected rPPS >= 340.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.25, $"Expected SupportBuffShare >= 0.25, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.ShadowbringerInSuppRatio >= 0.70, $"Expected ShadowbringerInSuppRatio >= 0.70, actual {result.ShadowbringerInSuppRatio:P1}.");
    }

    [Fact]
    public void LindwurmTimelineAlignsShadowbringerAndBurst()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.DarksideUptime >= 0.985, $"Expected DarksideUptime >= 0.985, actual {result.DarksideUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 340.0, $"Expected rPPS >= 340.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.25, $"Expected SupportBuffShare >= 0.25, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.ShadowbringerInSuppRatio >= 0.70, $"Expected ShadowbringerInSuppRatio >= 0.70, actual {result.ShadowbringerInSuppRatio:P1}.");
    }

    [Fact]
    public void M1STimelineMaintainsDarksideAndHighBurstAlignment()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.DarksideUptime >= 0.985, $"Expected DarksideUptime >= 0.985, actual {result.DarksideUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 335.0, $"Expected rPPS >= 335.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.25, $"Expected SupportBuffShare >= 0.25, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.ShadowbringerInSuppRatio >= 0.70, $"Expected ShadowbringerInSuppRatio >= 0.70, actual {result.ShadowbringerInSuppRatio:P1}.");
    }

    [Fact]
    public void M2STwoTargetTimelinePreservesBaselineUptimeAndContribution()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.DarksideUptime >= 0.80, $"Expected DarksideUptime >= 0.80, actual {result.DarksideUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 180.0, $"Expected rPPS >= 180.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.12, $"Expected SupportBuffShare >= 0.12, actual {result.SupportBuffShare:P2}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;

        var warnings = new List<string>();
        JobPackCatalog.RegisterFolder(BuiltDarkKnightDir, warnings.Add);
        Assert.Empty(warnings);

        var jobPack = JobPackRegistry.For(JobId.DarkKnight)
            ?? throw new InvalidOperationException("DarkKnight JobPack is not registered.");

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.DarkKnight, Level = 100, Role = JobRole.Tank });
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
            InstallDarkKnightPackageInto(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;

            var darksideSamples = 0;
            var darksideActive = 0;

            for (long elapsed = 0; elapsed < durationMs; elapsed += StepMs)
            {
                if (world.CurrentTargetObjectId is { } tid)
                    world.SetUserTargetObservation(TargetObservationOrigin.User, tid, CombatEntityCategory.Hostile);

                world.Advance(StepMs);
                if (!hasScheduleTimeline)
                    world.SetEncounter(world.Encounter with { CombatElapsedMs = world.CombatElapsedMs });
                for (var eval = 0; eval < 2; eval++)
                    host.MockFramework.TriggerFrame();

                var isIdle = world.IsPlayerActionLocked || world.CurrentWindow.HasFlag(FightWindow.Untargetable);
                if (!isIdle && !world.IsPlayerDead && world.CombatElapsedMs > 5_000)
                {
                    darksideSamples++;
                    if (world.TryReadGauge(out var gauge) && gauge.DarkKnight is { DarksideRemainingMs: > 0 })
                        darksideActive++;
                }
            }

            var failedActions = world.LastFailureActionId != 0 ? 1 : 0;
            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            int sbSupp = 0, sbTot = 0, edgeSupp = 0, edgeTot = 0;
            foreach (var (at, id) in world.UseLog)
            {
                var supp = InSupport(at);
                if (id == 25757)
                {
                    sbTot++;
                    if (supp) sbSupp++;
                }
                else if (id is 16470 or 16469)
                {
                    edgeTot++;
                    if (supp) edgeSupp++;
                }
            }

            var activeSec = Math.Max(1.0, world.ActiveMs / 1000.0);
            return new ScenarioBenchmarkMetrics(
                RatedPotencyPerSec: world.TotalRatedPotency / activeSec,
                SupportBuffShare: world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0,
                ShadowbringerInSuppRatio: sbTot > 0 ? (double)sbSupp / sbTot : 0,
                EdgeInSuppRatio: edgeTot > 0 ? (double)edgeSupp / edgeTot : 0,
                DarksideUptime: darksideSamples > 0 ? (double)darksideActive / darksideSamples : 1.0,
                FailedActions: failedActions);
        }
        finally
        {
            core.Dispose();
            JobPackCatalog.UnloadFolder(BuiltDarkKnightDir);
            JobPacks.RegisterAll();
        }
    }

    private static void InstallDarkKnightPackageInto(string acrRootDirectory)
    {
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(BuiltDarkKnightDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(BuiltDarkKnightDir, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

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
            DummyId, (uint)DummyId, CombatEntityCategory.Hostile, new Vector3(0, 0, 3f), 0.5f, 0f,
            false, false, null, null, true, true, false, true,
            10_000_000, 10_000_000, 0, 0, PlayerObjectId, IsDummy: true), "Training Dummy");

    private static PartyMemberSnapshot[] BuildParty() =>
    [
        new(1, PlayerObjectId, JobId.DarkKnight, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.Tank },
        new(2, 1002, JobId.WhiteMage, 100, 95_000, 95_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(3, 1003, JobId.Bard, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps },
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
        double ShadowbringerInSuppRatio,
        double EdgeInSuppRatio,
        double DarksideUptime,
        int FailedActions);
}
