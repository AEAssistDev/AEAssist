using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Regression and behavior tests for AAC Light-heavyweight M1 Normal (m01nbiackcat, Territory 1225).
/// Covers three-bucket ownership, headmarker alignment (93/218/376), tether ownership (12/267/268),
/// Mouser 4x4 tile durability/pitfalls, Elevate and Eviscerate delayed Impact (39250), and reset hygiene.
/// </summary>
public sealed class M01NBlackCatMechanicsTests
{
    private const uint TerritoryM1N = 1225u;
    private const uint BossDataId = 0x429Cu; // 17052 Black Cat (Normal)
    private const uint HelperDataId = 17053u;

    private const uint AidOvershadowHelper = 26708u;
    private const uint AidOvershadowResolve = 37658u;
    private const uint AidShockwaveShell = 37661u;
    private const uint AidShockwaveCast = 37662u;
    private const uint AidClawfulStack = 37693u;
    private const uint AidGrimalkinGaleSpread = 37695u;
    private const uint AidBloodyScratch = 37696u;
    private const uint AidBiscuitMaker = 37706u;
    private const uint AidMouserShell = 37651u;
    private const uint AidMouserWave1 = 37653u;
    private const uint AidMouserWave2 = 39275u;
    private const uint AidMouserCrackPulse = 37654u;
    private const uint AidMouserResolve = 38053u;
    private const uint AidElevate = 37655u;
    private const uint AidImpactResolve = 39250u;

    private const uint AidLeapingOtpLRL = 37663u;
    private const uint AidLeapingOtpLLR = 37664u;
    private const uint AidLeapingOtpRRL = 37665u;
    private const uint AidLeapingOtpRLR = 37666u;
    private const uint AidLeapingOtpAoeRFirst = 37668u;
    private const uint AidLeapingOtpAoeLSecond = 37669u;
    private const uint AidLeapingOtpAoeRSecond = 37671u;
    private const uint AidLeapingOtpAoeLFirst = 37672u;

    private const uint AidPounceJumpFirst = 39634u;
    private const uint AidPounceJumpRest = 37680u;
    private const uint AidPounceCharge1 = 39702u;
    private const uint AidPounceCircle1 = 39703u;
    private const uint AidPounceCharge2 = 39268u;
    private const uint AidPounceCircle2 = 37681u;
    private const uint AidPounceTeleCharge1 = 37682u;
    private const uint AidPounceTeleCircle1 = 37683u;
    private const uint AidPounceTeleCharge2 = 37684u;
    private const uint AidPounceTeleCircle2 = 37685u;
    private const uint AidPounceTeleCharge3 = 37686u;
    private const uint AidPounceTeleCircle3 = 37687u;
    private const uint AidPounceTeleCharge4 = 37688u;
    private const uint AidPounceTeleCircle4 = 37689u;
    private const uint AidPounceTeleCharge5 = 37690u;
    private const uint AidPounceTeleCircle5 = 37691u;
    private const uint AidPounceTeleCharge6 = 39630u;
    private const uint AidPounceTeleCircle6 = 39631u;

    private const uint AidOneTwoPawCone1 = 37646u;
    private const uint AidCrossingCone1 = 37649u;

    private const uint IconClawful = 93u;
    private const uint IconBiscuitTb = 218u;
    private const uint IconGaleSpread = 376u;

    private const uint TetherCopycat = 12u;
    private const uint TetherElevateA = 267u;
    private const uint TetherElevateB = 268u;

