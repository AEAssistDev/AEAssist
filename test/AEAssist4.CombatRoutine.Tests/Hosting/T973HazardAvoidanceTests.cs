using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Mechanics;
using AEAssist4.Simulator.Mocks;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Hosting;

/// <summary>
/// T973 一号首领回归：1.3s 短读条 28348 必须按实时读条时间落入危险窗口（不能被 4s 默认值推迟），
/// 求解器判为 Unavoidable 时必须在开启「危险窗口自动冲刺」后真实预约疾跑；关闭设置则不得预约。
/// </summary>
public sealed class T973HazardAvoidanceTests
{
    private const uint TerritoryId = 973u;
    private const ulong BossId = 9001UL;
    private const ulong PlayerId = 9002UL;
    private const ulong HelperId = 9003UL;
    private static readonly Vector3 BossPos = new(266.458f, 501.007f, -175.438f);
    private static readonly Vector3 PlayerPos = new(266.5f, 501.007f, -178f);

    [Fact]
    public void ShortCastNecroticMistStartsHazardWindowAndRequestsSprintWhenAutoSprintEnabled()
    {
        var fake = new FakeCombatRoutine();
        using var rig = new T973Rig(fake, autoSprintEnabled: true);
        rig.Step(0L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        Assert.Equal("d06dead_ends", rig.Host.ActiveDutyKey);

        // 28348：Helper->location 1.3s 读条（游戏上报含 NPC 0.3s 偏置）。
        rig.Step(28_240L, inCombat: true, entities: [Boss(), Helper(28348u, true, 1600L)],
            events: [Cast(28_240L, HelperId, 28348u, PlayerPos)]);

        Span<HazardPrimitive> hazards = stackalloc HazardPrimitive[8];
        var hazardCount = rig.Coordinator.CopyResolvedHazardPrimitives(hazards);
        var hazard = Assert.Single(hazards[..hazardCount].ToArray());
        Assert.InRange(hazard.StartSec, 29.40f, 29.55f);
        Assert.InRange(hazard.EndSec, 29.75f, 29.90f);

        var result = rig.Coordinator.GetSolveStats().LastResult;
        Assert.True(result.NeedsMove);
        Assert.True(result.WantSprint);
        Assert.True(rig.Coordinator.LastTakeoverActive);
        var request = Assert.Single(fake.SprintRequests);
        Assert.Equal("mechanics.hazard_sprint", request.Source);
        Assert.Equal(SprintSchedulePriority.MandatoryHard, request.Priority);
        Assert.Equal(28_240L, request.EarliestMs);
        Assert.True(request.DeadlineMs >= request.EarliestMs);
    }

    [Fact]
    public void AutoSprintDisabledDoesNotRequestSprint()
    {
        var fake = new FakeCombatRoutine();
        using var rig = new T973Rig(fake, autoSprintEnabled: false);
        rig.Step(0L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        rig.Step(28_240L, inCombat: true, entities: [Boss(), Helper(28348u, true, 1600L)],
            events: [Cast(28_240L, HelperId, 28348u, PlayerPos)]);

        Assert.True(rig.Coordinator.GetSolveStats().LastResult.WantSprint);
        Assert.Empty(fake.SprintRequests);
    }

    [Fact]
    public void ShortCastFallbackUsesRuleDurationWhenCasterStateIsUnavailable()
    {
        using var rig = new T973Rig(new FakeCombatRoutine(), autoSprintEnabled: true);
        rig.Step(0L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        rig.Step(28_240L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)],
            events: [Cast(28_240L, HelperId, 28348u, PlayerPos)]);

        Span<HazardPrimitive> hazards = stackalloc HazardPrimitive[8];
        var hazardCount = rig.Coordinator.CopyResolvedHazardPrimitives(hazards);
        var hazard = Assert.Single(hazards[..hazardCount].ToArray());
        Assert.InRange(hazard.StartSec, 29.14f, 29.24f);
        Assert.InRange(hazard.EndSec, 29.49f, 29.59f);
    }

    [Fact]
    public void ExistingTimelineSprintInHardWindowIsNotOverwritten()
    {
        var fake = new FakeCombatRoutine();
        fake.SeedPending(new SprintScheduleRequest(
            EarliestMs: 28_000L,
            PonrMs: 28_000L,
            DeadlineMs: 30_000L,
            Priority: SprintSchedulePriority.MandatoryHard,
            Source: "timeline.test"));
        using var rig = new T973Rig(fake, autoSprintEnabled: true);
        rig.Step(0L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        rig.Step(28_240L, inCombat: true, entities: [Boss(), Helper(28348u, true, 1600L)],
            events: [Cast(28_240L, HelperId, 28348u, PlayerPos)]);

        Assert.True(rig.Coordinator.GetSolveStats().LastResult.WantSprint);
        Assert.Empty(fake.SprintRequests);
        Assert.Equal("timeline.test", fake.PendingScheduledSprint?.Source);
    }

    [Fact]
    public void HazardSprintRequestIsCancelledWhenHazardEnds()
    {
        var fake = new FakeCombatRoutine();
        using var rig = new T973Rig(fake, autoSprintEnabled: true);
        rig.Step(0L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        rig.Step(28_240L, inCombat: true, entities: [Boss(), Helper(28348u, true, 1600L)],
            events: [Cast(28_240L, HelperId, 28348u, PlayerPos)]);
        Assert.Single(fake.SprintRequests);

        rig.Step(30_000L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        Assert.Contains("mechanics.hazard_sprint", fake.CancelSources);
        Assert.Null(fake.PendingScheduledSprint);
    }

    [Fact]
    public void MoreUrgentHazardUpgradesExistingOwnSprintRequest()
    {
        var fake = new FakeCombatRoutine();
        fake.SeedPending(new SprintScheduleRequest(
            EarliestMs: 28_000L,
            PonrMs: 29_500L,
            DeadlineMs: 30_000L,
            Priority: SprintSchedulePriority.MandatoryHard,
            Source: "mechanics.hazard_sprint"));
        using var rig = new T973Rig(fake, autoSprintEnabled: true);
        rig.Step(0L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        rig.Step(28_240L, inCombat: true, entities: [Boss(), Helper(28348u, true, 1600L)],
            events: [Cast(28_240L, HelperId, 28348u, PlayerPos)]);

        var request = Assert.Single(fake.SprintRequests);
        Assert.Equal(28_240L, request.PonrMs);
        Assert.True(request.DeadlineMs < 30_000L);
    }

    [Fact]
    public void WaveOfNauseaDonutIsEmittedAroundBoss()
    {
        using var rig = new T973Rig(new FakeCombatRoutine(), autoSprintEnabled: true);
        rig.Step(0L, inCombat: true, entities: [Boss(), Helper(0u, false, 0L)]);
        rig.Step(50_000L, inCombat: true, entities: [Boss(castActionId: 28347u, isCasting: true, remainingMs: 5800L), Helper(0u, false, 0L)],
            events: [Cast(50_000L, BossId, 28347u)]);

        Span<HazardPrimitive> hazards = stackalloc HazardPrimitive[8];
        var hazardCount = rig.Coordinator.CopyResolvedHazardPrimitives(hazards);
        Assert.Contains(hazards[..hazardCount].ToArray(), h => h.Kind == HazardKind.Donut);
        var donut = hazards[..hazardCount].ToArray().First(h => h.Kind == HazardKind.Donut);
        Assert.Equal(40f, donut.Param1);
        Assert.Equal(6f, donut.Param2);
    }

    private static CombatEvent Cast(long ms, ulong actorId, uint actionId, Vector3? effectPos = null) =>
        new(CombatEventKind.CastStarted, actorId, actionId, ms, SourceOrdinal: 1, SourceSequence: (ulong)ms)
        {
            EffectPositionYalms = effectPos
        };

    private static EntitySnapshot Boss(uint castActionId = 0u, bool isCasting = false, long remainingMs = 0L) => new()
    {
        ObjectId = BossId, DataId = 13508u, Category = CombatEntityCategory.Hostile, PositionYalms = BossPos,
        HitboxRadiusYalms = 6.65f, IsHostile = true, IsDead = false, IsTargetable = true, InCombat = true, IsBoss = true,
        IsCasting = isCasting, CastActionId = castActionId, CastRemainingMs = remainingMs, CastTotalMs = remainingMs > 300 ? remainingMs - 300 : remainingMs
    };

    private static EntitySnapshot Helper(uint castActionId, bool isCasting, long remainingMs) => new()
    {
        ObjectId = HelperId, DataId = 9020u, Category = CombatEntityCategory.Friendly, ObjectKind = EntityObjectKind.BattleNpc,
        PositionYalms = PlayerPos, HitboxRadiusYalms = 0.5f, IsHostile = false, IsDead = false, IsTargetable = false,
        InCombat = true, IsBoss = false, IsCasting = isCasting, CastActionId = castActionId, CastRemainingMs = remainingMs,
        CastTotalMs = remainingMs > 300 ? remainingMs - 300 : remainingMs
    };

    private static string FindDutiesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
            dir = dir.Parent;
        return Path.Combine(Assert.IsType<DirectoryInfo>(dir).FullName, "data", "duties");
    }

    private sealed class T973Rig : IDisposable
    {
        public T973Rig(FakeCombatRoutine combatRoutine, bool autoSprintEnabled)
        {
            Config = new Configuration();
            Config.Mechanics.Enabled = true;
            Config.Mechanics.ControlMovement = true;
            Config.Mechanics.AsyncSolverEnabled = false;
            Config.Mechanics.AutoSprintEnabled = autoSprintEnabled;
            Config.Mechanics.CustomDutiesDirectory = FindDutiesDirectory();
            var clock = new ZeroClock();
            Host = new EncounterHost(Config, computeClock: clock);
            Coordinator = new MechanicsCoordinator(
                Config,
                Host,
                new AutoHazardSensor(data: new MockMemApiData()),
                new MechanicsSolveDispatcher(Config, clock),
                new MechanicsWorldHintsChannel(),
                new MechanicsUnplannedHitTracker(),
                serviceProvider: new FakeServiceProvider(combatRoutine));
        }

        public Configuration Config { get; }
        public EncounterHost Host { get; }
        public MechanicsCoordinator Coordinator { get; }

        public void Step(long sampledAtMs, bool inCombat, EntitySnapshot[] entities, CombatEvent[]? events = null)
        {
            var batch = events is { Length: > 0 }
                ? new CombatEventBatch(sampledAtMs - 16L, sampledAtMs, new EventLoss(EventLossKind.Complete, null), events)
                : default;
            var frame = new CombatFrame
            {
                Header = new CombatFrameHeader { SampledAtMs = sampledAtMs, TerritoryId = TerritoryId, RuntimeSessionId = 1UL },
                Encounter = new EncounterSnapshot { TerritoryId = TerritoryId },
                Player = new PlayerSnapshot
                {
                    ObjectId = PlayerId,
                    PositionYalms = PlayerPos,
                    InCombat = inCombat,
                    Role = JobRole.Tank,
                    IsCasting = false
                },
                Entities = entities,
                Events = batch
            };
            Coordinator.OnCombatFrame(in frame, isCombatPaused: false, isCombatStopped: false);
        }

        public void Dispose() => Coordinator.Dispose();
    }

    private sealed class FakeServiceProvider(object service) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(ICombatRoutineService) ? service : null;
    }

    private sealed class FakeCombatRoutine : ICombatRoutineService
    {
        private SprintScheduleRequest? _pending;

        public List<SprintScheduleRequest> SprintRequests { get; } = [];
        public List<string?> CancelSources { get; } = [];

        public bool IsEnabled { get; set; } = true;
        public bool IsPaused { get; set; }
        public bool IsStopped { get; set; }
        public bool IsAutoMitigationEnabled { get; set; }
        public bool IsAutoPotionEnabled { get; set; }
        public bool IsBurstEnabled { get; set; }
        public bool IsAoeEnabled { get; set; }
        public bool IsAutoInterruptEnabled { get; set; }
        public bool IsProactiveAttackEnabled { get; set; }
        public CombatDutyMode DutyMode { get; set; }
        public CombatRoutineSnapshot Snapshot => null!;

        public SprintScheduleRequest? PendingScheduledSprint => _pending;

        public void SeedPending(SprintScheduleRequest request) => _pending = request;

        public ActionExecutionResult RequestSprint(string source = "ui-sprint") => new(true, ErrorCode.None, null);

        public ActionExecutionResult RequestSprintScheduled(in SprintScheduleRequest request)
        {
            _pending = request;
            SprintRequests.Add(request);
            return new(true, ErrorCode.None, null);
        }

        public bool CancelScheduledSprint(string? source = null)
        {
            CancelSources.Add(source);
            if (_pending is null)
                return false;
            if (source is not null && !string.Equals(_pending.Value.Source, source, StringComparison.Ordinal))
                return false;
            _pending = null;
            return true;
        }

        public bool InvokeNamedCommand(string name, string? invokerKey = null) => false;
    }

    private sealed class ZeroClock : IComputeClock
    {
        public long ElapsedMicroseconds => 0L;
    }
}
