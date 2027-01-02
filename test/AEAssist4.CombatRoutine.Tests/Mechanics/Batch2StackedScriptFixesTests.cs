using System;
using System.IO;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Batch 2 堆叠脚本修复回归测试：覆盖 M2S 零 ID 事件防误清、持久静止危险区长时域 EndSec、
/// 多施法者 OnCastFinished 按 CasterId 精准移除以及施法驱动危险区显式 ActionId 归因。
/// </summary>
public sealed class Batch2StackedScriptFixesTests
{
    private const ulong Player1Id = 0x1000_0001UL;
    private const ulong Player2Id = 0x1000_0002UL;
    private const ulong BossId = 0x4000_0001UL;
    private const ulong Helper1Id = 0x4000_0101UL;
    private const ulong Helper2Id = 0x4000_0102UL;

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

    private static EncounterScriptLoadResult LoadDutyScript(string dutyKey, out string tempDir)
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"ae4_b2_{dutyKey}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var scriptsDir = Path.Combine(FindRepoRoot(), "data", "packs", "_official", "duties", dutyKey, "scripts");
        var files = Directory.GetFiles(scriptsDir, "*.cs", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);
        var loaded = new EncounterScriptCompiler().CompileFromFiles(files, tempDir);
        Assert.True(loaded.Succeeded, $"{dutyKey} script compile failed: {loaded.ErrorSummary}");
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

    private static EncounterWorldView MakeWorld(
        float nowSec,
        uint territoryId,
        EncounterActor player,
        EncounterActor[] party,
        EncounterActor[] actors,
        ArenaBoundsSpec arena,
        EncounterActor primaryBoss = default,
        bool hasPrimaryBoss = false)
    {
        return new EncounterWorldView
        {
            NowSec = nowSec,
            TerritoryId = territoryId,
            Player = player,
            PlayerSlot = player.PartySlot >= 0 ? player.PartySlot : 0,
            HasPrimaryBoss = hasPrimaryBoss,
            PrimaryBoss = primaryBoss,
            Party = party,
            Actors = actors,
            Statuses = [],
            Arena = arena
        };
    }

    private static EncounterMechanicSink RunEmit(EncounterModule module, in EncounterWorldView world)
    {
        var sink = new EncounterMechanicSink();
        sink.BeginFrame(world.NowSec);
        module.Update(in world);
        module.Emit(in world, sink);
        return sink;
    }

    private static EncounterModule ActivateBossModule(MultiBossEncounterScript multi, uint territoryId, uint bossDataId, Vector2 bossPosXZ)
    {
        var player = new PlayerSnapshot(
            Player1Id, JobId.Paladin, 100,
            new Vector3(bossPosXZ.X, 0f, bossPosXZ.Y + 5f), 0f,
            100_000u, 100_000u, 10_000u, 10_000u,
            false, false, null, null, false, true, BossId)
        { Role = JobRole.Tank, HitboxRadiusYalms = 0.5f };

        EntitySnapshot[] entities =
        [
            new EntitySnapshot(
                BossId, bossDataId, CombatEntityCategory.Hostile,
                new Vector3(bossPosXZ.X, 0f, bossPosXZ.Y), 3f, 0f,
                false, false, null, null,
                true, true, false, true, 500_000u, 500_000u, 10_000u, 10_000u, Player1Id)
        ];

        var frame = new CombatFrame(
            new CombatFrameHeader(1_000L, territoryId, 1UL),
            player,
            new CurrentTargetSnapshot(BossId),
            Array.Empty<PartyMemberSnapshot>(),
            entities,
            Array.Empty<StatusSnapshot>(),
            null,
            Array.Empty<ActionStateSnapshot>(),
            default,
            default,
            new CombatEventBatch(984L, 1_000L, new EventLoss(EventLossKind.Complete, null), Array.Empty<CombatEvent>()),
            default,
            default,
            default);

        var active = multi.SyncActiveBoss(in frame);
        Assert.NotNull(active);
        return active!;
    }

