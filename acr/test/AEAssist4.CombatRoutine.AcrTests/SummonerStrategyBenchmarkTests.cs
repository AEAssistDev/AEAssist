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
/// 召唤师纯优先级策略无头基准回归测试：覆盖免费木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline）四类代表性战斗，检验 rPPS、团辅占比、
/// 亚灵神平均 GCD、以太超流与毁绝/奥义零浪费下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class SummonerStrategyBenchmarkTests(ITestOutputHelper output)
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string RotationKey = "AEAssist.ACR.SummonerAI::ai.smn";
    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    static SummonerStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveAchievesHighRPpsAndSixGcdDemiWindows()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);
        output.WriteLine($"free-390: rPPS={result.RatedPotencyPerSec:F2}, Support={result.SupportBuffShare:P2}, DemiAvgGcds={result.DemiAvgGcds:F2}, Expired={result.ExpiredProcs}, Failed={result.FailedActions}");

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 350.0, $"Expected rPPS >= 350.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.22, $"Expected SupportBuffShare >= 0.22, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.DemiAvgGcds >= 5.8, $"Expected DemiAvgGcds >= 5.8, actual {result.DemiAvgGcds:F2}.");
    }

    [Fact]
    public void LindwurmTimelineMaintainsHighRPpsAndZeroProcWaste()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);
        output.WriteLine($"lindwurm: rPPS={result.RatedPotencyPerSec:F2}, Support={result.SupportBuffShare:P2}, DemiAvgGcds={result.DemiAvgGcds:F2}, Expired={result.ExpiredProcs}, Failed={result.FailedActions}");

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 360.0, $"Expected rPPS >= 360.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.26, $"Expected SupportBuffShare >= 0.26, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.DemiAvgGcds >= 5.8, $"Expected DemiAvgGcds >= 5.8, actual {result.DemiAvgGcds:F2}.");
    }

    [Fact]
    public void M1STimelineAlignsSearingLightAndDemiWindows()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);
        output.WriteLine($"m1s: rPPS={result.RatedPotencyPerSec:F2}, Support={result.SupportBuffShare:P2}, DemiAvgGcds={result.DemiAvgGcds:F2}, Expired={result.ExpiredProcs}, Failed={result.FailedActions}");

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 350.0, $"Expected rPPS >= 350.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.SupportBuffShare >= 0.26, $"Expected SupportBuffShare >= 0.26, actual {result.SupportBuffShare:P2}.");
        Assert.True(result.DemiAvgGcds >= 5.8, $"Expected DemiAvgGcds >= 5.8, actual {result.DemiAvgGcds:F2}.");
    }

    [Fact]
    public void M2STwoTargetTimelineSustainsCleaveAndCleanWindows()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);
        output.WriteLine($"m2s: rPPS={result.RatedPotencyPerSec:F2}, Support={result.SupportBuffShare:P2}, DemiAvgGcds={result.DemiAvgGcds:F2}, Expired={result.ExpiredProcs}, Failed={result.FailedActions}");

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredProcs);
        Assert.True(result.RatedPotencyPerSec >= 325.0, $"Expected rPPS >= 325.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.DemiAvgGcds >= 5.8, $"Expected DemiAvgGcds >= 5.8, actual {result.DemiAvgGcds:F2}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        JobPacks.RegisterAll();
        var jobPack = SummonerCombatRunTests.EnsureSummonerJobPackRegistered();
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Summoner, Level = 100, Role = JobRole.MagicDps });
        world.SetCombatStats(RealisticLevel100Stats);
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobPack.World.ActionsForLevel(100));
        world.DeclareGaugeRules([.. jobPack.World.GaugeRules]);
        world.DeclareDamageModifiers([.. jobPack.World.DamageModifiers]);
        world.DeclareRateModifiers([.. jobPack.World.RateModifiers]);
        world.DeclarePotencyScalings([.. jobPack.World.PotencyScalings]);
        world.DeclareLinearPotencyScalings([.. jobPack.World.LinearPotencyScalings]);
        world.DeclareHitScalings([.. jobPack.World.HitScalings]);
        world.SetGauge(new JobGaugePayload
        {
            Kind = JobGaugeKind.Summoner,
            SchemaVersion = 1,
            Summoner = new SummonerGauge(
                0, 0, 0, 0, false,
                SummonerPet.Carbuncle, SummonerPetGlam.Carbuncle,
                SummonerAttunement.None,
                IsBahamutReady: true, IsPhoenixReady: false,
                IsIfritReady: false, IsTitanReady: false, IsGarudaReady: false,
                IsIfritAttuned: false, IsTitanAttuned: false, IsGarudaAttuned: false)
        });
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
            SummonerCombatRunTests.InstallSummonerPackage(manager.AcrRootDirectory);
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
            var prevFurtherRuin = false;
            var prevSearingFlash = false;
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

                var nowFurtherRuin = !isDead && world.TryGetStatus(2701, (uint)PlayerObjectId, out _);
                var nowSearingFlash = !isDead && world.TryGetStatus(3873, (uint)PlayerObjectId, out _);
                if (!isDead)
                {
                    if (prevFurtherRuin && !nowFurtherRuin && !castInStep.Contains(7426)) expiredProcs++;
                    if (prevSearingFlash && !nowSearingFlash && !castInStep.Contains(36991)) expiredProcs++;
                }

                prevFurtherRuin = nowFurtherRuin;
                prevSearingFlash = nowSearingFlash;
            }

            foreach (var attempt in combat.Snapshot.Attempts)
            {
                if (attempt.State is ActionAttemptState.Rejected or ActionAttemptState.TimedOut)
                    failedActions++;
            }

            var effectiveActiveMs = Math.Max(1L, activeMs);
            var rPps = world.TotalRatedPotency / (effectiveActiveMs / 1000.0);
            var supportShare = world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0;

            var demiStarts = new List<long>();
            foreach (var (at, id) in world.UseLog)
            {
                if (id is 36992 or 7427 or 25831)
                    demiStarts.Add(at);
            }

            var demiGcds = new List<int>(demiStarts.Count);
            foreach (var st in demiStarts)
            {
                var cnt = 0;
                foreach (var (at, id) in world.UseLog)
                {
                    if (at > st && at <= st + 16_000 && id is 36994 or 36995 or 25820 or 25821 or 16514 or 16515)
                        cnt++;
                }

                demiGcds.Add(cnt);
            }

            return new ScenarioBenchmarkMetrics(
                rPps,
                supportShare,
                demiGcds.Count > 0 ? demiGcds.Average() : 0,
                expiredProcs,
                failedActions);
        }
        finally
        {
            core.Dispose();
            JobPacks.RegisterAll();
            SummonerCombatRunTests.EnsureSummonerJobPackRegistered();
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
        new(1, PlayerObjectId, JobId.Summoner, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.MagicDps },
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
        double DemiAvgGcds,
        int ExpiredProcs,
        int FailedActions);
}
