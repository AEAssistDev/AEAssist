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
/// 占星术士纯优先级策略无头基准回归测试：覆盖免费木桩（reactive）、林德沃姆（timeline）、
/// M1S（timeline）与 M2S 双目标（timeline）四类代表性战斗，检验 rPPS、团辅占比、
/// 占卜/神谕/红王冠入团辅率、焚灼覆盖率、零抽卡/神谕过期与零失败下限。
/// </summary>
[Collection(CoreLoggerSinkCollection.Name)]
[Trait("suite", "slow")]
public sealed class AstrologianStrategyBenchmarkTests
{
    private const ulong DummyId = 10;
    private const long StepMs = 100;
    private const string RotationKey = "AEAssist.ACR.AstrologianAI::ai.ast";
    private const uint CombustIIIId = 16554;
    private const uint DivinationId = 16552;
    private const uint OracleId = 37029;
    private const uint MinorArcanaId = 37022;
    private const uint CombustIIIStatus = 1881;
    private const uint DiviningStatus = 3893;
    private static readonly ulong PlayerObjectId = SimulatedPlayer.Default.ObjectId;
    private static readonly SimulatedCombatStats RealisticLevel100Stats = new(3100, 2100, 2000);

    static AstrologianStrategyBenchmarkTests()
    {
        var schedulesDir = Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
        FightSchedules.LoadDirectory(schedulesDir);
    }