    [Fact]
    public void M2s_PoisonSting_ZeroTargetIdEventCast_PreservesActiveBaits()
    {
        var loaded = LoadDutyScript("m2s", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);

            var boss = new EncounterActor { EntityId = BossId, DataId = 0x422Du, PositionYalms = new Vector3(100f, 0f, 100f) };
            var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, Role = JobRole.Tank, PositionYalms = new Vector3(100f, 0f, 95f) };
            var p2 = new EncounterActor { EntityId = Player2Id, IsPlayer = true, PartySlot = 1, Role = JobRole.Healer, PositionYalms = new Vector3(108f, 0f, 100f) };
            EncounterActor[] party = [p1, p2];
            EncounterActor[] actors = [boss, p1, p2];

            // Apply Poison Sting headmarker (234u) to both players.
            module.DispatchEventIcon(in p1, 234u, Player1Id, 10f);
            module.DispatchEventIcon(in p2, 234u, Player2Id, 10f);

            // A zero-TargetEntityId PoisonStingAoe (37267u) event must NOT wipe active baits.
            module.DispatchEventCast(in boss, new ActorCastInfo { ActionId = 37267u, TargetEntityId = 0UL }, 11f);

            var sink1 = RunEmit(module, MakeWorld(11.5f, 1228u, p1, party, actors, module.CurrentBounds, boss, hasPrimaryBoss: true));
            Assert.True(sink1.HasGoal, "Expected Player1 Poison Sting edge-drop goal to survive zero-TargetEntityId OnEventCast.");
            var hasAllyBaitHazard = false;
            for (var i = 0; i < sink1.Hazards.Length; i++)
            {
                if (sink1.Hazards[i].ActionId == 37267u && sink1.Hazards[i].OwnerEntityId == Player2Id)
                    hasAllyBaitHazard = true;
            }
            Assert.True(hasAllyBaitHazard, "Expected Player2 Poison Sting bait hazard to survive zero-TargetEntityId OnEventCast.");

            // Targeted resolution for Player1 removes only Player1; Player2's bait remains active.
            module.DispatchEventCast(in boss, new ActorCastInfo { ActionId = 37267u, TargetEntityId = Player1Id }, 12f);
            var sink2 = RunEmit(module, MakeWorld(12.5f, 1228u, p1, party, actors, module.CurrentBounds, boss, hasPrimaryBoss: true));
            Assert.False(sink2.HasGoal);
            var p2StillPresent = false;
            for (var i = 0; i < sink2.Hazards.Length; i++)
            {
                if (sink2.Hazards[i].ActionId == 37267u && sink2.Hazards[i].OwnerEntityId == Player2Id)
                    p2StillPresent = true;
            }
            Assert.True(p2StillPresent, "Expected Player2 Poison Sting bait to remain after Player1 resolves.");

