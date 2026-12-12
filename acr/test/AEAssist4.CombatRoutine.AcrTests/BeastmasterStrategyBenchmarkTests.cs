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
/// 驯兽师（Lv 50 限定职业）纯优先级策略无头基准回归测试：覆盖木桩（free）、林德沃姆（lindwurm）、
/// M1S（m1s）与 M2S 双目标（m2s）四类战斗场景，检验 rPPS、团辅占比、兽心协作链占比、兽笛陪伴率及零失败动作下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class BeastmasterStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string PackageFolder = "BeastmasterAI";
    private const string RotationKey = "AEAssist.ACR.BeastmasterAI::ai.bst";
    private const uint MountainBusterId = 44884;
    private const uint ColdWindId = 44887;
    private const uint SpinningAxeId = 44888;
    private const uint GaleAxeId = 44889;
    private const uint SignatureMoveId = 47093;

    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel50Stats = new(900, 700, 700);

    static BeastmasterStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveSustainsAffinityChainAndZeroFailedActions()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.FamiliarUptime >= 0.95, $"Expected FamiliarUptime >= 0.95, actual {result.FamiliarUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 100.0, $"Expected rPPS >= 100.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.10, $"Expected SupportBuffShare >= 0.10, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.AxisAndSignatureCount >= 30, $"Expected AxisAndSignatureCount >= 30, actual {result.AxisAndSignatureCount}.");
    }

    [Fact]
    public void LindwurmTimelineMaintainsFamiliarAndZeroFailedActions()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.FamiliarUptime >= 0.95, $"Expected FamiliarUptime >= 0.95, actual {result.FamiliarUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 100.0, $"Expected rPPS >= 100.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.10, $"Expected SupportBuffShare >= 0.10, actual {result.SupportBuffShare:P2}.");
    }

    [Fact]
    public void M1STimelineMaintainsFamiliarAndZeroFailedActions()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.FamiliarUptime >= 0.95, $"Expected FamiliarUptime >= 0.95, actual {result.FamiliarUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 100.0, $"Expected rPPS >= 100.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.10, $"Expected SupportBuffShare >= 0.10, actual {result.SupportBuffShare:P2}.");
    }

    [Fact]
    public void M2STwoTargetTimelinePreservesBaselineContribution()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.True(result.FamiliarUptime >= 0.90, $"Expected FamiliarUptime >= 0.90, actual {result.FamiliarUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 35.0, $"Expected rPPS >= 35.0, actual {result.RatedPotencyPerSec:F2}.");
    }

    private static string PackageSourceDir =>
        Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", PackageFolder);

    private static void InstallBeastmasterPackage(string acrRootDirectory)
    {
        var destination = Path.Combine(acrRootDirectory, PackageFolder);
        Directory.CreateDirectory(destination);
        foreach (var source in Directory.EnumerateFiles(PackageSourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(PackageSourceDir, source);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
        }
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var registered = JobPackCatalog.RegisterFolder(PackageSourceDir, msg => throw new InvalidOperationException(msg));
        Assert.True(registered > 0, $"Failed to register Beastmaster JobPack from {PackageSourceDir}");

        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;

        var jobPack = JobPackRegistry.For(JobId.Beastmaster)
            ?? throw new InvalidOperationException("Beastmaster JobPack is not registered.");

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Beastmaster, Level = 50, Role = JobRole.MeleeDps });
        world.SetCombatStats(RealisticLevel50Stats);
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobPack.World.ActionsForLevel(50));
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
            InstallBeastmasterPackage(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;

            var familiarSamples = 0;
            var familiarActive = 0;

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
                if (!isIdle && !world.IsPlayerDead && world.CombatElapsedMs > 3_000)
                {
                    familiarSamples++;
                    if (world.TryReadCustomGaugeField(2, out var activeHorn) && activeHorn > 0)
                        familiarActive++;
                }
            }

            var failedActions = world.LastFailureActionId != 0 ? 1 : 0;
            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            var axisAndSigCount = 0;
            foreach (var (_, id) in world.UseLog)
            {
                if (id is MountainBusterId or ColdWindId or SpinningAxeId or GaleAxeId or SignatureMoveId)
                    axisAndSigCount++;
            }

            var activeSec = Math.Max(1.0, world.ActiveMs / 1000.0);
            return new ScenarioBenchmarkMetrics(
                RatedPotencyPerSec: world.TotalRatedPotency / activeSec,
                SupportBuffShare: world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0,
                FamiliarUptime: familiarSamples > 0 ? (double)familiarActive / familiarSamples : 1.0,
                AxisAndSignatureCount: axisAndSigCount,
                FailedActions: failedActions);
        }
        finally
        {
            core.Dispose();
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
            DummyId, (uint)DummyId, CombatEntityCategory.Hostile, new Vector3(0, 0, 2.5f), 0.5f, 0f,
            false, false, null, null, true, true, false, true,
            10_000_000, 10_000_000, 0, 0, PlayerObjectId, IsDummy: true), "Training Dummy");

    private static PartyMemberSnapshot[] BuildParty() =>
    [
        new(1, PlayerObjectId, JobId.Beastmaster, 50, 15_000, 15_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps },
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
        double FamiliarUptime,
        int AxisAndSignatureCount,
        int FailedActions);
}
