using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Tests.Framework;
using AEAssist4.Config;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Jobs;
using AEAssist4.Mechanics;
using AEAssist4.Movement;
using AEAssist4.Simulator.Mocks;
using Xunit;
using MechanicsIComputeClock = AEAssist4.Mechanics.IComputeClock;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// 动态地形三层方案 Wave 2 宿主运行时端到端集成测试：
/// 覆盖无界场地零脚本防跳崖、有限场地破洞硬否决与孤岛连通性、地块恢复、稳态零射线与预算限流、
/// <c>trust.terrain.diff</c> 差分日志、<c>trust.arena_mismatch</c> 告警与 Debug RPC <c>mechanics.dynamicFloor</c> 投影。
/// </summary>
[Collection(CombatLogCollection.Name)]
public sealed class DynamicTerrainIntegrationTests : IDisposable
{
    private const ulong LocalPlayerId = 268637223UL;
    private const ulong BossId = 1073778247UL;
    private const uint TestTerritoryId = 1314u;

    private readonly string _tempDir;

    public DynamicTerrainIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ae4-dynamic-terrain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        CombatLog.ClearCurrent();
    }

    public void Dispose()
    {
        CombatLog.ClearCurrent();
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class TestClock : IClock, MechanicsIComputeClock
    {
        public long ElapsedMs { get; set; } = 1_000L;
        public long ElapsedMicroseconds
        {
            get => ElapsedMs * 1_000L;
            set => ElapsedMs = value / 1_000L;
        }
        public DateTimeOffset UtcNow => new(2026, 12, 25, 9, 30, 0, TimeSpan.Zero);
    }

    private sealed class NoopMovement : IMemApiMovement
    {
        public bool IsOverrideActive => false;
        public Vector3? DesiredDirection => null;
        public Vector3? DesiredDestination => null;
        public void MoveInDirection(Vector3 worldDirection) { }
        public void MoveTowards(Vector3 worldDestination, float arrivalToleranceYalms = 0.3f) { }
        public void SetFacing(float radians) { }
        public void Stop() { }
        public bool TryJump() => false;
        public float? GetMovementSpeed() => 6.0f;
        public bool IsManualMovementActive() => false;
    }

    private sealed class NoopNavigation : IMemApiNavigation
    {
        public bool IsAvailable => false;
        public long SessionEpoch => 0;
        public bool IsGroundReady => false;
        public bool QueryGroundContains(Vector3 point, float halfExtentY = 2.0f) => false;
        public Vector3? QueryGroundNearestPoint(Vector3 point, Vector3 halfExtents) => null;
        public bool QueryGroundIsConnected(Vector3 from, Vector3 to) => false;
        public bool QueryGroundHasLineOfSight(Vector3 from, Vector3 to) => false;
        public ulong PlanCreate(Vector3 from, Vector3 to, NavigationMoveMode mode = NavigationMoveMode.Ground, float tolerance = 0.25f) => 0;
        public bool PlanCancel(ulong planId) => false;
        public NavigationPlanInfo? PlanGetInfo(ulong planId) => null;
        public void PlanRelease(ulong planId) { }
    }

    private sealed class TestRig : IDisposable
    {
        public Configuration Config { get; }
        public TestClock Clock { get; } = new();
        public MockMemApiCollision Collision { get; } = new() { IsAvailable = true };
        public DynamicFloorGrid Grid { get; } = new();
        public DynamicFloorSampler Sampler { get; }
        public ArenaPhysicsValidator Validator { get; } = new();
        public EncounterHost EncounterHost { get; }
        public AutoHazardSensor HazardSensor { get; }
        public EncounterPerceptionPipeline Perception { get; }
        public MechanicsSolveDispatcher Dispatcher { get; }
        public MovementArbiter Arbiter { get; }
        public MechanicsCoordinator Coordinator { get; }

        public TestRig(bool enableAsync = false)
        {
            Config = new Configuration();
            Config.Mechanics.Enabled = true;
            Config.Mechanics.ControlMovement = true;
            Config.Mechanics.AsyncSolverEnabled = enableAsync;
            Config.Mechanics.Radar.Enabled = true;
            Config.Mechanics.AutoApproachTargetInCombat = false;

            var resolver = new PartyPositionResolver();
            EncounterHost = new EncounterHost(Config, resolver, computeClock: Clock);
            HazardSensor = new AutoHazardSensor(new MockMemApiData());
            Sampler = new DynamicFloorSampler(Collision, Grid, Clock);
            var hintsChannel = new MechanicsWorldHintsChannel();
            var unplannedHits = new MechanicsUnplannedHitTracker();
            Arbiter = new MovementArbiter(new NoopMovement(), new NoopNavigation());
            Perception = new EncounterPerceptionPipeline(
                Config,
                EncounterHost,
                HazardSensor,
                hintsChannel,
                movementArbiter: Arbiter,
                dynamicFloorSampler: Sampler,
                arenaPhysicsValidator: Validator);
            Dispatcher = new MechanicsSolveDispatcher(Config, Clock);
            Coordinator = new MechanicsCoordinator(
                Config,
                EncounterHost,
                HazardSensor,
                Dispatcher,
                hintsChannel,
                unplannedHits,
                movementArbiter: Arbiter,
                perceptionPipeline: Perception);
        }

        public void Dispose()
        {
            Coordinator.Dispose();
            Dispatcher.Dispose();
        }
    }

    private static CombatFrame BuildFrame(
        long nowMs,
        Vector3 playerPos,
        bool inCombat = true,
        EntitySnapshot[]? entities = null,
        CombatEvent[]? events = null,
        uint territoryId = TestTerritoryId,
        ulong sessionId = 1UL)
    {
        var player = new PlayerSnapshot(
            LocalPlayerId,
            JobId.BlackMage,
            100,
            playerPos,
            0f,
            50_000u,
            100_000u,
            10_000u,
            10_000u,
            IsMoving: false,
            IsCasting: false,
            IsDead: false,
            InCombat: inCombat);

        var party = new[]
        {
            new PartyMemberSnapshot(
                Slot: 1,
                ObjectId: LocalPlayerId,
                JobId: JobId.BlackMage,
                Level: 100,
                CurrentHp: 50_000u,
                MaxHp: 100_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsDead: false)
            {
                Role = JobRole.MagicDps,
                PositionYalms = playerPos,
                FacingRadians = 0f,
                ResolvedPartyPosition = PartyPosition.D4
            }
        };

        var ents = entities ?? [];
        var evs = events ?? [];

        return new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, territoryId, sessionId),
            Player = player,
            Party = party,
            Entities = ents,
            Events = new CombatEventBatch(nowMs - 16L, nowMs, new EventLoss(EventLossKind.Complete, null), evs)
        };
    }

    private static EntitySnapshot BuildBoss(Vector3 pos, uint castActionId = 0u, long castRemainingMs = 0L) =>
        new()
        {
            ObjectId = BossId,
            DataId = 19001u,
            Category = CombatEntityCategory.Hostile,
            PositionYalms = pos,
            FacingRadians = 0f,
            HitboxRadiusYalms = 3.0f,
            CurrentHp = 100_000u,
            MaxHp = 100_000u,
            IsDead = false,
            IsHostile = true,
            IsTargetable = true,
            IsBoss = true,
            InCombat = true,
            IsCasting = castActionId != 0u,
            CastActionId = castActionId == 0u ? null : castActionId,
            CastRemainingMs = castActionId == 0u ? null : castRemainingMs
        };

    private string BeginFight(TestClock clock)
    {
        var session = new CombatLogSession(_tempDir, "1.0.0-test", clock);
        CombatLog.SetCurrent(session);
        var info = new CombatLogStartInfo(
            TerritoryId: TestTerritoryId,
            ContentId: 1064u,
            DutyName: "TerrainTest",
            JobId: "BlackMage",
            JobCode: "BLM",
            RotationKey: "ai.blm",
            RotationName: "BlackMageAI",
            RuntimeSessionId: 1L,
            Trigger: CombatStartTrigger.InCombat,
            EncounterTimeline: null,
            JobTimeline: null,
            VerboseLog: false,
            CoreVersion: "1.0.0-test",
            StartedAtMonoMs: clock.ElapsedMs);
        session.BeginFight(in info);
        return session.ActiveFilePath!;
    }

    private static List<JsonElement> ReadRecords(string path)
    {
        var list = new List<JsonElement>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            using var doc = JsonDocument.Parse(line);
            list.Add(doc.RootElement.Clone());
        }
        return list;
    }

    [Fact]
    public void UnboundedArena_WithoutScript_DiscoversCliffAndPreventsFallingOff()
    {
        using var rig = new TestRig();
        var platform = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 10f, halfLengthYalms: 10f, playerEdgeInsetYalms: 0f);
        rig.Collision.SetArenaFloor(platform, floorY: 0f);

        // 在无界场地中连续推进，直到 BFS 洪水填充完成整块 20×20 平台扫描。
        var boss = BuildBoss(new Vector3(0f, 0f, -6f));
        for (var i = 0; i < 12; i++)
        {
            rig.Clock.ElapsedMs = 1_000L + (i * 50L);
            var frame = BuildFrame(rig.Clock.ElapsedMs, new Vector3(0f, 0f, 0f), entities: [boss]);
            rig.Coordinator.OnCombatFrame(in frame, false, false);
            if (rig.Grid.HasCompletedInitialScan)
                break;
        }

        Assert.True(rig.Grid.HasData);
        Assert.True(rig.Grid.HasCompletedInitialScan);
        Assert.True(rig.Grid.WalkableCellCount > 150);
        Assert.True(rig.Grid.BlockedCellCount > 30);

        // 在玩家附近放置一个大圆形 AoE（半径 6y），验证求解落点仍在真实物理平台内，不掉崖。
        var nowSec = (rig.Clock.ElapsedMs + 50L) / 1000f;
        var domain = new WalkableDomain(ArenaBounds.CreateUnbounded(), null, rig.Grid);
        var hazard = HazardPrimitive.CreateCircle(new Vector2(2f, 2f), 6.0f, nowSec, nowSec + 4.0f, id: 1u);
        var playerState = new SolverPlayerState
        {
            Position = new Vector2(0f, 0f),
            MoveSpeedYalmsPerSec = 6.0f
        };
        var goalNone = GoalSpec.None();
        var res = rig.Dispatcher.SolveFrame(
            in domain,
            [hazard],
            in goalNone,
            in playerState,
            nowSec);

        Assert.True(res.NeedsMove);
        Assert.True(platform.ContainsRawPoint(res.TargetPoint), $"Target {res.TargetPoint} fell off 20x20 platform!");
        Assert.True(rig.Grid.ContainsReachableWalkable(res.TargetPoint, isArenaUnbounded: true));
    }

    [Fact]
    public void BoundedArena_MidRiftCutout_HardRejectsHoleAndTracksDisconnectedIsland()
    {
        using var rig = new TestRig();
        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 20f, halfLengthYalms: 20f);
        rig.Collision.SetArenaFloor(arena, floorY: 0f);

        var boss = BuildBoss(new Vector3(0f, 0f, -10f));

        // 初始无洞完整扫描。
        for (var i = 0; i < 16; i++)
        {
            rig.Clock.ElapsedMs = 1_000L + (i * 50L);
            var frame = BuildFrame(rig.Clock.ElapsedMs, new Vector3(-8f, 0f, 0f), entities: [boss]);
            rig.Sampler.UpdateFrame(in frame, in arena, new Vector3(-8f, 0f, 0f), rig.Clock.ElapsedMs / 1000f, "test_duty", "p1", false, false);
            if (rig.Grid.HasCompletedInitialScan)
                break;
        }
        Assert.True(rig.Grid.HasCompletedInitialScan);
        Assert.Equal(0, rig.Grid.DisconnectedWalkableCellCount);

        // 中部挖穿一条 5y 宽（半宽 2.5y）纵贯全场的裂谷，触发 MapEffect 重采样。
        rig.Collision.AddHoleRect(Vector2.Zero, halfW: 2.5f, halfH: 21f);
        var mapEv = new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00080004u, rig.Clock.ElapsedMs + 50L, 0, 100UL, AuxiliaryValue: 1u);
        for (var i = 0; i < 20; i++)
        {
            rig.Clock.ElapsedMs += 50L;
            var frame = BuildFrame(rig.Clock.ElapsedMs, new Vector3(-8f, 0f, 0f), entities: [boss], events: i == 0 ? [mapEv] : null);
            rig.Sampler.UpdateFrame(in frame, in arena, new Vector3(-8f, 0f, 0f), rig.Clock.ElapsedMs / 1000f, "test_duty", "p1", false, false);
            if (i > 2 && rig.Grid.HasCompletedInitialScan && rig.Sampler.LastFrameStats.RaysIssued == 0)
                break;
        }

        Assert.True(rig.Grid.BlockedCellCount > 40);
        Assert.True(rig.Grid.DisconnectedWalkableCellCount > 40);

        // 验证裂谷中心被硬否决，对岸被标为 DisconnectedIsland。
        Assert.Equal(DynamicFloorCellState.Blocked, rig.Grid.GetCellState(Vector2.Zero));
        Assert.Equal(FloorReachability.DisconnectedIsland, rig.Grid.GetReachability(new Vector2(8f, 0f)));
        Assert.Equal(FloorReachability.Reachable, rig.Grid.GetReachability(new Vector2(-8f, 0f)));

        // 在左侧玩家身边放危险圆，求解目标必须留在左侧可达岛上且避开裂谷。
        var nowSec = rig.Clock.ElapsedMs / 1000f;
        var domain = new WalkableDomain(arena, null, rig.Grid);
        var hazard = HazardPrimitive.CreateCircle(new Vector2(-8f, 0f), 4.0f, nowSec, nowSec + 4.0f, id: 2u);
        var goal = GoalSpec.CreatePointAnchor(new Vector2(8f, 0f), deadbandYalms: 1.0f);
        var playerState = new SolverPlayerState { Position = new Vector2(-8f, 0f), MoveSpeedYalmsPerSec = 6.0f };
        var res = rig.Dispatcher.SolveFrame(in domain, [hazard], in goal, in playerState, nowSec);

        Assert.True(res.NeedsMove);
        Assert.True(res.TargetPoint.X < -2.5f, $"Target {res.TargetPoint} crossed impassable mid rift!");
        Assert.True(rig.Grid.ContainsReachableWalkable(res.TargetPoint, isArenaUnbounded: false));
    }

    [Fact]
    public void BoundedArena_RestoredFloor_ClearsBlockAfterMapEffectAndDelay()
    {
        using var rig = new TestRig();
        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 15f, halfLengthYalms: 15f);
        rig.Collision.SetArenaFloor(arena, floorY: 0f);
        rig.Collision.AddHoleRect(new Vector2(0f, 0f), halfW: 3.0f, halfH: 3.0f);

        var playerPos = new Vector3(-8f, 0f, 0f);
        for (var i = 0; i < 16; i++)
        {
            rig.Clock.ElapsedMs = 1_000L + (i * 50L);
            var frame = BuildFrame(rig.Clock.ElapsedMs, playerPos);
            rig.Sampler.UpdateFrame(in frame, in arena, playerPos, rig.Clock.ElapsedMs / 1000f, "test_duty", "p1", false, false);
            if (rig.Grid.HasCompletedInitialScan)
                break;
        }
        Assert.Equal(DynamicFloorCellState.Blocked, rig.Grid.GetCellState(Vector2.Zero));

        // 恢复地块并发送恢复 MapEffect，推进超过 0.25s 以包含二次校验波次。
        rig.Collision.ClearHoles();
        var restoreEv = new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00100008u, rig.Clock.ElapsedMs + 50L, 0, 200UL, AuxiliaryValue: 2u);
        for (var i = 0; i < 20; i++)
        {
            rig.Clock.ElapsedMs += 50L;
            var frame = BuildFrame(rig.Clock.ElapsedMs, playerPos, events: i == 0 ? [restoreEv] : null);
            rig.Sampler.UpdateFrame(in frame, in arena, playerPos, rig.Clock.ElapsedMs / 1000f, "test_duty", "p1", false, false);
        }

        Assert.Equal(DynamicFloorCellState.Walkable, rig.Grid.GetCellState(Vector2.Zero));
        Assert.True(rig.Grid.ContainsReachableWalkable(Vector2.Zero, isArenaUnbounded: false));
    }

    [Fact]
    public void SteadyState_IssuesZeroRays_AndPerFrameBudgetIsEnforced()
    {
        using var rig = new TestRig();
        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 20f, halfLengthYalms: 20f);
        rig.Collision.SetArenaFloor(arena, floorY: 0f);

        var playerPos = new Vector3(0f, 0f, 0f);
        var maxRaysSeen = 0;
        for (var i = 0; i < 24; i++)
        {
            rig.Clock.ElapsedMs = 1_000L + (i * 16L);
            var frame = BuildFrame(rig.Clock.ElapsedMs, playerPos);
            rig.Sampler.UpdateFrame(in frame, in arena, playerPos, rig.Clock.ElapsedMs / 1000f, "test_duty", "p1", false, false);
            var issued = rig.Sampler.LastFrameStats.RaysIssued;
            Assert.InRange(issued, 0, DynamicFloorSampler.DefaultMaxRaysPerFrame);
            if (issued > maxRaysSeen)
                maxRaysSeen = issued;
            if (rig.Grid.HasCompletedInitialScan)
                break;
        }

        Assert.True(maxRaysSeen > 0);
        Assert.True(rig.Grid.HasCompletedInitialScan);

        // 稳态连续 30 帧无事件，射线增量必须严格为 0。
        var raysBefore = rig.Collision.RaycastCount;
        for (var i = 0; i < 30; i++)
        {
            rig.Clock.ElapsedMs += 50L;
            var frame = BuildFrame(rig.Clock.ElapsedMs, playerPos);
            rig.Sampler.UpdateFrame(in frame, in arena, playerPos, rig.Clock.ElapsedMs / 1000f, "test_duty", "p1", false, false);
            Assert.Equal(0, rig.Sampler.LastFrameStats.RaysIssued);
        }
        Assert.Equal(raysBefore, rig.Collision.RaycastCount);
    }

    [Fact]
    public void MapEffect_EmitsTrustTerrainDiffJsonlWithRequiredFields()
    {
        using var rig = new TestRig();
        var logPath = BeginFight(rig.Clock);
        var session = CombatLog.Current!;

        var arena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 12f, halfLengthYalms: 12f);
        rig.Collision.SetArenaFloor(arena, floorY: 0f);
        var playerPos = new Vector3(-6f, 0f, 0f);

        for (var i = 0; i < 16; i++)
        {
            rig.Clock.ElapsedMs += 50L;
            var frame = BuildFrame(rig.Clock.ElapsedMs, playerPos);
            rig.Sampler.UpdateFrame(in frame, in arena, playerPos, rig.Clock.ElapsedMs / 1000f, "test_duty", "p2", false, false);
            if (rig.Grid.HasCompletedInitialScan)
                break;
        }

        rig.Collision.AddHoleRect(new Vector2(2f, 0f), halfW: 2.5f, halfH: 2.5f);
        var mapEv = new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00200002u, rig.Clock.ElapsedMs + 50L, 0, 300UL, AuxiliaryValue: 5u);
        for (var i = 0; i < 16; i++)
        {
            rig.Clock.ElapsedMs += 50L;
            var frame = BuildFrame(rig.Clock.ElapsedMs, playerPos, events: i == 0 ? [mapEv] : null);
            rig.Sampler.UpdateFrame(in frame, in arena, playerPos, rig.Clock.ElapsedMs / 1000f, "test_duty", "p2", false, false);
        }

        session.EndFight(CombatEndReason.CombatEnded);
        var records = ReadRecords(logPath);
        var diffEvents = records.Where(r => r.TryGetProperty("ev", out var ev) && ev.GetString() == "trust.terrain.diff").ToList();
        Assert.NotEmpty(diffEvents);

        var data = diffEvents[0].GetProperty("d");
        Assert.Equal("test_duty", data.GetProperty("dutyKey").GetString());
        Assert.Equal("p2", data.GetProperty("stageId").GetString());
        Assert.True(data.GetProperty("disappearedCells").GetInt32() > 0);
        Assert.Equal(JsonValueKind.Array, data.GetProperty("mapEffects").ValueKind);
        Assert.Equal(5, data.GetProperty("mapEffects")[0].GetProperty("index").GetInt32());
        Assert.Equal(2, data.GetProperty("mapEffects")[0].GetProperty("s1").GetInt32());
        Assert.Equal(0x20, data.GetProperty("mapEffects")[0].GetProperty("s2").GetInt32());
        Assert.Equal(JsonValueKind.Object, data.GetProperty("disappearedAabb").ValueKind);
        Assert.True(data.GetProperty("reachableCells").GetInt32() > 0);
        Assert.True(data.TryGetProperty("restoredCells", out _));
        Assert.True(data.TryGetProperty("disconnectedCells", out _));
    }

    [Fact]
    public void ArenaPhysicsValidator_LogsMismatchAfterThreshold_AndDebugRpcExposesDynamicFloor()
    {
        using var rig = new TestRig();
        var logPath = BeginFight(rig.Clock);
        var session = CombatLog.Current!;

        // 1. 构造实心物理大平台 + 脚本窄场地，验证 script_outside_but_floor_solid (> 1.5s)。
        var physical = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 20f, halfLengthYalms: 20f);
        rig.Collision.SetArenaFloor(physical, floorY: 0f);
        rig.Grid.SetAnchorCenteredAt(Vector2.Zero, 0f);
        for (var gz = 0; gz < DynamicFloorGrid.GridSide; gz++)
            for (var gx = 0; gx < DynamicFloorGrid.GridSide; gx++)
                rig.Grid.SetCellState(gx, gz, DynamicFloorCellState.Walkable, 0f);
        rig.Grid.RecomputeConnectivity(new Vector2(15f, 0f), isArenaUnbounded: false);
        rig.Grid.HasCompletedInitialScan = true;

        var smallScriptArena = ArenaBounds.CreateRect(Vector2.Zero, halfWidthYalms: 10f, halfLengthYalms: 10f);
        rig.Validator.Observe(in smallScriptArena, rig.Grid, new Vector2(15f, 0f), nowSec: 1.0f, inCombat: true, bossEngaged: true, "test_duty", "p1");
        Assert.Equal(0, rig.Validator.MismatchCount);
        rig.Validator.Observe(in smallScriptArena, rig.Grid, new Vector2(15f, 0f), nowSec: 2.6f, inCombat: true, bossEngaged: true, "test_duty", "p1");
        Assert.Equal(1, rig.Validator.MismatchCount);
        Assert.Equal(ArenaPhysicsValidator.KindScriptOutsideFloorSolid, rig.Validator.LastMismatchKind);

        // 2. 在脚本场地内部置 Blocked 格，验证 script_walkable_but_floor_missing (> 1.5s)。
        for (var i = -1; i <= 1; i++)
            for (var j = -1; j <= 1; j++)
                rig.Grid.SetCellState(new Vector2(i * 1.25f, j * 1.25f), DynamicFloorCellState.Blocked, 0f);
        rig.Grid.RecomputeConnectivity(new Vector2(5f, 0f), isArenaUnbounded: false);

        rig.Validator.Observe(in smallScriptArena, rig.Grid, new Vector2(0f, 0f), nowSec: 3.0f, inCombat: true, bossEngaged: true, "test_duty", "p1");
        rig.Validator.Observe(in smallScriptArena, rig.Grid, new Vector2(0f, 0f), nowSec: 4.6f, inCombat: true, bossEngaged: true, "test_duty", "p1");
        Assert.Equal(2, rig.Validator.MismatchCount);
        Assert.Equal(ArenaPhysicsValidator.KindScriptWalkableFloorMissing, rig.Validator.LastMismatchKind);

        // 3. 验证 Debug RPC mechanics.dynamicFloor 投影字段完整。
        var provider = new MechanicsDebugStateProvider(rig.Config, rig.Coordinator, rig.Arbiter);
        var root = new JsonObject();
        var ok = provider.Project("mechanics", root, DebugProjectionLimits.Default);
        Assert.True(ok);
        var df = root["dynamicFloor"]?.AsObject();
        Assert.NotNull(df);
        Assert.True(df!["available"]!.GetValue<bool>());
        Assert.True(df["hasData"]!.GetValue<bool>());
        Assert.True(df["walkableCells"]!.GetValue<int>() > 0);
        Assert.True(df["blockedCells"]!.GetValue<int>() >= 9);
        Assert.Equal(2, df["mismatchCount"]!.GetValue<int>());
        Assert.Equal(ArenaPhysicsValidator.KindScriptWalkableFloorMissing, df["lastMismatchKind"]!.GetValue<string>());
        Assert.NotNull(df["reachableCells"]);
        Assert.NotNull(df["disconnectedCells"]);
        Assert.NotNull(df["topologyVersion"]);
        Assert.NotNull(df["lastFrameRays"]);

        session.EndFight(CombatEndReason.CombatEnded);
        var records = ReadRecords(logPath);
        var mismatches = records.Where(r => r.TryGetProperty("ev", out var ev) && ev.GetString() == "trust.arena_mismatch").ToList();
        Assert.Equal(2, mismatches.Count);
        Assert.Equal(ArenaPhysicsValidator.KindScriptOutsideFloorSolid, mismatches[0].GetProperty("d").GetProperty("kind").GetString());
        Assert.Equal(ArenaPhysicsValidator.KindScriptWalkableFloorMissing, mismatches[1].GetProperty("d").GetProperty("kind").GetString());
        Assert.True(mismatches[0].GetProperty("d").GetProperty("durationSec").GetDouble() >= 1.5);
        Assert.True(mismatches[1].GetProperty("d").GetProperty("insideBlockedCells").GetInt32() >= 9);
    }
}
