using System;
using System.IO;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Batch 1 持久危险区滚动短视界修复回归测试：
/// 验证持续地面/毒池/地砖、常驻无读条顺劈与不可穿行激光/风墙均使用长期视界（>= 60s），
/// 避免 SIPP 在 AftermathMaxWaitSec (2.2s) 内误输出无限 Wait。
/// </summary>
public sealed class Batch1RollingHazardRegressionTests
{
    private const ulong SelfPlayerId = 0x1000_0001UL;
    private const ulong AllyTankId = 0x1000_0002UL;
    private const ulong BossEntityId = 0x4000_0100UL;
    private const ulong HelperEntityId = 0x4000_0200UL;
    private static ulong _eventSeq = 1UL;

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

    private static EncounterScriptLoadResult CompileDutyScript(string dutyKey, string fileName, out string tempDir)
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"ae4_batch1_{dutyKey}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var path = Path.Combine(FindRepoRoot(), "data", "packs", "_official", "duties", dutyKey, "scripts", fileName);
        var loaded = new EncounterScriptCompiler().CompileFromFiles([path], tempDir);
        Assert.True(loaded.Succeeded, $"{dutyKey} compile failed: {loaded.ErrorSummary}");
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
            // Ignore transient temp cleanup failures.
        }
    }

    private static EntitySnapshot MakeEnemy(
        ulong id,
        uint dataId,
        Vector2 xz,
        float facingRad = 0f,
        ulong? targetId = null,
        byte eventState = 0) =>
        new(
            id, dataId, CombatEntityCategory.Hostile,
            new Vector3(xz.X, 0f, xz.Y), 3f, facingRad,
            false, false, null, null,
            true, true, false, true, 500_000u, 500_000u, 10_000u, 10_000u, targetId)
        {
            EventState = eventState
        };

    private static EntitySnapshot MakeAllyEntity(ulong id, Vector2 xz, JobRole role = JobRole.Tank) =>
        new(
            id, 0u, CombatEntityCategory.PartyMember,
            new Vector3(xz.X, 0f, xz.Y), 0.5f, 0f,
            false, false, null, null,
            true, false, false, true, 100_000u, 100_000u, 10_000u, 10_000u, null)
        {
            Role = role,
            ObjectKind = EntityObjectKind.Player
        };

    private static float StepModule(
        IEncounterScript script,
        uint territoryId,
        EncounterWorldTracker tracker,
        EncounterMechanicSink sink,
        long nowMs,
        ref ulong frameIdx,
        Vector2 playerXZ,
        Vector2 allyTankXZ,
        EntitySnapshot[] entities,
        CombatEvent[] events,
        out EncounterModule activeModule,
        JobRole playerRole = JobRole.MeleeDps)
    {
        var party = new PartyMemberSnapshot[]
        {
            new(0, AllyTankId, JobId.Paladin, 90, 100_000u, 100_000u, 10_000u, 10_000u, false)
            { Role = JobRole.Tank, PositionYalms = new Vector3(allyTankXZ.X, 0f, allyTankXZ.Y), HitboxRadiusYalms = 0.5f },
            new(1, SelfPlayerId, JobId.Samurai, 90, 80_000u, 80_000u, 10_000u, 10_000u, false)
            { Role = playerRole, PositionYalms = new Vector3(playerXZ.X, 0f, playerXZ.Y), HitboxRadiusYalms = 0.5f }
        };
        var player = new PlayerSnapshot(
            SelfPlayerId, JobId.Samurai, 90,
            new Vector3(playerXZ.X, 0f, playerXZ.Y), 0f,
            80_000u, 80_000u, 10_000u, 10_000u,
            false, false, null, null, false, true, BossEntityId)
        { Role = playerRole, HitboxRadiusYalms = 0.5f };

        var batch = new CombatEventBatch(
            Math.Max(0L, nowMs - 16L), nowMs,
            new EventLoss(EventLossKind.Complete, null), events);

        var frame = new CombatFrame(
            new CombatFrameHeader(nowMs, territoryId, frameIdx++),
            player,
            new CurrentTargetSnapshot(BossEntityId),
            party,
            entities,
            Array.Empty<StatusSnapshot>(),
            null,
            Array.Empty<ActionStateSnapshot>(),
            default,
            default,
            batch,
            default,
            default,
            default);

        activeModule = script is MultiBossEncounterScript multi
            ? multi.SyncActiveBoss(in frame)!
            : Assert.IsAssignableFrom<EncounterModule>(script);
        Assert.NotNull(activeModule);
        var world = tracker.ProcessFrame(in frame, activeModule);
        sink.BeginFrame(world.NowSec);
        activeModule.Update(in world);
        activeModule.Emit(in world, sink);
        return world.NowSec;
    }

    [Fact]
    public void D02TowerOfBabil_PersistentToadMiniSquaresAndBoundlessPain_UseLongHorizonAndPreventSippWait()
    {
        var loaded = CompileDutyScript("d02tower_of_babil", "D02towerOfBabilEncounterScript.cs", out var tempDir);
        try
        {
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            ulong frameIdx = 1UL;
            var lugaeCenter = new Vector2(221f, 306f);
            var toadSquare = new Vector2(213f, 306f);

            // Trigger Lugae Downpour (25333u) cast finish -> emits persistent Toad & Mini 4x4 squares.
            var nowSec = StepModule(
                loaded.Script!, 969u, tracker, sink, 10_000L, ref frameIdx,
                toadSquare, lugaeCenter + new Vector2(0f, -5f),
                [MakeEnemy(BossEntityId, 0x33FAu, lugaeCenter, targetId: AllyTankId), MakeAllyEntity(AllyTankId, lugaeCenter + new Vector2(0f, -5f))],
                [new CombatEvent(CombatEventKind.CastFinished, BossEntityId, 25333u, 10_000L, 1, _eventSeq++)],
                out var lugaeModule);

            Assert.True(sink.Hazards.Length >= 2, $"Expected at least 2 floor square hazards, got {sink.Hazards.Length}.");
            for (var i = 0; i < sink.Hazards.Length; i++)
            {
                Assert.True(
                    sink.Hazards[i].EndSec >= nowSec + 60f,
                    $"Expected Lugae persistent square hazard EndSec >= {nowSec + 60f}, got {sink.Hazards[i].EndSec}.");
            }

            // Verify SIPP immediately moves the player out of ToadSquare instead of waiting.
            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(lugaeModule.CurrentBounds.ToArenaBounds());
            var combatValue = CombatValueField.CreateMelee(lugaeCenter, 3.5f, 0f, PositionalSide.Any, meleeReachYalms: 2.5f);
            var goal = GoalSpec.CreateMeleeTargetRing(lugaeCenter, 1.5f, 6.0f);
            var playerState = new SolverPlayerState { Position = toadSquare, MoveSpeedYalmsPerSec = 6.0f };
            var cfg = SolverConfig.Default;
            var res = solver.Solve(
                ws, in domain, sink.Hazards, HardConstraintBuffer.FromGoal(in goal),
                in combatValue, in playerState, nowSec, in cfg,
                ReadOnlySpan<HazardPrimitive>.Empty, MobilityOptionBuffer.Empty);

            Assert.True(res.NeedsMove, "Expected player inside persistent Toad square to move out immediately.");
            Assert.False(res.HasSippWait, "Expected solver not to emit SIPP Wait for persistent Toad/Mini squares.");
            Assert.True(res.TargetMinHazardSdf >= 0f, $"Expected safe target outside squares, got minSdf={res.TargetMinHazardSdf:F3}.");

            // Trigger Anima Boundless Pain (26229u) -> emits persistent center circle + rect hazards.
            loaded.Script!.ResetRun();
            tracker.Reset();
            var animaCenter = new Vector2(0f, -180f);
            nowSec = StepModule(
                loaded.Script!, 969u, tracker, sink, 20_000L, ref frameIdx,
                animaCenter + new Vector2(0f, 15f), animaCenter + new Vector2(0f, -5f),
                [MakeEnemy(BossEntityId, 0x33FDu, animaCenter, targetId: AllyTankId)],
                [new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, 26229u, 20_000L, 1, _eventSeq++)],
                out _);

            Assert.Equal(2, sink.Hazards.Length);
            for (var i = 0; i < sink.Hazards.Length; i++)
            {
                Assert.True(
                    sink.Hazards[i].EndSec >= nowSec + 60f,
                    $"Expected Anima Boundless Pain hazard EndSec >= {nowSec + 60f}, got {sink.Hazards[i].EndSec}.");
            }
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void D12MatoyasRelict_BarbequePersistentWestZone_UsesLongHorizonAndPreventsSippWait()
    {
        var loaded = CompileDutyScript("d12matoyas_relict", "D12matoyasRelictEncounterScript.cs", out var tempDir);
        try
        {
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            ulong frameIdx = 1UL;
            var center = Vector2.Zero;
            var westPos = new Vector2(-15f, 0f);

            var nowSec = StepModule(
                loaded.Script!, 933u, tracker, sink, 15_000L, ref frameIdx,
                westPos, center,
                [MakeEnemy(BossEntityId, 0x300Bu, center, targetId: AllyTankId)],
                [new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 15_000L, 1, _eventSeq++, AuxiliaryValue: 0x10u)],
                out var module);

            var westHazard = Assert.Single(sink.Hazards.ToArray(), h => h.ActionId == 22821u);
            Assert.True(westHazard.EndSec >= nowSec + 60f, $"Expected Barbeque west hazard EndSec >= {nowSec + 60f}, got {westHazard.EndSec}.");

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(module.CurrentBounds.ToArenaBounds());
            var combatValue = CombatValueField.CreateMelee(center, 3.5f, 0f, PositionalSide.Any, meleeReachYalms: 2.5f);
            var playerState = new SolverPlayerState { Position = westPos, MoveSpeedYalmsPerSec = 6.0f };
            var cfg = SolverConfig.Default;
            var res = solver.Solve(
                ws, in domain, sink.Hazards, HardConstraintBuffer.Empty,
                in combatValue, in playerState, nowSec, in cfg,
                ReadOnlySpan<HazardPrimitive>.Empty, MobilityOptionBuffer.Empty);

            Assert.True(res.NeedsMove, "Expected player inside persistent Barbeque furnace zone to move out immediately.");
            Assert.False(res.HasSippWait, "Expected solver not to emit SIPP Wait for persistent Barbeque west hazard.");
            Assert.True(res.TargetMinHazardSdf >= 0f, $"Expected safe target outside west zone, got minSdf={res.TargetMinHazardSdf:F3}.");
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void DeepDungeon563_PersistentVoidzoneActor_UsesLongHorizonAndPreventsSippWait()
    {
        var loaded = CompileDutyScript("deepdungeon_563", "Deepdungeon563EncounterScript.cs", out var tempDir);
        try
        {
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            ulong frameIdx = 1UL;
            var arenaCenter = new Vector2(-300f, -236.8f);
            var voidzonePos = arenaCenter + new Vector2(4f, 0f);
            var playerPos = arenaCenter + new Vector2(12f, 0f);

            var nowSec = StepModule(
                loaded.Script!, 563u, tracker, sink, 12_000L, ref frameIdx,
                playerPos, arenaCenter + new Vector2(0f, -5f),
                [
                    MakeEnemy(BossEntityId, 0x1815u, arenaCenter, targetId: AllyTankId),
                    MakeEnemy(HelperEntityId, 0x1E8D9Bu, voidzonePos, eventState: 0)
                ],
                Array.Empty<CombatEvent>(),
                out var module);

            var vz = Assert.Single(sink.Hazards.ToArray(), h => h.ActionId == 6427u);
            Assert.True(vz.EndSec >= nowSec + 60f, $"Expected deepdungeon_563 voidzone EndSec >= {nowSec + 60f}, got {vz.EndSec}.");

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(module.CurrentBounds.ToArenaBounds());
            var combatValue = CombatValueField.CreateMelee(arenaCenter, 3.5f, 0f, PositionalSide.Any, meleeReachYalms: 2.5f);
            var goal = GoalSpec.CreateMeleeTargetRing(arenaCenter, 1.5f, 6.0f);
            var playerState = new SolverPlayerState { Position = playerPos, MoveSpeedYalmsPerSec = 6.0f };
            var cfg = SolverConfig.Default;
            var res = solver.Solve(
                ws, in domain, [vz], HardConstraintBuffer.FromGoal(in goal),
                in combatValue, in playerState, nowSec, in cfg,
                ReadOnlySpan<HazardPrimitive>.Empty, MobilityOptionBuffer.Empty);

            Assert.True(res.NeedsMove, "Expected melee player outside voidzone to route around it toward boss.");
            Assert.False(res.HasSippWait, "Expected solver not to wait for a persistent voidzone to disappear.");
            Assert.True(res.TargetMinHazardSdf >= 0f, $"Expected safe target outside voidzone, got minSdf={res.TargetMinHazardSdf:F3}.");
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void D15Xelphatol_PersistentNonCastCleave_UsesLongHorizonAndContinuousAvoidance()
    {
        var loaded = CompileDutyScript("d15xelphatol", "D15xelphatolEncounterScript.cs", out var tempDir);
        try
        {
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            ulong frameIdx = 1UL;
            var bossPos = new Vector2(245.28799f, 13.62114f);
            var tankPos = bossPos + new Vector2(0f, 4f);
            var playerPos = bossPos + new Vector2(0f, 12f);

            var nowSec = StepModule(
                loaded.Script!, 572u, tracker, sink, 10_000L, ref frameIdx,
                playerPos, tankPos,
                [
                    MakeEnemy(BossEntityId, 0x179Fu, bossPos, targetId: AllyTankId),
                    MakeAllyEntity(AllyTankId, tankPos)
                ],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, 6609u, 10_000L, 1, _eventSeq++)],
                out var module);

            var cleave = Assert.Single(sink.Hazards.ToArray(), h => h.ActionId == 6609u);
            Assert.True(cleave.EndSec >= nowSec + 60f, $"Expected persistent cleave EndSec >= {nowSec + 60f}, got {cleave.EndSec}.");
            Assert.True(cleave.IsContinuousAvoidance, "Expected persistent non-cast cleave to opt in to IsContinuousAvoidance.");

            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(module.CurrentBounds.ToArenaBounds());
            var combatValue = CombatValueField.CreateMelee(bossPos, 3.5f, 0f, PositionalSide.Any, meleeReachYalms: 2.5f);
            var goal = GoalSpec.CreateMeleeTargetRing(bossPos, 1.5f, 6.0f);
            var playerState = new SolverPlayerState { Position = playerPos, MoveSpeedYalmsPerSec = 6.0f };
            var cfg = SolverConfig.Default;
            var res = solver.Solve(
                ws, in domain, [cleave], HardConstraintBuffer.FromGoal(in goal),
                in combatValue, in playerState, nowSec, in cfg,
                ReadOnlySpan<HazardPrimitive>.Empty, MobilityOptionBuffer.Empty);

            Assert.True(res.NeedsMove, "Expected melee player to flank around persistent cleave into melee range.");
            Assert.False(res.HasSippWait, "Expected solver not to emit SIPP Wait for persistent continuous cleave.");
            Assert.True(res.TargetMinHazardSdf >= 0f, $"Expected safe flanking target, got minSdf={res.TargetMinHazardSdf:F3}.");
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void E06Garuda_And_C010Trash_PersistentWalls_UseLongHorizonAndBlinkBarrier()
    {
        var garudaLoaded = CompileDutyScript("e06garuda", "E06garudaEncounterScript.cs", out var garudaTempDir);
        var c010Loaded = CompileDutyScript("c010trash", "C010trashEncounterScript.cs", out var c010TempDir);
        try
        {
            // 1. E06 Garuda Vacuum Slice post-cast wind wall.
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            ulong frameIdx = 1UL;
            var center = new Vector2(100f, 100f);

            StepModule(
                garudaLoaded.Script!, 903u, tracker, sink, 10_000L, ref frameIdx,
                center + new Vector2(6f, 0f), center + new Vector2(-6f, 0f),
                [MakeEnemy(BossEntityId, 0x2CFFu, center, facingRad: 0f, targetId: AllyTankId)],
                [new CombatEvent(CombatEventKind.CastStarted, BossEntityId, 19413u, 10_000L, 1, _eventSeq++)],
                out _);

            // Advance past cast end (nowSec = 15s > castEndSec = 13s) so persistent wind wall branch executes.
            var nowSec = StepModule(
                garudaLoaded.Script!, 903u, tracker, sink, 15_000L, ref frameIdx,
                center + new Vector2(6f, 0f), center + new Vector2(-6f, 0f),
                [MakeEnemy(BossEntityId, 0x2CFFu, center, facingRad: 0f, targetId: AllyTankId)],
                Array.Empty<CombatEvent>(),
                out _);

            var windWall = Assert.Single(sink.Hazards.ToArray(), h => h.ActionId == 19413u);
            Assert.True(windWall.EndSec >= nowSec + 60f, $"Expected E06 wind wall EndSec >= {nowSec + 60f}, got {windWall.EndSec}.");
            Assert.True(windWall.BlinkBarrier.IsDefined, "Expected E06 wind wall to retain BlinkBarrier.");
            Assert.True(windWall.BlinkBarrier.EndSec >= nowSec + 60f, $"Expected E06 BlinkBarrier EndSec >= {nowSec + 60f}, got {windWall.BlinkBarrier.EndSec}.");

            // 2. C010Trash Shadowcaster Cryptic Flames laser wall.
            tracker.Reset();
            var shadowCenter = new Vector2(289f, -105f);
            var laserPos = shadowCenter + new Vector2(0f, -15f);
            nowSec = StepModule(
                c010Loaded.Script!, 1075u, tracker, sink, 20_000L, ref frameIdx,
                shadowCenter + new Vector2(5f, 0f), shadowCenter + new Vector2(-5f, 0f),
                [
                    MakeEnemy(BossEntityId, 0x39E1u, shadowCenter, targetId: AllyTankId),
                    MakeEnemy(HelperEntityId, 0x39E5u, laserPos, facingRad: 0f)
                ],
                [new CombatEvent(CombatEventKind.StatusApplied, HelperEntityId, 2397u, 20_000L, 1, _eventSeq++, TargetObjectId: HelperEntityId, AuxiliaryValue: 0x1C1u)],
                out _);

            var laserWall = Assert.Single(sink.Hazards.ToArray(), h => h.Id == HazardSpec.InstanceId(30410u, HelperEntityId));
            Assert.True(laserWall.EndSec >= nowSec + 60f, $"Expected Shadowcaster laser wall EndSec >= {nowSec + 60f}, got {laserWall.EndSec}.");
            Assert.True(laserWall.BlinkBarrier.IsDefined, "Expected Shadowcaster laser wall to define BlinkBarrier.");
            Assert.True(laserWall.BlinkBarrier.EndSec >= nowSec + 60f, $"Expected Shadowcaster BlinkBarrier EndSec >= {nowSec + 60f}, got {laserWall.BlinkBarrier.EndSec}.");
        }
        finally
        {
            TryDeleteTempDir(garudaTempDir);
            TryDeleteTempDir(c010TempDir);
        }
    }
}