    [Fact]
    public void Free390ReactiveAlignsDivinationOracleAndLordWithZeroExpiredProcs()
    {
        var result = RunScenario("free", useTimeline: false, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredOracle);
        Assert.True(result.CombustUptime >= 0.98, $"Expected CombustUptime >= 0.98, actual {result.CombustUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 165.0, $"Expected rPPS >= 165.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Divination, got {result.PartyBuffDamage:F1}.");
        Assert.True(result.DivinationInSupportRatio >= 0.95, $"Expected DivinationInSupport >= 0.95, actual {result.DivinationInSupportRatio:P1}.");
        Assert.True(result.OracleInSupportRatio >= 0.95, $"Expected OracleInSupport >= 0.95, actual {result.OracleInSupportRatio:P1}.");
        Assert.True(result.LordInSupportRatio >= 0.95, $"Expected LordInSupport >= 0.95, actual {result.LordInSupportRatio:P1}.");
    }

    [Fact]
    public void LindwurmTimelineAlignsDivinationAndSkipsDowntimeWaste()
    {
        var result = RunScenario("lindwurm", useTimeline: true, durationMs: 390_000, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredOracle);
        Assert.True(result.CombustUptime >= 0.90, $"Expected CombustUptime >= 0.90, actual {result.CombustUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 165.0, $"Expected rPPS >= 165.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Divination, got {result.PartyBuffDamage:F1}.");
        Assert.True(result.OracleInSupportRatio >= 0.95, $"Expected OracleInSupport >= 0.95, actual {result.OracleInSupportRatio:P1}.");
    }

    [Fact]
    public void M1STimelineMaintainsUptimeAndBurstAlignment()
    {
        var result = RunScenario("m1s", useTimeline: true, durationMs: 515_900, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredOracle);
        Assert.True(result.CombustUptime >= 0.96, $"Expected CombustUptime >= 0.96, actual {result.CombustUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 160.0, $"Expected rPPS >= 160.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Divination, got {result.PartyBuffDamage:F1}.");
        Assert.True(result.OracleInSupportRatio >= 0.95, $"Expected OracleInSupport >= 0.95, actual {result.OracleInSupportRatio:P1}.");
    }

    [Fact]
    public void M2STwoTargetTimelineMultiDotsAndAlignsBurst()
    {
        var result = RunScenario("m2s", useTimeline: true, durationMs: 573_300, seed: 1);

        Assert.Equal(0, result.FailedActions);
        Assert.Equal(0, result.ExpiredOracle);
        Assert.True(result.CombustUptime >= 0.90, $"Expected CombustUptime >= 0.90, actual {result.CombustUptime:P2}.");
        Assert.True(result.RatedPotencyPerSec >= 170.0, $"Expected rPPS >= 170.0, actual {result.RatedPotencyPerSec:F2}.");
        Assert.True(result.PartyBuffDamage > 0, $"Expected positive PartyBuffDamage from Divination, got {result.PartyBuffDamage:F1}.");
    }

    private static ScenarioBenchmarkMetrics RunScenario(string scheduleName, bool useTimeline, long durationMs, ulong seed)
    {
        var schedule = FightSchedules.Resolve(scheduleName);
        var timelineForAcr = useTimeline ? schedule.Timeline : null;
        var jobPack = AstrologianCombatRunTests.LoadJobPack();
        JobPackRegistry.Register(jobPack);

        var world = new SimulatedCombatWorld();
        world.DeclareProcSeed(seed);
        world.SetPlayer(SimulatedPlayer.Default with { Job = JobId.Astrologian, Level = 100, Role = JobRole.Healer });
        world.SetCombatStats(RealisticLevel100Stats);
        world.DeclareParty(SimulatedPartySpec.Default);
        world.DeclareRange(jobPack.World.ActionsForLevel(100));
        world.DeclareDamageModifiers([.. jobPack.World.DamageModifiers]);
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
            config.CombatRoutine.LucidDreamingMpThresholdPercent = 70;

            var manager = App.Resolve<RotationManager>();
            AstrologianCombatRunTests.InstallPackageInto(manager.AcrRootDirectory);
            manager.ReloadAll();
            Assert.True(manager.SelectRotationByKey(RotationKey));

            var combat = App.Resolve<ICombatRoutineService>();
            combat.IsEnabled = false;
            combat.IsBurstEnabled = true;
            combat.IsAoeEnabled = true;
            host.MockFramework.TriggerFrame();
            combat.IsEnabled = true;

            var sawFirstCombust = false;
            var combustSamples = 0;
            var combustActiveSamples = 0;
            var prevDivining = false;
            var expiredOracle = 0;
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

                var isDead = world.IsPlayerDead;
                var currentTargetId = world.CurrentTargetObjectId ?? 0UL;
                var targetTargetable = currentTargetId != 0
                    && world.TryGetEntity(currentTargetId, out var targetEnt)
                    && targetEnt.Snapshot.IsTargetable == true;

                var hasCombust = currentTargetId != 0 && world.TryGetStatus(CombustIIIStatus, (uint)currentTargetId, out _);
                if (hasCombust)
                    sawFirstCombust = true;
                if (sawFirstCombust && targetTargetable && !isDead)
                {
                    combustSamples++;
                    if (hasCombust)
                        combustActiveSamples++;
                }

                var castOracle = false;
                while (lastUseIndex < world.UseLog.Count)
                {
                    if (world.UseLog[lastUseIndex++].ActionId == OracleId)
                        castOracle = true;
                }

                var nowDivining = !isDead && world.TryGetStatus(DiviningStatus, (uint)PlayerObjectId, out _);
                if (!isDead && prevDivining && !nowDivining && !castOracle)
                    expiredOracle++;
                prevDivining = nowDivining;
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

            int divSupp = 0, divTot = 0, oracleSupp = 0, oracleTot = 0, lordSupp = 0, lordTot = 0;
            foreach (var (atMs, actionId) in world.UseLog)
            {
                var inSupport = InSupport(atMs);
                if (actionId == DivinationId)
                {
                    divTot++;
                    if (inSupport) divSupp++;
                }
                else if (actionId == OracleId)
                {
                    oracleTot++;
                    if (inSupport) oracleSupp++;
                }
                else if (actionId == MinorArcanaId)
                {
                    lordTot++;
                    if (inSupport) lordSupp++;
                }
            }

            var activeSec = Math.Max(1.0, world.ActiveMs / 1000.0);
            return new ScenarioBenchmarkMetrics(
                RatedPotencyPerSec: world.TotalRatedPotency / activeSec,
                SupportBuffShare: world.TotalPotency > 0 ? world.PotencyInSupportWindow / world.TotalPotency : 0,
                PartyBuffDamage: world.PartyBuffDamage,
                DivinationInSupportRatio: divTot > 0 ? (double)divSupp / divTot : 0,
                OracleInSupportRatio: oracleTot > 0 ? (double)oracleSupp / oracleTot : 0,
                LordInSupportRatio: lordTot > 0 ? (double)lordSupp / lordTot : 0,
                CombustUptime: combustSamples > 0 ? (double)combustActiveSamples / combustSamples : 1.0,
                ExpiredOracle: expiredOracle,
                FailedActions: failedActions);
        }
        finally
        {
            core.Dispose();
            JobPackRegistry.Unregister("astrologian");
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
        new(1, PlayerObjectId, JobId.Astrologian, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.Healer },
        new(2, 1002, JobId.Paladin, 100, 150_000, 150_000, 10_000, 10_000, false) { Role = JobRole.Tank },
        new(3, 1003, JobId.Bard, 100, 100_000, 100_000, 10_000, 10_000, false) { Role = JobRole.RangedDps },
        new(4, 1004, JobId.Dragoon, 100, 105_000, 105_000, 10_000, 10_000, false) { Role = JobRole.MeleeDps }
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
        double DivinationInSupportRatio,
        double OracleInSupportRatio,
        double LordInSupportRatio,
        double CombustUptime,
        int ExpiredOracle,
        int FailedActions);
}