            // Targeted resolution for Player2 removes Player2's bait.
            module.DispatchEventCast(in boss, new ActorCastInfo { ActionId = 37267u, TargetEntityId = Player2Id }, 13f);
            var sink3 = RunEmit(module, MakeWorld(13.5f, 1228u, p1, party, actors, module.CurrentBounds, boss, hasPrimaryBoss: true));
            for (var i = 0; i < sink3.Hazards.Length; i++)
                Assert.False(sink3.Hazards[i].ActionId == 37267u && sink3.Hazards[i].OwnerEntityId == Player2Id);
        }
        finally
        {
            loaded.Dispose();
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void PersistentStationaryHazards_UseLongHorizonEndSec()
    {
        // 1) d13paglthan: KanRhai stationary cross beams use long horizon EndSec.
        {
            var loaded = LoadDutyScript("d13paglthan", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
                var bossCenter = new Vector2(796.65f, -97.55f);
                var module = ActivateBossModule(multi, 938u, 0x316Au, bossCenter);
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x316Au, PositionYalms = new Vector3(bossCenter.X, 0f, bossCenter.Y) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(bossCenter.X, 0f, bossCenter.Y + 5f) };

                module.DispatchEventCast(in boss, new ActorCastInfo { ActionId = 23377u }, 10f);
                var sink = RunEmit(module, MakeWorld(11f, 938u, p1, [p1], [boss, p1], module.CurrentBounds, boss, hasPrimaryBoss: true));

                var found = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].ActionId == 23376u)
                    {
                        found = true;
                        Assert.True(sink.Hazards[i].EndSec >= 11f + 1000f, $"Expected long horizon EndSec for Kan Rhai beam, got {sink.Hazards[i].EndSec}");
                    }
                }
                Assert.True(found, "Expected Kan Rhai stationary cross beam hazard.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 2) m8s: stationary Font of Wind/Earth Aether orbs use long horizon EndSec.
        {
            var loaded = LoadDutyScript("m8s", out var tempDir);
            try
            {
                var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(100f, 0f, 105f) };
                var orb = new EncounterActor { EntityId = Helper1Id, DataId = 0x4755u, PositionYalms = new Vector3(106f, 0f, 100f) };

                var sink = RunEmit(module, MakeWorld(20f, 1263u, p1, [p1], [p1, orb], module.CurrentBounds));

                var found = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].OwnerEntityId == Helper1Id && sink.Hazards[i].Kind == HazardKind.Circle)
                    {
                        found = true;
                        Assert.True(sink.Hazards[i].EndSec >= 20f + 1000f, $"Expected long horizon EndSec for M8S stationary orb, got {sink.Hazards[i].EndSec}");
                    }
                }
                Assert.True(found, "Expected M8S stationary aether orb avoidance hazard.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 3) d09drowned_city_of_skalla: persistent WaterPuddles EventObj uses long horizon EndSec.
        {
            var loaded = LoadDutyScript("d09drowned_city_of_skalla", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
                var center = new Vector2(-220f, 4f);
                var module = ActivateBossModule(multi, 1172u, 0x1FABu, center);
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x1FABu, PositionYalms = new Vector3(center.X, 0f, center.Y) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(center.X, 0f, center.Y + 5f) };
                var puddle = new EncounterActor { EntityId = Helper1Id, DataId = 0x1EA7D5u, PositionYalms = new Vector3(center.X + 4f, 0f, center.Y), EventState = 0 };

                var sink = RunEmit(module, MakeWorld(15f, 1172u, p1, [p1], [boss, p1, puddle], module.CurrentBounds, boss, hasPrimaryBoss: true));

                var found = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].OwnerEntityId == Helper1Id && sink.Hazards[i].Kind == HazardKind.Circle)
                    {
                        found = true;
                        Assert.True(sink.Hazards[i].EndSec >= 15f + 1000f, $"Expected long horizon EndSec for Skalla WaterPuddle, got {sink.Hazards[i].EndSec}");
                    }
                }
                Assert.True(found, "Expected Skalla WaterPuddle hazard.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 4) un5: persistent P3 DoomPuddle uses long horizon EndSec.
        {
            var loaded = LoadDutyScript("un5", out var tempDir);
            try
            {
                var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x4DDEu, PositionYalms = new Vector3(0f, 0f, -15f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(0f, 0f, 5f) };
                var doomPuddle = new EncounterActor { EntityId = Helper1Id, DataId = 0x1EA7E9u, PositionYalms = new Vector3(0f, 0f, -15f), EventState = 0 };

                var sink = RunEmit(module, MakeWorld(30f, 1372u, p1, [p1], [boss, p1, doomPuddle], module.CurrentBounds, boss, hasPrimaryBoss: true));

                var found = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].ActionId == 50293u && sink.Hazards[i].Kind == HazardKind.Circle)
                    {
                        found = true;
                        Assert.True(sink.Hazards[i].EndSec >= 30f + 1000f, $"Expected long horizon EndSec for Un5 DoomPuddle, got {sink.Hazards[i].EndSec}");
                    }
                }
                Assert.True(found, "Expected Un5 P3 DoomPuddle hazard.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }
    }

    [Fact]
    public void MultiCasterOnCastFinished_RemovesOnlyFinishingCaster()
    {
        // 1) ba1art BA3AbsoluteVirtue: AstralUmbralRays preserves second ray caster + sets ActionId.
        {
            var loaded = LoadDutyScript("ba1art", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
                var module = ActivateBossModule(multi, 827u, 0x25DCu, new Vector2(-175f, 314f));
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x25DCu, PositionYalms = new Vector3(-175f, 0f, 314f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(-175f, 0f, 320f) };
                var h1 = new EncounterActor { EntityId = Helper1Id, PositionYalms = new Vector3(-180f, 0f, 314f) };
                var h2 = new EncounterActor { EntityId = Helper2Id, PositionYalms = new Vector3(-170f, 0f, 314f) };

                module.DispatchCastStarted(in h1, new ActorCastInfo { ActionId = 14222u, HasLocation = true, LocationXZ = new Vector2(-180f, 314f), EndSec = 18f }, 10f);
                module.DispatchCastStarted(in h2, new ActorCastInfo { ActionId = 14221u, HasLocation = true, LocationXZ = new Vector2(-170f, 314f), EndSec = 20f }, 11f);
                module.DispatchCastFinished(in h1, new ActorCastInfo { ActionId = 14222u }, 18f);

                var sink = RunEmit(module, MakeWorld(18.5f, 827u, p1, [p1], [boss, p1, h2], module.CurrentBounds, boss, hasPrimaryBoss: true));
                var hasH2 = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    Assert.NotEqual(14222u, sink.Hazards[i].ActionId);
                    if (sink.Hazards[i].ActionId == 14221u && sink.Hazards[i].OwnerEntityId == Helper2Id)
                        hasH2 = true;
                }
                Assert.True(hasH2, "Expected second AstralUmbralRays caster hazard (14221u) to remain after first caster finishes.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 2) ex71: DivideAndConquer preserves second line when first finishes.
        {
            var loaded = LoadDutyScript("ex71", out var tempDir);
            try
            {
                var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x4677u, PositionYalms = new Vector3(100f, 0f, 80f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(100f, 0f, 100f) };

                module.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 30505u, RotationRad = 0f, EndSec = 15f }, 10f);
                module.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 30505u, RotationRad = 1.0f, EndSec = 17f }, 11f);
                module.DispatchCastFinished(in boss, new ActorCastInfo { ActionId = 30505u, RotationRad = 0f }, 15f);

                var sink = RunEmit(module, MakeWorld(15.5f, 1243u, p1, [p1], [boss, p1], module.CurrentBounds, boss, hasPrimaryBoss: true));
                var remainingCount = 0;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].ActionId == 30505u)
                    {
                        remainingCount++;
                        Assert.InRange(sink.Hazards[i].FacingRadians, 0.9f, 1.1f);
                    }
                }
                Assert.Equal(1, remainingCount);
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 3) d11meso_terminal: Keraunography preserves second helper rect when first finishes.
        {
            var loaded = LoadDutyScript("d11meso_terminal", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
                var module = ActivateBossModule(multi, 1292u, 0x48BEu, new Vector2(0f, 0f));
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x48BEu, PositionYalms = Vector3.Zero };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(0f, 0f, 5f) };
                var h1 = new EncounterActor { EntityId = Helper1Id, PositionYalms = new Vector3(-10f, 0f, -20f) };
                var h2 = new EncounterActor { EntityId = Helper2Id, PositionYalms = new Vector3(10f, 0f, -20f) };

                module.DispatchCastStarted(in h1, new ActorCastInfo { ActionId = 43813u, RotationRad = 0f, EndSec = 14f }, 10f);
                module.DispatchCastStarted(in h2, new ActorCastInfo { ActionId = 43813u, RotationRad = 0f, EndSec = 16f }, 12f);
                module.DispatchCastFinished(in h1, new ActorCastInfo { ActionId = 45176u, RotationRad = 0f }, 17f);

                var sink = RunEmit(module, MakeWorld(17.2f, 1292u, p1, [p1], [boss, p1, h2], module.CurrentBounds, boss, hasPrimaryBoss: true));
                var remainingCount = 0;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].ActionId == 45176u)
                    {
                        remainingCount++;
                        Assert.InRange(sink.Hazards[i].Origin.X, 9.5f, 10.5f);
                    }
                }
                Assert.Equal(1, remainingCount);
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 4) t_x6fe_1295: ChokingGrasp preserves second Icy Hand when first finishes.
        {
            var loaded = LoadDutyScript("t_x6fe_1295", out var tempDir);
            try
            {
                var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x48FBu, PositionYalms = new Vector3(100f, 0f, 100f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(100f, 0f, 105f) };
                var hand1 = new EncounterActor { EntityId = Helper1Id, DataId = 0x4903u, PositionYalms = new Vector3(95f, 0f, 95f), FacingRad = 0f };
                var hand2 = new EncounterActor { EntityId = Helper2Id, DataId = 0x4903u, PositionYalms = new Vector3(105f, 0f, 95f), FacingRad = 0f };

                module.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 44521u, EndSec = 14f }, 10f);
                module.DispatchActorCreated(in hand1, 10.5f);
                module.DispatchActorCreated(in hand2, 11.0f);
                module.DispatchCastFinished(in hand1, new ActorCastInfo { ActionId = 44523u }, 23.5f);

                var sink = RunEmit(module, MakeWorld(23.6f, 1295u, p1, [p1], [boss, p1], module.CurrentBounds, boss, hasPrimaryBoss: true));
                var remainingCount = 0;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].ActionId == 44523u)
                    {
                        remainingCount++;
                        Assert.InRange(sink.Hazards[i].Origin.X, 104.5f, 105.5f);
                    }
                }
                Assert.Equal(1, remainingCount);
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 5) v1merchantstale: BigWave (AquaBall1) & WillOfTheUnderworldRocks preserve second caster.
        {
            var loaded = LoadDutyScript("v1merchantstale", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);

                // Boss 4: Darya (0x4A8F) BigWaveComponent AquaBall1 (45787u)
                var darya = ActivateBossModule(multi, 1315u, 0x4A8Fu, new Vector2(375f, 530f));
                var bDarya = new EncounterActor { EntityId = BossId, DataId = 0x4A8Fu, PositionYalms = new Vector3(375f, 0f, 530f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(375f, 0f, 535f) };
                var ball1 = new EncounterActor { EntityId = Helper1Id, PositionYalms = new Vector3(370f, 0f, 530f) };
                var ball2 = new EncounterActor { EntityId = Helper2Id, PositionYalms = new Vector3(380f, 0f, 530f) };

                darya.DispatchCastStarted(in ball1, new ActorCastInfo { ActionId = 45787u, HasLocation = true, LocationXZ = new Vector2(370f, 530f), EndSec = 17f }, 10f);
                darya.DispatchCastStarted(in ball2, new ActorCastInfo { ActionId = 45787u, HasLocation = true, LocationXZ = new Vector2(380f, 530f), EndSec = 19f }, 11f);
                darya.DispatchCastFinished(in ball1, new ActorCastInfo { ActionId = 45787u }, 17f);

                var sink1 = RunEmit(darya, MakeWorld(17.2f, 1315u, p1, [p1], [bDarya, p1], darya.CurrentBounds, bDarya, hasPrimaryBoss: true));
                var aquaCount = 0;
                for (var i = 0; i < sink1.Hazards.Length; i++)
                {
                    if (sink1.Hazards[i].ActionId == 45787u)
                    {
                        aquaCount++;
                        Assert.InRange(sink1.Hazards[i].Origin.X, 379.5f, 380.5f);
                    }
                }
                Assert.Equal(1, aquaCount);

                // Boss 5: LoneSwordmaster (0x4B12) WillOfTheUnderworldRocks (46615u)
                var sword = ActivateBossModule(multi, 1315u, 0x4B12u, new Vector2(170f, -815f));
                var bSword = new EncounterActor { EntityId = BossId, DataId = 0x4B12u, PositionYalms = new Vector3(170f, 0f, -815f) };
                var r1 = new EncounterActor { EntityId = Helper1Id, PositionYalms = new Vector3(150f, 0f, -820f) };
                var r2 = new EncounterActor { EntityId = Helper2Id, PositionYalms = new Vector3(150f, 0f, -810f) };

                sword.DispatchCastStarted(in r1, new ActorCastInfo { ActionId = 46615u, RotationRad = 1.57f, EndSec = 18f }, 10f);
                sword.DispatchCastStarted(in r2, new ActorCastInfo { ActionId = 46615u, RotationRad = 1.57f, EndSec = 20f }, 11f);
                sword.DispatchCastFinished(in r1, new ActorCastInfo { ActionId = 46615u }, 18f);

                var sink2 = RunEmit(sword, MakeWorld(18.2f, 1315u, p1, [p1], [bSword, p1], sword.CurrentBounds, bSword, hasPrimaryBoss: true));
                var rockRectCount = 0;
                for (var i = 0; i < sink2.Hazards.Length; i++)
                {
                    if (sink2.Hazards[i].ActionId == 46615u)
                    {
                        rockRectCount++;
                        Assert.InRange(sink2.Hazards[i].Origin.Y, -810.5f, -809.5f);
                    }
                }
                Assert.Equal(1, rockRectCount);
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 6) v1sildihnsubterrane: GeryonExplosion preserves second powder keg when first finishes.
        {
            var loaded = LoadDutyScript("v1sildihnsubterrane", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
                var geryon = ActivateBossModule(multi, 1069u, 0x398Bu, new Vector2(183f, 177f));
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x398Bu, PositionYalms = new Vector3(183f, 0f, 177f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(183f, 0f, 182f) };
                var kegRed = new EncounterActor { EntityId = Helper1Id, DataId = 0x398Cu, PositionYalms = new Vector3(173f, 0f, 167f) };
                var kegBlue = new EncounterActor { EntityId = Helper2Id, DataId = 0x39C9u, PositionYalms = new Vector3(193f, 0f, 187f) };

                geryon.DispatchActorCreated(in kegRed, 10f);
                geryon.DispatchActorCreated(in kegBlue, 12f);
                geryon.DispatchCastFinished(in kegRed, new ActorCastInfo { ActionId = 29908u }, 24f);

                var sink = RunEmit(geryon, MakeWorld(24.2f, 1069u, p1, [p1], [boss, p1], geryon.CurrentBounds, boss, hasPrimaryBoss: true));
                var blueFound = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    Assert.NotEqual(29908u, sink.Hazards[i].ActionId);
                    if (sink.Hazards[i].ActionId == 29909u && sink.Hazards[i].Kind == HazardKind.Donut)
                        blueFound = true;
                }
                Assert.True(blueFound, "Expected second Geryon powder keg (29909u donut) to remain after first finishes.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }
    }

    [Fact]
    public void CastDrivenHazards_EmitExplicitActionIds()
    {
        // 1) d06aetherochemical_research_facility: CircleOfFlamesComponent emits ActionId 4332u.
        {
            var loaded = LoadDutyScript("d06aetherochemical_research_facility", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
                var module = ActivateBossModule(multi, 1110u, 0xE9Au, new Vector2(248f, 272f));
                var boss = new EncounterActor { EntityId = BossId, DataId = 0xE9Au, PositionYalms = new Vector3(248f, 0f, 272f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(248f, 0f, 277f) };
                var p2 = new EncounterActor { EntityId = Player2Id, IsPlayer = true, PartySlot = 1, PositionYalms = new Vector3(254f, 0f, 272f) };

                module.DispatchCastFinished(in boss, new ActorCastInfo { ActionId = 4331u }, 10f);
                var sink = RunEmit(module, MakeWorld(11f, 1110u, p1, [p1, p2], [boss, p1, p2], module.CurrentBounds, boss, hasPrimaryBoss: true));

                var found = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].OwnerEntityId == Player2Id)
                    {
                        found = true;
                        Assert.Equal(4332u, sink.Hazards[i].ActionId);
                    }
                }
                Assert.True(found, "Expected CircleOfFlames ally spread hazard with ActionId 4332u.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 2) deepdungeon_563: HintsComponent emits explicit ActionId 6429u.
        {
            var loaded = LoadDutyScript("deepdungeon_563", out var tempDir);
            try
            {
                var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(-300f, 0f, -230f) };

                var sink = RunEmit(module, MakeWorld(5f, 563u, p1, [p1], [p1], module.CurrentBounds));
                var found = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].Id == 6429001u)
                    {
                        found = true;
                        Assert.Equal(6429u, sink.Hazards[i].ActionId);
                    }
                }
                Assert.True(found, "Expected deepdungeon_563 HintsComponent hazard with ActionId 6429u.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 3) pilgrimstraverse_1283: BrutalHalo + GripOfSalvationsReach emit explicit ActionIds.
        {
            var loaded = LoadDutyScript("pilgrimstraverse_1283", out var tempDir);
            try
            {
                var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
                var boss = new EncounterActor { EntityId = BossId, PositionYalms = new Vector3(-300f, 0f, -300f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(-300f, 0f, -295f) };

                module.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 39642u, HasLocation = true, LocationXZ = new Vector2(-300f, -300f), EndSec = 20f }, 10f);
                module.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 40551u, HasLocation = true, LocationXZ = new Vector2(-300f, -300f), RotationRad = 0f, EndSec = 17.7f }, 10f);
                var sink = RunEmit(module, MakeWorld(11f, 1283u, p1, [p1], [boss, p1], module.CurrentBounds, boss, hasPrimaryBoss: true));

                var hasHalo = false;
                var hasGrip = false;
                var hasReach = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].ActionId == 39642u)
                        hasHalo = true;
                    else if (sink.Hazards[i].ActionId == 40551u)
                        hasGrip = true;
                    else if (sink.Hazards[i].ActionId == 40552u)
                        hasReach = true;
                }
                Assert.True(hasHalo, "Expected BrutalHalo hazard with ActionId 39642u.");
                Assert.True(hasGrip, "Expected Grip hazard with ActionId 40551u.");
                Assert.True(hasReach, "Expected Reach hazard with ActionId 40552u.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }

        // 4) v1sildihnsubterrane: GladiatorSilverFlame emits 30291u on first hit and 30293u on follow-ups.
        {
            var loaded = LoadDutyScript("v1sildihnsubterrane", out var tempDir);
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
                var glad = ActivateBossModule(multi, 1069u, 0x399Fu, new Vector2(-35f, -271f));
                var boss = new EncounterActor { EntityId = BossId, DataId = 0x399Fu, PositionYalms = new Vector3(-35f, 0f, -271f) };
                var p1 = new EncounterActor { EntityId = Player1Id, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, PositionYalms = new Vector3(-35f, 0f, -265f) };

                glad.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 30291u, RotationRad = 0f, EndSec = 18f }, 10f);
                var sink = RunEmit(glad, MakeWorld(11f, 1069u, p1, [p1], [boss, p1], glad.CurrentBounds, boss, hasPrimaryBoss: true));

                var hasFirst = false;
                var hasRest = false;
                for (var i = 0; i < sink.Hazards.Length; i++)
                {
                    if (sink.Hazards[i].ActionId == 30291u)
                        hasFirst = true;
                    else if (sink.Hazards[i].ActionId == 30293u)
                        hasRest = true;
                }
                Assert.True(hasFirst, "Expected GladiatorSilverFlame step 0 hazard with ActionId 30291u.");
                Assert.True(hasRest, "Expected GladiatorSilverFlame follow-up hazards with ActionId 30293u.");
            }
            finally
            {
                loaded.Dispose();
                TryDeleteTempDir(tempDir);
            }
        }
    }
}