    private const ulong LocalPlayerId = 268541932UL;
    private const ulong AllyId = 268541933UL;
    private const ulong BossEntityId = 1073753235UL;
    private const ulong HelperId = 1073753255UL;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Unable to locate repository root (AEAssist4.sln).");
    }

    private static EncounterScriptLoadResult LoadM1NScript(out string tempCacheDir)
    {
        tempCacheDir = Path.Combine(Path.GetTempPath(), $"ae4_m01n_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCacheDir);
        var scriptPath = Path.Combine(
            FindRepoRoot(), "data", "packs", "_official", "duties", "m01nbiackcat", "scripts", "M01nbiackcatEncounterScript.cs");
        var compiler = new EncounterScriptCompiler();
        var loaded = compiler.CompileFromFiles([scriptPath], tempCacheDir);
        Assert.True(loaded.Succeeded, $"m01nbiackcat script compile failed: {loaded.ErrorSummary}");
        Assert.NotNull(loaded.Script);
        return loaded;
    }

    private static void TryDeleteTempDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore transient cleanup failures.
        }
    }

    private static PlayerSnapshot MakePlayer(Vector2 posXZ) => new(
        ObjectId: LocalPlayerId,
        JobId: JobId.Paladin,
        Level: 100,
        PositionYalms: new Vector3(posXZ.X, 0f, posXZ.Y),
        FacingRadians: 0f,
        CurrentHp: 200_000u,
        MaxHp: 200_000u,
        CurrentMp: 10_000u,
        MaxMp: 10_000u,
        IsMoving: false,
        IsCasting: false,
        CastActionId: null,
        CastRemainingMs: null,
        IsDead: false,
        InCombat: true,
        CurrentTargetObjectId: BossEntityId)
    {
        Role = JobRole.Tank
    };

    private static EntitySnapshot MakeNpc(
        ulong objectId,
        uint dataId,
        Vector3 pos,
        CombatEntityCategory category = CombatEntityCategory.Friendly,
        bool isTargetable = false,
        bool isHostile = false,
        float hitboxRadius = 0.5f,
        bool isCasting = false,
        uint castActionId = 0u,
        long castRemainingMs = 0L,
        long castTotalMs = 0L,
        Vector3? castLocation = null,
        float facingRad = 0f) => new(
        ObjectId: objectId,
        DataId: dataId,
        Category: category,
        PositionYalms: pos,
        HitboxRadiusYalms: hitboxRadius,
        FacingRadians: facingRad,
        IsMoving: false,
        IsCasting: isCasting,
        CastActionId: isCasting ? castActionId : null,
        CastRemainingMs: isCasting ? castRemainingMs : null,
        IsTargetable: isTargetable,
        IsHostile: isHostile,
        IsDead: false,
        InCombat: isHostile,
        CurrentHp: 1_000_000u,
        MaxHp: 1_000_000u,
        CurrentMp: 0u,
        MaxMp: 0u,
        CurrentTargetObjectId: null)
    {
        ObjectKind = category == CombatEntityCategory.PartyMember ? EntityObjectKind.Player : EntityObjectKind.BattleNpc,
        CastLocation = castLocation,
        CastTotalMs = isCasting ? castTotalMs : null
    };

    private static float Step(
        EncounterModule module,
        EncounterWorldTracker tracker,
        EncounterMechanicSink sink,
        long nowMs,
        ref ulong frameIndex,
        Vector2 playerXZ,
        EntitySnapshot[] entities,
        CombatEvent[] events,
        PartyMemberSnapshot[]? party = null)
    {
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, TerritoryM1N, frameIndex++),
            Player = MakePlayer(playerXZ),
            Entities = entities,
            Party = party ??
            [
                new PartyMemberSnapshot(0, LocalPlayerId, JobId.Paladin, 100, 200_000u, 200_000u, 10_000u, 10_000u, false)
                {
                    Role = JobRole.Tank,
                    PositionYalms = new Vector3(playerXZ.X, 0f, playerXZ.Y)
                }
            ],
            Statuses = Array.Empty<StatusSnapshot>(),
            Events = new CombatEventBatch(Math.Max(0L, nowMs - 16L), nowMs, new EventLoss(EventLossKind.Complete, null), events)
        };
        var world = tracker.ProcessFrame(in frame, activeModule: module);
        sink.BeginFrame(world.NowSec);
        module.Update(in world);
        module.Emit(in world, sink);
        return world.NowSec;
    }

    [Fact]
    public void RegisterOwnedIds_CoversAllThreeBucketsAndLeavesOmenConesToAutoSensor()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            EntitySnapshot[] entities =
            [
                MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 92f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f)
            ];
            Step(module, tracker, sink, 1_000L, ref frameIdx, new Vector2(100f, 100f), entities, []);

            Assert.Equal(ArenaBoundsKind.Rect, sink.ArenaBounds.Kind);
            Assert.Equal(20f, sink.ArenaBounds.Param1);
            Assert.Equal(20f, sink.ArenaBounds.Param2);

            var ownedActions = sink.EngineOwnedActionIds.ToArray();
            var ownedIcons = sink.EngineOwnedHeadmarkerIds.ToArray();
            var ownedTethers = sink.EngineOwnedTetherIds.ToArray();

            Assert.Contains(AidOvershadowHelper, ownedActions);
            Assert.Contains(AidOvershadowResolve, ownedActions);
            Assert.Contains(AidShockwaveShell, ownedActions);
            Assert.Contains(AidShockwaveCast, ownedActions);
            Assert.Contains(AidClawfulStack, ownedActions);
            Assert.Contains(AidGrimalkinGaleSpread, ownedActions);
            Assert.Contains(AidBloodyScratch, ownedActions);
            Assert.Contains(AidBiscuitMaker, ownedActions);
            Assert.Contains(AidMouserShell, ownedActions);
            Assert.Contains(AidMouserWave1, ownedActions);
            Assert.Contains(AidMouserWave2, ownedActions);
            Assert.Contains(AidMouserCrackPulse, ownedActions);
            Assert.Contains(AidMouserResolve, ownedActions);
            Assert.Contains(AidElevate, ownedActions);
            Assert.Contains(AidImpactResolve, ownedActions);
            Assert.Contains(AidLeapingOtpLRL, ownedActions);
            Assert.Contains(AidLeapingOtpLLR, ownedActions);
            Assert.Contains(AidLeapingOtpRRL, ownedActions);
            Assert.Contains(AidLeapingOtpRLR, ownedActions);
            Assert.Contains(AidLeapingOtpAoeRFirst, ownedActions);
            Assert.Contains(AidLeapingOtpAoeLSecond, ownedActions);
            Assert.Contains(AidLeapingOtpAoeRSecond, ownedActions);
            Assert.Contains(AidLeapingOtpAoeLFirst, ownedActions);
            Assert.Contains(AidPounceJumpFirst, ownedActions);
            Assert.Contains(AidPounceJumpRest, ownedActions);
            Assert.Contains(AidPounceCharge1, ownedActions);
            Assert.Contains(AidPounceCircle1, ownedActions);
            Assert.Contains(AidPounceCharge2, ownedActions);
            Assert.Contains(AidPounceCircle2, ownedActions);
            Assert.Contains(AidPounceTeleCharge1, ownedActions);
            Assert.Contains(AidPounceTeleCircle6, ownedActions);

            Assert.Contains(IconClawful, ownedIcons);
            Assert.Contains(IconBiscuitTb, ownedIcons);
            Assert.Contains(IconGaleSpread, ownedIcons);

            Assert.Contains(TetherCopycat, ownedTethers);
            Assert.Contains(TetherElevateA, ownedTethers);
            Assert.Contains(TetherElevateB, ownedTethers);

            // AutoHazardSensor owns Omen-telegraphed cones; script must not swallow them.
            Assert.DoesNotContain(AidOneTwoPawCone1, ownedActions);
            Assert.DoesNotContain(AidCrossingCone1, ownedActions);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Mouser_TelegraphsQueueForDelayedResolveAndCutoutsComeSolelyFromMapEffect()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            // Tile 5 (row=1, col=1) spans X=[90..100], Z=[90..100]; back edge at (95, 90) facing +Z (0 rad).
            var tileBack = new Vector3(95f, 0f, 90f);
            var tileCenter = new Vector3(95f, 0f, 95f);
            EntitySnapshot[] telegraphEntities =
            [
                MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 100f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f),
                MakeNpc(HelperId, HelperDataId, tileBack, isCasting: true, castActionId: AidMouserWave1, castRemainingMs: 700L, castTotalMs: 700L, castLocation: tileBack)
            ];
            var t0 = Step(module, tracker, sink, 88_336L, ref frameIdx, new Vector2(105f, 105f), telegraphEntities,
                [new CombatEvent(CombatEventKind.CastStarted, HelperId, AidMouserWave1, 88_336L, 3, 1UL)]);

            // Cue resolves +10.35s later -> emitted as delayed FutureHazard (not an immediate 0.7s danger).
            Assert.Equal(1, sink.Hazards.Length);
            Assert.Equal(HazardKind.Rect, sink.Hazards[0].Kind);
            Assert.Equal(AidMouserResolve, sink.Hazards[0].ActionId);
            Assert.True(sink.Hazards[0].EndSec >= t0 + 10.0f);
            Assert.True(sink.Hazards[0].StartSec >= sink.Hazards[0].EndSec - 0.5f);
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(95f, 95f)) < 0f);
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(105f, 105f)) > 0f);

            // Telegraph CastFinished must NOT clear the queued delayed resolve.
            EntitySnapshot[] helperAtCenter =
            [
                MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 100f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f),
                MakeNpc(HelperId, HelperDataId, tileCenter)
            ];
            Step(module, tracker, sink, 89_336L, ref frameIdx, new Vector2(105f, 105f), helperAtCenter,
                [new CombatEvent(CombatEventKind.CastFinished, HelperId, AidMouserWave1, 89_336L, 3, 2UL)]);
            Assert.Equal(1, sink.Hazards.Length);

            // Authoritative ActionEffect 38053 (no CastLocation, caster.PosXZ == center) pops the queued tile
            // without emitting any phantom voidzone even if fired twice.
            Step(module, tracker, sink, 98_700L, ref frameIdx, new Vector2(105f, 105f), helperAtCenter,
            [
                new CombatEvent(CombatEventKind.ActionEffect, HelperId, AidMouserCrackPulse, 98_120L, 3, 3UL),
                new CombatEvent(CombatEventKind.ActionEffect, HelperId, AidMouserResolve, 98_700L, 3, 4UL)
            ]);
            Assert.Equal(0, sink.Hazards.Length);

            // MapEffect 0x00200010 carves ArenaBounds cutout without duplicating a rolling Voidzone hazard.
            Step(module, tracker, sink, 103_553L, ref frameIdx, new Vector2(105f, 105f), helperAtCenter,
                [new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00200010u, 103_553L, 3, 5UL, AuxiliaryValue: 5u)]);
            Assert.Equal(0, sink.Hazards.Length);
            Assert.True(module.CurrentBounds.CutoutCount > 0 || module.CurrentBounds.Shape == ArenaShape.CustomDiff);

            // ResetRun clears cutouts and queued state completely.
            module.ResetRun();
            tracker.Reset();
            Step(module, tracker, sink, 104_000L, ref frameIdx, new Vector2(105f, 105f), helperAtCenter, []);
            Assert.Equal(0, sink.Hazards.Length);
            Assert.Equal(ArenaShape.Rect, module.CurrentBounds.Shape);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Mouser_LiveT1225Replay_AvoidsWave4TileAndDoesNotEmitPhantomBrokenTiles()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var seq = 1UL;
            var boss = MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 100f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f);

            // Replay T1225 waves 1..4 CastStarted cues (back-edge location, +Z facing).
            var w1a = new Vector3(84.978f, 0f, 109.972f); // tile 12 (85, 115)
            var w1b = new Vector3(94.987f, 0f, 89.982f);  // tile 5  (95, 95)
            var w1c = new Vector3(114.977f, 0f, 79.973f); // tile 3  (115, 85)
            Step(module, tracker, sink, 88_336L, ref frameIdx, new Vector2(99.559f, 104.432f),
                [boss, MakeNpc(1073745749UL, 9020u, w1a, isCasting: true, castActionId: AidMouserWave1, castRemainingMs: 700, castTotalMs: 700, castLocation: w1a),
                       MakeNpc(1073745750UL, 9020u, w1b, isCasting: true, castActionId: AidMouserWave1, castRemainingMs: 700, castTotalMs: 700, castLocation: w1b),
                       MakeNpc(1073745751UL, 9020u, w1c, isCasting: true, castActionId: AidMouserWave1, castRemainingMs: 700, castTotalMs: 700, castLocation: w1c)],
                [new CombatEvent(CombatEventKind.CastStarted, 1073745749UL, AidMouserWave1, 88_336L, 3, seq++),
                 new CombatEvent(CombatEventKind.CastStarted, 1073745750UL, AidMouserWave1, 88_336L, 3, seq++),
                 new CombatEvent(CombatEventKind.CastStarted, 1073745751UL, AidMouserWave1, 88_336L, 3, seq++)]);

            var w4a = new Vector3(104.997f, 0f, 89.982f); // tile 6  (105, 95)
            var w4b = new Vector3(94.987f, 0f, 99.992f);  // tile 9  (95, 105)
            Step(module, tracker, sink, 91_437L, ref frameIdx, new Vector2(99.559f, 104.432f),
                [boss, MakeNpc(1073745749UL, 9020u, w4a, isCasting: true, castActionId: AidMouserWave1, castRemainingMs: 700, castTotalMs: 700, castLocation: w4a),
                       MakeNpc(1073745748UL, 9020u, w4b, isCasting: true, castActionId: AidMouserWave1, castRemainingMs: 700, castTotalMs: 700, castLocation: w4b)],
                [new CombatEvent(CombatEventKind.CastStarted, 1073745749UL, AidMouserWave1, 91_437L, 3, seq++),
                 new CombatEvent(CombatEventKind.CastStarted, 1073745748UL, AidMouserWave1, 91_437L, 3, seq++)]);

            // Resolve wave 1 at 98.719s (tile 12, 5, 3).
            Step(module, tracker, sink, 98_719L, ref frameIdx, new Vector2(99.559f, 104.432f),
                [boss, MakeNpc(1073745746UL, 9020u, new Vector3(115f, 0f, 85f)),
                       MakeNpc(1073745747UL, 9020u, new Vector3(95f, 0f, 95f)),
                       MakeNpc(1073745748UL, 9020u, new Vector3(85f, 0f, 115f))],
                [new CombatEvent(CombatEventKind.ActionEffect, 1073745746UL, AidMouserResolve, 98_719L, 3, seq++),
                 new CombatEvent(CombatEventKind.ActionEffect, 1073745747UL, AidMouserResolve, 98_719L, 3, seq++),
                 new CombatEvent(CombatEventKind.ActionEffect, 1073745748UL, AidMouserResolve, 98_719L, 3, seq++)]);

            // At 100.8s (1.0s before wave 4 hits at 101.803s), player stands at (99.559, 104.432) inside tile 9 (95, 105).
            var playerPos = new Vector2(99.559f, 104.432f);
            var nowSec = Step(module, tracker, sink, 100_800L, ref frameIdx, playerPos, [boss], []);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == AidMouserResolve && h.SignedDistance(playerPos) < 0f);

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(module.CurrentBounds.ToArenaBounds());
            var combatValue = CombatValueField.None;
            var playerState = new SolverPlayerState { Position = playerPos, MoveSpeedYalmsPerSec = 6.0f };
            var cfg = SolverConfig.Default;
            var res = solver.Solve(
                ws, in domain, sink.Hazards, HardConstraintBuffer.Empty,
                in combatValue, in playerState, nowSec, in cfg,
                sink.FutureHazards, MobilityOptionBuffer.Empty);

            Assert.True(res.NeedsMove, "Player at (99.559, 104.432) inside wave 4 tile 9 must move out before 101.803s.");
            Assert.True(res.TargetMinHazardSdf >= 0f, $"Target {res.TargetPoint} must exit wave 4 tile 9 cleanly, got minSdf={res.TargetMinHazardSdf:F3}.");

            // Wave 4 resolves at 101.803s; tile 9 is only cracked (0x00020001), never destroyed -> zero hazards at 104.786s!
            Step(module, tracker, sink, 101_803L, ref frameIdx, playerPos,
                [boss, MakeNpc(1073745748UL, 9020u, new Vector3(105f, 0f, 95f)),
                       MakeNpc(1073745749UL, 9020u, new Vector3(95f, 0f, 105f))],
                [new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 101_553L, 3, seq++, AuxiliaryValue: 9u),
                 new CombatEvent(CombatEventKind.ActionEffect, 1073745748UL, AidMouserResolve, 101_803L, 3, seq++),
                 new CombatEvent(CombatEventKind.ActionEffect, 1073745749UL, AidMouserResolve, 101_803L, 3, seq++)]);

            Step(module, tracker, sink, 104_786L, ref frameIdx, playerPos, [boss], []);
            Assert.Equal(0, sink.Hazards.Length);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void ElevateAndEviscerate_EmitsDelayedImpactOnAllyAndClearsOnResolve()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var allyPos = new Vector2(105f, 105f); // facing 0 (+Z) -> +10y landing on tile 14 (105, 115)

            EntitySnapshot[] entities =
            [
                MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 100f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f),
                MakeNpc(AllyId, 0u, new Vector3(allyPos.X, 0f, allyPos.Y), CombatEntityCategory.PartyMember, isTargetable: true, facingRad: 0f)
            ];
            PartyMemberSnapshot[] party2 =
            [
                new PartyMemberSnapshot(0, LocalPlayerId, JobId.Paladin, 100, 200_000u, 200_000u, 10_000u, 10_000u, false) { Role = JobRole.Tank, PositionYalms = new Vector3(95f, 0f, 95f) },
                new PartyMemberSnapshot(1, AllyId, JobId.Pictomancer, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { Role = JobRole.RangedDps, PositionYalms = new Vector3(allyPos.X, 0f, allyPos.Y) }
            ];

            Step(module, tracker, sink, 120_000L, ref frameIdx, new Vector2(95f, 95f), entities,
            [
                new CombatEvent(CombatEventKind.Tether, BossEntityId, TetherElevateA, 120_000L, 4, 1UL, TargetObjectId: AllyId),
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 120_005L, 4, 2UL, AuxiliaryValue: 30u), // tile 14 = 16+14
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidElevate, 120_010L, 3, 3UL, TargetObjectId: AllyId)
            ], party: party2);

            Assert.Equal(1, sink.Hazards.Length);
            Assert.Equal(AidImpactResolve, sink.Hazards[0].ActionId);
            Assert.Equal(HazardKind.Rect, sink.Hazards[0].Kind);
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(105f, 115f)) < 0f);
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(95f, 95f)) > 0f);
            Assert.True(sink.Hazards[0].StartSec >= sink.Hazards[0].EndSec - 0.5f);

            // Lock to pending impact then resolve 39250 at tile 14 center (105, 115).
            Step(module, tracker, sink, 127_700L, ref frameIdx, new Vector2(95f, 95f), entities,
                [new CombatEvent(CombatEventKind.CastFinished, BossEntityId, AidElevate, 127_700L, 3, 4UL, TargetObjectId: AllyId)], party: party2);
            Assert.Equal(1, sink.Hazards.Length);

            Step(module, tracker, sink, 131_350L, ref frameIdx, new Vector2(95f, 95f),
                [entities[0], entities[1], MakeNpc(HelperId, 9020u, new Vector3(105f, 0f, 115f))],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperId, AidImpactResolve, 131_350L, 3, 5UL)], party: party2);
            Assert.Equal(0, sink.Hazards.Length);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void ElevateAndEviscerate_LiveT1225Replay_SnapsToMapEffectTileAndPreservesInFlightImpactAcrossOverlap()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var seq = 1UL;
            const ulong ally1 = 268536376UL;
            const ulong ally2 = 268596741UL;
            var boss = MakeNpc(BossEntityId, BossDataId, new Vector3(99.992f, 0f, 99.992f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f);
            var a1 = MakeNpc(ally1, 0u, new Vector3(97.948f, 0f, 105.089f), CombatEntityCategory.PartyMember, isTargetable: true, facingRad: -0.748f);
            var a2 = MakeNpc(ally2, 0u, new Vector3(97.066f, 0f, 97.715f), CombatEntityCategory.PartyMember, isTargetable: true, facingRad: -2.627f);
            PartyMemberSnapshot[] party3 =
            [
                new PartyMemberSnapshot(0, LocalPlayerId, JobId.Astrologian, 100, 174_987u, 174_987u, 10_000u, 10_000u, false) { Role = JobRole.Healer, PositionYalms = new Vector3(99.5f, 0f, 110.3f) },
                new PartyMemberSnapshot(1, ally1, JobId.Paladin, 100, 200_000u, 200_000u, 10_000u, 10_000u, false) { Role = JobRole.Tank, PositionYalms = new Vector3(97.948f, 0f, 105.089f) },
                new PartyMemberSnapshot(2, ally2, JobId.Pictomancer, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { Role = JobRole.MagicDps, PositionYalms = new Vector3(97.066f, 0f, 97.715f) }
            ];

            // 1) MapEffect idx=29 (tile 13, center 95,115) arrives just BEFORE CastStarted 37655.
            Step(module, tracker, sink, 119_586L, ref frameIdx, new Vector2(99.5f, 110.3f), [boss, a1, a2],
            [
                new CombatEvent(CombatEventKind.Tether, BossEntityId, TetherElevateA, 119_586L, 4, seq++, TargetObjectId: ally1),
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 119_586L, 4, seq++, AuxiliaryValue: 29u),
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidElevate, 119_604L, 3, seq++, TargetObjectId: ally1)
            ], party: party3);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(new Vector2(95f, 115f), sink.Hazards[0].Origin);

            // 2) Cast finishes & preview clears -> tile 13 (95,115) stays locked in _pendingImpacts even as ally1 flies.
            Step(module, tracker, sink, 127_586L, ref frameIdx, new Vector2(99.5f, 110.3f),
                [boss, MakeNpc(ally1, 0u, new Vector3(94.3f, 10f, 114.2f), CombatEntityCategory.PartyMember, isTargetable: true), a2],
            [
                new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, AidElevate, 127_570L, 3, seq++, TargetObjectId: ally1),
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00200004u, 127_570L, 4, seq++, AuxiliaryValue: 29u),
                new CombatEvent(CombatEventKind.CastFinished, BossEntityId, AidElevate, 127_586L, 3, seq++, TargetObjectId: ally1)
            ], party: party3);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(new Vector2(95f, 115f), sink.Hazards[0].Origin);

            // 3) Overlapping 2nd Elevate (MapEffect idx=17 -> tile 1, center 95,85) must NOT overwrite pending tile 13!
            Step(module, tracker, sink, 129_837L, ref frameIdx, new Vector2(99.5f, 110.3f), [boss, a1, a2],
            [
                new CombatEvent(CombatEventKind.Tether, BossEntityId, TetherElevateB, 129_820L, 4, seq++, TargetObjectId: ally2),
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00080010u, 129_820L, 4, seq++, AuxiliaryValue: 17u),
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidElevate, 129_837L, 3, seq++, TargetObjectId: ally2)
            ], party: party3);
            Assert.Equal(2, sink.Hazards.Length);
            Assert.Contains(sink.Hazards.ToArray(), h => h.Origin == new Vector2(95f, 115f));
            Assert.Contains(sink.Hazards.ToArray(), h => h.Origin == new Vector2(95f, 85f));

            // 4) 1st Impact 39250 resolves at (95,115) -> removes tile 13 while keeping tile 1.
            Step(module, tracker, sink, 131_203L, ref frameIdx, new Vector2(99.5f, 110.3f),
                [boss, a1, a2, MakeNpc(HelperId, 9020u, new Vector3(95f, 0f, 115f))],
                [new CombatEvent(CombatEventKind.ActionEffect, HelperId, AidImpactResolve, 131_203L, 3, seq++)], party: party3);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(new Vector2(95f, 85f), sink.Hazards[0].Origin);

            // 5) Self-targeted Elevate emits ForcedMarch + non-negatable Knockback avoiding cracked tile 6 (105,95).
            module.ResetRun();
            tracker.Reset();
            var selfPos = new Vector2(95f, 95f);
            EntitySnapshot[] selfEntities =
            [
                boss,
                MakeNpc(LocalPlayerId, 0u, new Vector3(selfPos.X, 0f, selfPos.Y), CombatEntityCategory.PartyMember, isTargetable: true, facingRad: MathF.PI * 0.5f)
            ];
            PartyMemberSnapshot[] selfParty =
            [
                new PartyMemberSnapshot(0, LocalPlayerId, JobId.Astrologian, 100, 174_987u, 174_987u, 10_000u, 10_000u, false) { Role = JobRole.Healer, PositionYalms = new Vector3(selfPos.X, 0f, selfPos.Y) }
            ];
            Step(module, tracker, sink, 150_000L, ref frameIdx, selfPos, selfEntities,
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 149_000L, 4, seq++, AuxiliaryValue: 6u),
                new CombatEvent(CombatEventKind.Tether, BossEntityId, TetherElevateA, 149_990L, 4, seq++, TargetObjectId: LocalPlayerId),
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidElevate, 150_000L, 3, seq++, TargetObjectId: LocalPlayerId)
            ], party: selfParty);
            var fm = Assert.Single(sink.ForcedMarches.ToArray());
            var kb = Assert.Single(sink.Knockbacks.ToArray());
            Assert.Equal(fm.DirectionRad, kb.DirectionRad);
            Assert.False(kb.ImmuneCanNegate);
            var landing = selfPos + new Vector2(MathF.Sin(fm.DirectionRad), MathF.Cos(fm.DirectionRad)) * 10f;
            Assert.True(Vector2.Distance(landing, new Vector2(105f, 95f)) > 5f, $"Self landing {landing} must avoid cracked tile 6 (105, 95).");
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void PredaceousPounce_OwnsTelegraphsAndSchedulesRealSixJumpSequence()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var seq = 1UL;
            var boss = MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 100f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f);

            var hCharge1 = MakeNpc(1073745749UL, 9020u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: AidPounceTeleCharge1, castRemainingMs: 1700, castTotalMs: 1700, castLocation: new Vector3(100f, 0f, 115f));
            var hCircle1 = MakeNpc(1073745743UL, 9020u, new Vector3(100f, 0f, 115f), isCasting: true, castActionId: AidPounceTeleCircle1, castRemainingMs: 2700, castTotalMs: 2700, castLocation: new Vector3(100f, 0f, 115f));
            var hCharge2 = MakeNpc(1073745748UL, 9020u, new Vector3(100f, 0f, 115f), isCasting: true, castActionId: AidPounceTeleCharge2, castRemainingMs: 3700, castTotalMs: 3700, castLocation: new Vector3(115f, 0f, 85f));
            var hCircle2 = MakeNpc(1073745742UL, 9020u, new Vector3(115f, 0f, 85f), isCasting: true, castActionId: AidPounceTeleCircle2, castRemainingMs: 4700, castTotalMs: 4700, castLocation: new Vector3(115f, 0f, 85f));

            var t0 = Step(module, tracker, sink, 191_520L, ref frameIdx, new Vector2(99f, 97f),
                [boss, hCharge1, hCircle1, hCharge2, hCircle2],
                [new CombatEvent(CombatEventKind.CastStarted, 1073745749UL, AidPounceTeleCharge1, 191_520L, 3, seq++),
                 new CombatEvent(CombatEventKind.CastStarted, 1073745743UL, AidPounceTeleCircle1, 191_520L, 3, seq++),
                 new CombatEvent(CombatEventKind.CastStarted, 1073745748UL, AidPounceTeleCharge2, 191_520L, 3, seq++),
                 new CombatEvent(CombatEventKind.CastStarted, 1073745742UL, AidPounceTeleCircle2, 191_520L, 3, seq++)]);

            Assert.Equal(2, sink.Hazards.Length);
            Assert.Equal(2, sink.FutureHazards.Length);
            Assert.Equal(HazardKind.Rect, sink.Hazards[0].Kind);
            Assert.Equal(HazardKind.Circle, sink.Hazards[1].Kind);
            // Delayed snapshot: must NOT fire 12s early.
            Assert.True(sink.Hazards[0].StartSec > t0 + 12.0f);
            Assert.True(sink.Hazards[1].StartSec > sink.Hazards[0].StartSec);

            // Real charge 1 (39702) resyncs head entry; EventCast removes it cleanly.
            Step(module, tracker, sink, 204_953L, ref frameIdx, new Vector2(91f, 99f),
                [boss, MakeNpc(1073745751UL, 9020u, new Vector3(100f, 0f, 100f))],
                [new CombatEvent(CombatEventKind.ActionEffect, 1073745751UL, AidPounceCharge1, 204_953L, 3, seq++)]);
            Assert.Equal(HazardKind.Circle, sink.Hazards[0].Kind);
            Assert.Equal(HazardKind.Rect, sink.Hazards[1].Kind);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void LeapingOneTwoPaw_PredictsJumpOriginAndFirstCleaveBeforeHalfSecondCast()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var seq = 1UL;

            // Live T1225 03:54.386: Boss at (99.992, 99.992) facing South (pi) casts 37664 (LLR, 6.7s).
            // Jump left (+pi/2) -> (89.992, 99.992); 1st cleave west (-pi/2), 2nd cleave east (+pi/2).
            var boss = MakeNpc(BossEntityId, BossDataId, new Vector3(99.992f, 0f, 99.992f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f,
                isCasting: true, castActionId: AidLeapingOtpLLR, castRemainingMs: 6_700L, castTotalMs: 6_700L, facingRad: MathF.PI);
            Step(module, tracker, sink, 234_386L, ref frameIdx, new Vector2(91.426f, 94.077f), [boss],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidLeapingOtpLLR, 234_386L, 3, seq++)]);

            Assert.Single(sink.Hazards.ToArray());
            Assert.Single(sink.FutureHazards.ToArray());
            Assert.Equal(AidLeapingOtpAoeLFirst, sink.Hazards[0].ActionId);
            Assert.Equal(AidLeapingOtpAoeRSecond, sink.FutureHazards[0].ActionId);
            Assert.True(Vector2.Distance(sink.Hazards[0].Origin, new Vector2(89.992f, 99.992f)) < 0.05f);
            // West side (x < 90) is inside the 1st predicted cleave; east side (x > 90) is safe.
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(85f, 95f)) < 0f);
            Assert.True(sink.Hazards[0].SignedDistance(new Vector2(95f, 95f)) > 0f);

            // Real 37672 (0.5s) finishes -> 1st cleave removed, 2nd cleave (37671) promoted.
            var real1 = MakeNpc(1073745750UL, 9020u, new Vector3(89.982f, 0f, 99.992f), isCasting: true, castActionId: AidLeapingOtpAoeLFirst, castRemainingMs: 500, castTotalMs: 500, castLocation: new Vector3(89.982f, 0f, 99.992f), facingRad: -MathF.PI * 0.5f);
            Step(module, tracker, sink, 242_470L, ref frameIdx, new Vector2(91.426f, 94.077f), [boss, real1],
                [new CombatEvent(CombatEventKind.CastStarted, 1073745750UL, AidLeapingOtpAoeLFirst, 242_470L, 3, seq++)]);
            Assert.Equal(AidLeapingOtpAoeLFirst, sink.Hazards[0].ActionId);

            Step(module, tracker, sink, 243_220L, ref frameIdx, new Vector2(88.676f, 94.077f), [boss],
                [new CombatEvent(CombatEventKind.CastFinished, 1073745750UL, AidLeapingOtpAoeLFirst, 243_220L, 3, seq++)]);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(AidLeapingOtpAoeRSecond, sink.Hazards[0].ActionId);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void ElevateAndEviscerate_UntetherWithZeroTetherId_ClearsStaleTetheredPlayer()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var allyPos = new Vector2(105f, 105f);

            EntitySnapshot[] entities =
            [
                MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 100f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f),
                MakeNpc(AllyId, 0u, new Vector3(allyPos.X, 0f, allyPos.Y), CombatEntityCategory.PartyMember, isTargetable: true)
            ];
            PartyMemberSnapshot[] party2 =
            [
                new PartyMemberSnapshot(0, LocalPlayerId, JobId.Paladin, 100, 200_000u, 200_000u, 10_000u, 10_000u, false) { Role = JobRole.Tank, PositionYalms = new Vector3(95f, 0f, 95f) },
                new PartyMemberSnapshot(1, AllyId, JobId.Pictomancer, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { Role = JobRole.RangedDps, PositionYalms = new Vector3(allyPos.X, 0f, allyPos.Y) }
            ];

            // Tether established with TetherElevateA, then broken via TetherBroken carrying TetherId == 0u and TargetObjectId == 0UL.
            Step(module, tracker, sink, 120_000L, ref frameIdx, new Vector2(95f, 95f), entities,
            [
                new CombatEvent(CombatEventKind.Tether, BossEntityId, TetherElevateA, 120_000L, 4, 1UL, TargetObjectId: AllyId),
                new CombatEvent(CombatEventKind.TetherBroken, BossEntityId, 0u, 120_100L, 4, 2UL, TargetObjectId: 0UL)
            ], party: party2);

            // Subsequent Elevate cast without explicit target must NOT fall back to the cleared stale ally tether!
            Step(module, tracker, sink, 121_000L, ref frameIdx, new Vector2(95f, 95f), entities,
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidElevate, 121_000L, 3, 3UL, TargetObjectId: BossEntityId)], party: party2);

            Assert.Equal(0, sink.Hazards.Length);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Headmarkers_ClawfulSpreadAndBiscuitMaker_SuppressDuplicatesAndEmitCorrectSemantics()
    {
        using var loaded = LoadM1NScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            var allyPos = new Vector2(108f, 100f);

            EntitySnapshot[] entities =
            [
                MakeNpc(BossEntityId, BossDataId, new Vector3(100f, 0f, 100f), CombatEntityCategory.Hostile, isTargetable: true, isHostile: true, hitboxRadius: 4f),
                MakeNpc(AllyId, 0u, new Vector3(allyPos.X, 0f, allyPos.Y), CombatEntityCategory.PartyMember, isTargetable: true)
            ];
            PartyMemberSnapshot[] party2 =
            [
                new PartyMemberSnapshot(0, LocalPlayerId, JobId.Paladin, 100, 200_000u, 200_000u, 10_000u, 10_000u, false) { Role = JobRole.Tank, PositionYalms = new Vector3(100f, 0f, 100f) },
                new PartyMemberSnapshot(1, AllyId, JobId.Sage, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { Role = JobRole.Healer, PositionYalms = new Vector3(allyPos.X, 0f, allyPos.Y) }
            ];

            // Biscuit Maker (37706) + Icon 218 on local tank: tracked as tankbuster, no self-dodge circle.
            Step(module, tracker, sink, 63_500L, ref frameIdx, new Vector2(100f, 100f), entities,
            [
                new CombatEvent(CombatEventKind.Headmarker, LocalPlayerId, IconBiscuitTb, 63_500L, 4, 1UL, TargetObjectId: LocalPlayerId),
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidBiscuitMaker, 63_510L, 3, 2UL, TargetObjectId: LocalPlayerId)
            ], party: party2);
            Assert.Contains(LocalPlayerId, sink.ActiveTankBusterTargetIds.ToArray());
            Assert.Equal(0, sink.Hazards.Length);

            // Grimalkin Gale (37695) + Icon 376 on ally: single 5y spread circle attributed to 37695 (no duplicate headmarker circle).
            module.ResetRun();
            tracker.Reset();
            Step(module, tracker, sink, 214_100L, ref frameIdx, new Vector2(100f, 100f), entities,
            [
                new CombatEvent(CombatEventKind.Headmarker, AllyId, IconGaleSpread, 214_100L, 4, 3UL, TargetObjectId: AllyId),
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, AidGrimalkinGaleSpread, 214_110L, 3, 4UL, TargetObjectId: AllyId)
            ], party: party2);
            Assert.Equal(1, sink.Hazards.Length);
            Assert.Equal(HazardKind.Circle, sink.Hazards[0].Kind);
            Assert.Equal(AidGrimalkinGaleSpread, sink.Hazards[0].ActionId);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }
}
