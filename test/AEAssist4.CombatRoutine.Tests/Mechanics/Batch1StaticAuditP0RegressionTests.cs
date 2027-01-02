using System;
using System.IO;
using System.Linq;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Batch 1 P0 静态审计修复回归测试：
/// 1) d09drowned_city_of_skalla ChaosBaitsComponent targetId=0 不误清未到期诱饵；
/// 2) 8 个多槽位组件（M8S WindfangStonefang、D03 Towerfall、D13 Landslip、CE1252 CE113/FTB1/FTB2x2、CE1346 TendronRipper）按施法者定向清理及取消；
/// 3) 5 个多楼层/多车厢副本（d13paglthan、ex73、t_x6fe_1295、ex74、un5）脱战/击杀后不发生 60Hz 边界闪烁或回跳默认层，且团灭回默认层正常复位。
/// </summary>
public sealed class Batch1StaticAuditP0RegressionTests
{
    private const ulong SelfPlayerId = 0x1000_0001UL;
    private const ulong Ally1Id = 0x1000_0002UL;
    private const ulong Ally2Id = 0x1000_0003UL;
    private const ulong BossEntityId = 0x4000_0100UL;
    private const ulong Helper1Id = 0x4000_0201UL;
    private const ulong Helper2Id = 0x4000_0202UL;
    private const ulong Helper3Id = 0x4000_0203UL;
    private const ulong Helper4Id = 0x4000_0204UL;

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
        tempDir = Path.Combine(Path.GetTempPath(), $"ae4_p0_{dutyKey}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var scriptsDir = Path.Combine(FindRepoRoot(), "data", "packs", "_official", "duties", dutyKey, "scripts");
        var files = Directory.GetFiles(scriptsDir, "*.cs", SearchOption.TopDirectoryOnly)
            .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Assert.NotEmpty(files);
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

    private static EncounterModule ActivateBossModule(MultiBossEncounterScript multi, uint territoryId, uint bossDataId, Vector3 bossPos)
    {
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(1_000L, territoryId, 1UL),
            Player = new PlayerSnapshot(SelfPlayerId, JobId.Paladin, 100, bossPos, 0f, 100_000u, 100_000u, 10_000u, 10_000u, InCombat: true)
            {
                Role = JobRole.Tank
            },
            Entities = new EntitySnapshot[]
            {
                new EntitySnapshot(
                    BossEntityId, bossDataId, CombatEntityCategory.Hostile, bossPos, 3f, 0f,
                    false, false, null, null, true, true, false, true, 500_000u, 500_000u, 0u, 0u, SelfPlayerId)
            },
            Party = Array.Empty<PartyMemberSnapshot>(),
            Statuses = Array.Empty<StatusSnapshot>(),
            Events = new CombatEventBatch(984L, 1_000L, new EventLoss(EventLossKind.Complete, null), Array.Empty<CombatEvent>())
        };
        var active = multi.SyncActiveBoss(in frame);
        Assert.NotNull(active);
        return active!;
    }

    private static void UpdateAndEmit(
        EncounterModule module,
        EncounterMechanicSink sink,
        EncounterActor player,
        EncounterActor[] actors,
        float nowSec,
        EncounterActor[]? party = null,
        EncounterActor? primaryBoss = null)
    {
        var world = new EncounterWorldView
        {
            NowSec = nowSec,
            Player = player,
            PlayerSlot = player.PartySlot >= 0 ? player.PartySlot : 0,
            PrimaryBoss = primaryBoss ?? default,
            HasPrimaryBoss = primaryBoss.HasValue,
            Party = party ?? [player],
            Actors = actors,
            Arena = module.CurrentBounds,
            RunState = module.RunState
        };
        module.Update(in world);
        sink.BeginFrame(nowSec);
        module.Emit(in world, sink);
    }

    // =========================================================================
    // 1. D09 Drowned City of Skalla: targetId == 0UL must not wipe all baits
    // =========================================================================

    [Fact]
    public void D09Skalla_ChaosBaits_ZeroTargetIdDoesNotWipeUnexpiredBaits()
    {
        using var loaded = LoadDutyScript("d09drowned_city_of_skalla", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 731u, 0x1FAEu, new Vector3(100f, 0f, 100f));

            var self = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(100f, 0f, 106f), CurrentHp = 50_000u, MaxHp = 50_000u };
            var ally1 = new EncounterActor { EntityId = Ally1Id, IsPlayer = true, PartySlot = 1, InCombat = true, PositionYalms = new Vector3(92f, 0f, 100f), CurrentHp = 50_000u, MaxHp = 50_000u };
            var ally2 = new EncounterActor { EntityId = Ally2Id, IsPlayer = true, PartySlot = 2, InCombat = true, PositionYalms = new Vector3(108f, 0f, 100f), CurrentHp = 50_000u, MaxHp = 50_000u };
            var boss = new EncounterActor { EntityId = BossEntityId, DataId = 0x1FAEu, IsHostile = true, IsTargetable = true, PositionYalms = new Vector3(100f, 0f, 100f), CurrentHp = 100_000u, MaxHp = 100_000u };
            var helper1 = new EncounterActor { EntityId = Helper1Id, IsHostile = true, PositionYalms = new Vector3(92f, 0f, 100f) };
            var actors = new[] { self, ally1, ally2, boss };
            var party = new[] { self, ally1, ally2 };

            // Both allies receive SpreadCircleIcon (28u -> EndSec = 14.7s).
            module.DispatchEventIcon(in ally1, 28u, Ally1Id, 10.0f);
            module.DispatchEventIcon(in ally2, 28u, Ally2Id, 10.0f);
            module.DispatchCastStarted(in helper1, new ActorCastInfo
            {
                ActionId = 9833u,
                TargetEntityId = Ally1Id,
                HasLocation = true,
                LocationXZ = new Vector2(92f, 100f),
                StartSec = 10.2f,
                EndSec = 14.7f
            }, 10.2f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, self, actors, 11.0f, party, boss);
            Assert.Equal(2, sink.Hazards.Length);

            // Stray EventCast with targetId=0 and unknown casterId=0 at t=11.1s (3.6s before EndSec) must NOT wipe either bait.
            var unknownCaster = new EncounterActor { EntityId = 0UL };
            module.DispatchEventCast(in unknownCaster, new ActorCastInfo { ActionId = 9833u, TargetEntityId = 0UL }, 11.1f);
            UpdateAndEmit(module, sink, self, actors, 11.2f, party, boss);
            Assert.Equal(2, sink.Hazards.Length);

            // Helper1 finishing with targetId=0 removes ONLY ally1's bound bait; ally2's bait stays active.
            module.DispatchCastFinished(in helper1, new ActorCastInfo { ActionId = 9833u, TargetEntityId = 0UL }, 11.5f);
            UpdateAndEmit(module, sink, self, actors, 11.6f, party, boss);
            var remaining = Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(Ally2Id, remaining.OwnerEntityId);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    // =========================================================================
    // 2. Multi-slot OnCastFinished / OnCastCancelled per-caster removal (8 components)
    // =========================================================================

    [Fact]
    public void M8s_WindfangStonefang_BossFinishDoesNotWipeActiveCrossHelpers()
    {
        using var loaded = LoadDutyScript("m8s", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var self = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(100f, 0f, 110f), CurrentHp = 100_000u, MaxHp = 100_000u };
            var boss = new EncounterActor { EntityId = BossEntityId, DataId = 0x4727u, IsHostile = true, IsTargetable = true, PositionYalms = new Vector3(100f, 0f, 100f), CurrentHp = 1_000_000u, MaxHp = 1_000_000u };
            var cross1 = new EncounterActor { EntityId = Helper1Id, IsHostile = true, PositionYalms = new Vector3(100f, 0f, 100f) };
            var cross2 = new EncounterActor { EntityId = Helper2Id, IsHostile = true, PositionYalms = new Vector3(100f, 0f, 100f) };

            module.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 41904u, StartSec = 10f, EndSec = 16f }, 10f);
            module.DispatchCastStarted(in cross1, new ActorCastInfo { ActionId = 41890u, RotationRad = 0f, StartSec = 10.2f, EndSec = 16.5f }, 10.2f);
            module.DispatchCastStarted(in cross2, new ActorCastInfo { ActionId = 41889u, RotationRad = 0.785f, StartSec = 10.4f, EndSec = 17.0f }, 10.4f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, self, [self, boss], 12f, [self], boss);
            Assert.Equal(3, sink.Hazards.Length);

            // Boss finishing StonefangCircle removes only the circle; both Cross helpers stay active.
            module.DispatchCastFinished(in boss, new ActorCastInfo { ActionId = 41904u }, 16.0f);
            UpdateAndEmit(module, sink, self, [self, boss], 16.1f, [self], boss);
            Assert.Equal(2, sink.Hazards.Length);
            Assert.DoesNotContain(sink.Hazards.ToArray(), h => h.ActionId == 41904u);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 41890u);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 41889u);

            // Cancelling Cross1 removes only Cross1; Cross2 remains.
            module.DispatchCastCancelled(in cross1, new ActorCastInfo { ActionId = 41890u }, 16.2f);
            UpdateAndEmit(module, sink, self, [self, boss], 16.3f, [self], boss);
            var last = Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(41889u, last.ActionId);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void D03QitanaRavel_Towerfall_FinishingOnePillarPreservesOtherPillars()
    {
        using var loaded = LoadDutyScript("d03qitana_ravel", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 823u, 0x27B0u, new Vector3(62f, 0f, -35f));

            var self = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(62f, 0f, -35f), CurrentHp = 50_000u, MaxHp = 50_000u };
            var pillar1 = new EncounterActor { EntityId = Helper1Id, IsHostile = true, PositionYalms = new Vector3(50f, 0f, -35f) };
            var pillar2 = new EncounterActor { EntityId = Helper2Id, IsHostile = true, PositionYalms = new Vector3(74f, 0f, -35f) };
            var prePillar = new EncounterActor { EntityId = Helper3Id, DataId = 0x1EAACDu, PositionYalms = new Vector3(62f, 0f, -23f), FacingRad = MathF.PI };

            module.DispatchActorCreated(in prePillar, 10f);
            module.DispatchCastStarted(in pillar1, new ActorCastInfo { ActionId = 15512u, HasLocation = true, LocationXZ = new Vector2(50f, -35f), RotationRad = 1.57f, StartSec = 10f, EndSec = 13f }, 10f);
            module.DispatchCastStarted(in pillar2, new ActorCastInfo { ActionId = 15512u, HasLocation = true, LocationXZ = new Vector2(74f, -35f), RotationRad = -1.57f, StartSec = 11f, EndSec = 14f }, 11f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, self, [self], 12f);
            Assert.Equal(3, sink.Hazards.Length);

            module.DispatchCastFinished(in pillar1, new ActorCastInfo { ActionId = 15512u }, 13f);
            UpdateAndEmit(module, sink, self, [self], 13.1f);
            Assert.Equal(2, sink.Hazards.Length);

            module.DispatchCastCancelled(in pillar2, new ActorCastInfo { ActionId = 15512u }, 13.2f);
            UpdateAndEmit(module, sink, self, [self], 13.3f);
            Assert.Equal(1, sink.Hazards.Length);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void D13LunarSubterrane_Landslip_FinishingOneHelperPreservesRemainingLanes()
    {
        using var loaded = LoadDutyScript("d13lunar_subterrane", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 1164u, 0x4022u, new Vector3(0f, 0f, 60f));

            var self = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(0f, 0f, 60f), CurrentHp = 80_000u, MaxHp = 80_000u };
            var h1 = new EncounterActor { EntityId = Helper1Id, IsHostile = true, PositionYalms = new Vector3(-20f, 0f, 45f) };
            var h2 = new EncounterActor { EntityId = Helper2Id, IsHostile = true, PositionYalms = new Vector3(-20f, 0f, 55f) };
            var h3 = new EncounterActor { EntityId = Helper3Id, IsHostile = true, PositionYalms = new Vector3(-20f, 0f, 65f) };

            module.DispatchCastStarted(in h1, new ActorCastInfo { ActionId = 34819u, HasLocation = true, LocationXZ = new Vector2(-20f, 45f), RotationRad = 1.57f, StartSec = 10f, EndSec = 17.7f }, 10f);
            module.DispatchCastStarted(in h2, new ActorCastInfo { ActionId = 34819u, HasLocation = true, LocationXZ = new Vector2(-20f, 55f), RotationRad = 1.57f, StartSec = 10.1f, EndSec = 17.8f }, 10.1f);
            module.DispatchCastStarted(in h3, new ActorCastInfo { ActionId = 34819u, HasLocation = true, LocationXZ = new Vector2(-20f, 65f), RotationRad = 1.57f, StartSec = 10.2f, EndSec = 17.9f }, 10.2f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, self, [self], 12f);
            Assert.Equal(3, sink.Hazards.Length);

            module.DispatchCastFinished(in h1, new ActorCastInfo { ActionId = 34819u }, 17.7f);
            UpdateAndEmit(module, sink, self, [self], 17.75f);
            Assert.Equal(2, sink.Hazards.Length);
            Assert.DoesNotContain(sink.Hazards.ToArray(), h => h.OwnerEntityId == Helper1Id);

            module.DispatchCastCancelled(in h2, new ActorCastInfo { ActionId = 34819u }, 17.76f);
            UpdateAndEmit(module, sink, self, [self], 17.78f);
            var last = Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(Helper3Id, last.OwnerEntityId);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Ce1252_Ce113FireIceTrap_FinishingOneJesterPreservesOtherTraps()
    {
        using var loaded = LoadDutyScript("criticalengagement_1252", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 1252u, 0x46B5u, new Vector3(0f, 0f, 0f));

            var self = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = Vector3.Zero, CurrentHp = 100_000u, MaxHp = 100_000u };
            var jester1 = new EncounterActor { EntityId = Helper1Id, DataId = 0x46B6u, IsHostile = true, PositionYalms = new Vector3(-10f, 0f, 0f) };
            var jester2 = new EncounterActor { EntityId = Helper2Id, DataId = 0x46B6u, IsHostile = true, PositionYalms = new Vector3(10f, 0f, 0f) };

            module.DispatchStatusGain(in jester1, new ActorStatusEvent { StatusId = 2193u, ExtraParam = 0x344 }, 10f);
            module.DispatchStatusGain(in jester2, new ActorStatusEvent { StatusId = 2193u, ExtraParam = 0x345 }, 10f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, self, [self, jester1, jester2], 12f);
            Assert.Equal(2, sink.Hazards.Length);

            module.DispatchCastFinished(in jester1, new ActorCastInfo { ActionId = 41250u }, 13f);
            UpdateAndEmit(module, sink, self, [self, jester1, jester2], 13.1f);
            var remaining = Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(Helper2Id, remaining.OwnerEntityId);

            module.DispatchCastCancelled(in jester2, new ActorCastInfo { ActionId = 41251u }, 13.2f);
            UpdateAndEmit(module, sink, self, [self, jester1, jester2], 13.3f);
            Assert.Empty(sink.Hazards.ToArray());
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Ce1252_Ftb1EraseGravity_FinishingOneStatuePreservesOtherStatues()
    {
        using var loaded = LoadDutyScript("criticalengagement_1252", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 1252u, 0x470Au, new Vector3(100f, 0f, 100f));

            var self = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(95f, 0f, 100f), CurrentHp = 100_000u, MaxHp = 100_000u };
            var statue1 = new EncounterActor { EntityId = Helper1Id, IsHostile = true, PositionYalms = new Vector3(95f, 0f, 100f) };
            var statue2 = new EncounterActor { EntityId = Helper2Id, IsHostile = true, PositionYalms = new Vector3(115f, 0f, 100f) };

            module.DispatchCastStarted(in statue1, new ActorCastInfo { ActionId = 41707u, HasLocation = true, LocationXZ = new Vector2(95f, 100f), StartSec = 10f, EndSec = 24f }, 10f);
            module.DispatchCastStarted(in statue2, new ActorCastInfo { ActionId = 41707u, HasLocation = true, LocationXZ = new Vector2(115f, 100f), StartSec = 10f, EndSec = 25f }, 10f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, self, [self], 12f);
            Assert.True(sink.HasGoal);
            Assert.Equal(new Vector2(95f, 100f), sink.Goal.TargetPosition);

            // Statue1 finishes; Statue2 must remain as soak target.
            module.DispatchCastFinished(in statue1, new ActorCastInfo { ActionId = 41707u }, 24f);
            UpdateAndEmit(module, sink, self, [self], 24.1f);
            Assert.True(sink.HasGoal);
            Assert.Equal(new Vector2(115f, 100f), sink.Goal.TargetPosition);

            // Statue2 cancels; goal clears cleanly.
            module.DispatchCastCancelled(in statue2, new ActorCastInfo { ActionId = 41707u }, 24.2f);
            UpdateAndEmit(module, sink, self, [self], 24.3f);
            Assert.False(sink.HasGoal);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Ce1252_Ftb2DecisiveBattleAndElementalImpact_ClearPerCasterAndHandleCancel()
    {
        using var loaded = LoadDutyScript("criticalengagement_1252", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 1252u, 0x4786u, new Vector3(-800f, 0f, 360f));

            var selfTank = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, Role = JobRole.Tank, InCombat = true, PositionYalms = new Vector3(-800f, 0f, 360f), CurrentHp = 200_000u, MaxHp = 200_000u };
            var boss1 = new EncounterActor { EntityId = Helper1Id, DataId = 0x4786u, IsHostile = true, PositionYalms = new Vector3(-800f, 0f, 330f) };
            var boss2 = new EncounterActor { EntityId = Helper2Id, DataId = 0x4787u, IsHostile = true, PositionYalms = new Vector3(-774f, 0f, 375f) };
            var boss3 = new EncounterActor { EntityId = Helper3Id, DataId = 0x4788u, IsHostile = true, PositionYalms = new Vector3(-826f, 0f, 375f) };

            // Decisive Battle: 3 bosses cast 42490/42491/42492.
            module.DispatchCastStarted(in boss1, new ActorCastInfo { ActionId = 42490u, HasLocation = true, LocationXZ = boss1.PosXZ, StartSec = 10f, EndSec = 16f }, 10f);
            module.DispatchCastStarted(in boss2, new ActorCastInfo { ActionId = 42491u, HasLocation = true, LocationXZ = boss2.PosXZ, StartSec = 10f, EndSec = 16.5f }, 10f);
            module.DispatchCastStarted(in boss3, new ActorCastInfo { ActionId = 42492u, HasLocation = true, LocationXZ = boss3.PosXZ, StartSec = 10f, EndSec = 16.5f }, 10f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, selfTank, [selfTank, boss1, boss2, boss3], 12f, [selfTank]);
            Assert.True(sink.HasGoal);

            // Boss1 finishes 42490u early: Boss2 & Boss3 remain active so goal persists.
            module.DispatchCastFinished(in boss1, new ActorCastInfo { ActionId = 42490u }, 16f);
            UpdateAndEmit(module, sink, selfTank, [selfTank, boss1, boss2, boss3], 16.1f, [selfTank]);
            Assert.True(sink.HasGoal);

            // Boss2 finishes 42491u and Boss3 cancels 42492u: goal clears completely.
            module.DispatchCastFinished(in boss2, new ActorCastInfo { ActionId = 42491u }, 16.4f);
            module.DispatchCastCancelled(in boss3, new ActorCastInfo { ActionId = 42492u }, 16.4f);
            UpdateAndEmit(module, sink, selfTank, [selfTank, boss1, boss2, boss3], 16.5f, [selfTank]);
            Assert.False(sink.HasGoal);

            // Elemental Impact: 2 tank towers (42432u / 42433u).
            var t1 = new EncounterActor { EntityId = Helper3Id, IsHostile = true, PositionYalms = new Vector3(-810f, 0f, 360f) };
            var t2 = new EncounterActor { EntityId = Helper4Id, IsHostile = true, PositionYalms = new Vector3(-790f, 0f, 360f) };
            module.DispatchCastStarted(in t1, new ActorCastInfo { ActionId = 42432u, HasLocation = true, LocationXZ = t1.PosXZ, StartSec = 20f, EndSec = 25f }, 20f);
            module.DispatchCastStarted(in t2, new ActorCastInfo { ActionId = 42433u, HasLocation = true, LocationXZ = t2.PosXZ, StartSec = 20f, EndSec = 26f }, 20f);

            UpdateAndEmit(module, sink, selfTank, [selfTank], 22f, [selfTank]);
            Assert.Equal(1, sink.SlotAssignments.Length);

            // Tower1 finishes: Tower2 remains as single soak disk.
            module.DispatchCastFinished(in t1, new ActorCastInfo { ActionId = 42432u }, 25f);
            UpdateAndEmit(module, sink, selfTank, [selfTank], 25.1f, [selfTank]);
            Assert.Equal(0, sink.SlotAssignments.Length);
            Assert.True(sink.HasGoal);
            Assert.Equal(t2.PosXZ, sink.Goal.TargetPosition);

            // Tower2 cancels: clears cleanly.
            module.DispatchCastCancelled(in t2, new ActorCastInfo { ActionId = 42433u }, 25.2f);
            UpdateAndEmit(module, sink, selfTank, [selfTank], 25.3f, [selfTank]);
            Assert.False(sink.HasGoal);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Ce1346_TendronRipper_FinishingOneCrossPreservesSecondCross()
    {
        using var loaded = LoadDutyScript("criticalengagement_1346", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 1346u, 0x4BE1u, new Vector3(0f, 0f, 0f));

            var center = module.CurrentBounds.CenterXZ;
            var self = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(center.X, 0f, center.Y), CurrentHp = 100_000u, MaxHp = 100_000u };
            var windActor = new EncounterActor { EntityId = BossEntityId, PositionYalms = new Vector3(center.X + 10f, 0f, center.Y), FacingRad = 0f };
            var h1 = new EncounterActor { EntityId = Helper1Id, IsHostile = true, PositionYalms = new Vector3(center.X + 5f, 0f, center.Y) };
            var h2 = new EncounterActor { EntityId = Helper2Id, IsHostile = true, PositionYalms = new Vector3(center.X + 5f, 0f, center.Y) };

            module.DispatchEventIcon(in windActor, 506u, BossEntityId, 10f);
            module.DispatchCastStarted(in h1, new ActorCastInfo { ActionId = 47439u, HasLocation = true, LocationXZ = h1.PosXZ, RotationRad = -MathF.PI, StartSec = 12f, EndSec = 15.1f }, 12f);
            module.DispatchCastStarted(in h2, new ActorCastInfo { ActionId = 47439u, HasLocation = true, LocationXZ = h2.PosXZ, RotationRad = -2.3561945f, StartSec = 12f, EndSec = 15.6f }, 12f);

            var sink = new EncounterMechanicSink();
            UpdateAndEmit(module, sink, self, [self], 13f);
            Assert.Equal(2, sink.Hazards.Length);

            module.DispatchCastFinished(in h1, new ActorCastInfo { ActionId = 47439u, RotationRad = -MathF.PI }, 15.1f);
            UpdateAndEmit(module, sink, self, [self], 15.2f);
            var remaining = Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(Helper2Id, remaining.OwnerEntityId);

            module.DispatchCastCancelled(in h2, new ActorCastInfo { ActionId = 47439u, RotationRad = -2.3561945f }, 15.3f);
            UpdateAndEmit(module, sink, self, [self], 15.4f);
            Assert.Empty(sink.Hazards.ToArray());
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    // =========================================================================
    // 3. Multi-elevation / multi-phase out-of-combat arena reset stability (5 duties)
    // =========================================================================

    [Fact]
    public void D13Paglthan_MagitekFortress_KeepsTopPlatformBoundsPostClearAndResetsOnBottomReturn()
    {
        using var loaded = LoadDutyScript("d13paglthan", out var tempDir);
        try
        {
            var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateBossModule(multi, 938u, 0x32FEu, new Vector3(-175f, -25f, 43f));
            var sink = new EncounterMechanicSink();

            var topPos = new Vector3(-175f, -18f, 8.5f);
            var bottomPos = new Vector3(-175f, -25f, 43f);
            var aliveBoss = new EncounterActor { EntityId = BossEntityId, DataId = 0x32FEu, IsHostile = true, IsTargetable = true, PositionYalms = topPos, CurrentHp = 500_000u, MaxHp = 500_000u };
            var deadBoss = aliveBoss with { IsDead = true, CurrentHp = 0u };

            // In combat on upper core platform.
            var playerInCombat = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = topPos, CurrentHp = 60_000u, MaxHp = 60_000u };
            UpdateAndEmit(module, sink, playerInCombat, [playerInCombat, aliveBoss], 10f, [playerInCombat], aliveBoss);
            Assert.Equal(8.5f, module.CurrentBounds.CenterXZ.Y, 1);

            // Boss dead + out of combat on upper platform across 5 frames: must stay stably on TopBounds.
            var playerPostClear = playerInCombat with { InCombat = false };
            for (var i = 1; i <= 5; i++)
            {
                UpdateAndEmit(module, sink, playerPostClear, [playerPostClear, deadBoss], 10f + (i * 0.016f), [playerPostClear], deadBoss);
                Assert.Equal(8.5f, module.CurrentBounds.CenterXZ.Y, 1);
                Assert.Equal(7f, module.CurrentBounds.HalfWidthOrRadius, 1);
            }

            // Returning to bottom platform (e.g. wipe) immediately restores BottomBounds.
            var playerBottom = playerPostClear with { PositionYalms = bottomPos };
            UpdateAndEmit(module, sink, playerBottom, [playerBottom], 12f, [playerBottom]);
            Assert.Equal(43f, module.CurrentBounds.CenterXZ.Y, 1);
            Assert.Equal(14.5f, module.CurrentBounds.HalfWidthOrRadius, 1);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Ex73_PrisonIslandDeadOrOutOfCombat_DoesNotFlickerAndResetsMainArenaModsOnWipe()
    {
        using var loaded = LoadDutyScript("ex73", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var sink = new EncounterMechanicSink();

            var mainPos = new Vector3(100f, 0f, 100f);
            var prisonPos = new Vector3(100f, -150f, -100f);
            var boss = new EncounterActor { EntityId = BossEntityId, DataId = 0x490Bu, IsHostile = true, IsTargetable = true, PositionYalms = new Vector3(100f, 0f, 78f), CurrentHp = 50_000_000u, MaxHp = 50_000_000u };
            var playerCombatMain = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = mainPos, CurrentHp = 150_000u, MaxHp = 150_000u };

            // Enter combat, activate GrandCross circle on main arena, then move dead/out-of-combat onto prison island.
            UpdateAndEmit(module, sink, playerCombatMain, [playerCombatMain, boss], 10f, [playerCombatMain], boss);
            module.DispatchDirectorUpdate(new DirectorUpdateEvent { UpdateId = 0x8000000Du, Param1 = 0x2u, ObservedAtSec = 10.5f });
            UpdateAndEmit(module, sink, playerCombatMain, [playerCombatMain, boss], 11f, [playerCombatMain], boss);
            Assert.Equal(ArenaShape.Circle, module.CurrentBounds.Shape);
            Assert.Equal(9f, module.CurrentBounds.HalfWidthOrRadius, 1);

            var deadOnPrison = playerCombatMain with { InCombat = false, IsDead = true, PositionYalms = prisonPos };
            for (var i = 1; i <= 5; i++)
            {
                UpdateAndEmit(module, sink, deadOnPrison, [deadOnPrison, boss], 12f + (i * 0.016f), [deadOnPrison], boss);
                Assert.Equal(ArenaShape.Circle, module.CurrentBounds.Shape);
                Assert.Equal(new Vector2(100f, -100f), module.CurrentBounds.CenterXZ);
                Assert.Equal(9.5f, module.CurrentBounds.HalfWidthOrRadius, 1);
            }

            // Returning out-of-combat to main arena after wipe must restore DefaultRectArena (GrandCross cleared).
            var respawnedMain = playerCombatMain with { InCombat = false, IsDead = false, PositionYalms = mainPos };
            UpdateAndEmit(module, sink, respawnedMain, [respawnedMain, boss], 15f, [respawnedMain], boss);
            Assert.Equal(ArenaShape.Rect, module.CurrentBounds.Shape);
            Assert.Equal(new Vector2(100f, 100f), module.CurrentBounds.CenterXZ);
            Assert.Equal(18f, module.CurrentBounds.HalfWidthOrRadius, 1);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void TX6fe1295_PrisonIslandOutOfCombat_DoesNotFlickerAndResetsMainArenaModsOnWipe()
    {
        using var loaded = LoadDutyScript("t_x6fe_1295", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var sink = new EncounterMechanicSink();

            var mainPos = new Vector3(100f, 0f, 100f);
            var prisonPos = new Vector3(100f, -150f, -100f);
            var boss = new EncounterActor { EntityId = BossEntityId, DataId = 18544u, IsHostile = true, IsTargetable = true, PositionYalms = new Vector3(100f, 0f, 78f), CurrentHp = 50_000_000u, MaxHp = 50_000_000u };
            var playerCombatMain = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = mainPos, CurrentHp = 150_000u, MaxHp = 150_000u };

            // Activate both MementoMori split (mod 12) and GrandCross circle (mod 11) in combat.
            UpdateAndEmit(module, sink, playerCombatMain, [playerCombatMain, boss], 10f, [playerCombatMain], boss);
            module.DispatchMapEffect(new MapEffectEvent { Index = 0x18, State = 0x00020001u, ObservedAtSec = 10.2f });
            module.DispatchDirectorUpdate(new DirectorUpdateEvent { UpdateId = 0x8000000Du, Param1 = 0x2u, ObservedAtSec = 10.5f });
            UpdateAndEmit(module, sink, playerCombatMain, [playerCombatMain, boss], 11f, [playerCombatMain], boss);
            Assert.Equal(ArenaShape.Circle, module.CurrentBounds.Shape);
            Assert.Equal(9f, module.CurrentBounds.HalfWidthOrRadius, 1);

            // Dead/out-of-combat on prison island across 5 frames: stays stably on prison island (mod 13, no collision with mod 12).
            var deadOnPrison = playerCombatMain with { InCombat = false, IsDead = true, PositionYalms = prisonPos };
            for (var i = 1; i <= 5; i++)
            {
                UpdateAndEmit(module, sink, deadOnPrison, [deadOnPrison, boss], 12f + (i * 0.016f), [deadOnPrison], boss);
                Assert.Equal(ArenaShape.Circle, module.CurrentBounds.Shape);
                Assert.Equal(new Vector2(100f, -100f), module.CurrentBounds.CenterXZ);
                Assert.Equal(9.5f, module.CurrentBounds.HalfWidthOrRadius, 1);
            }

            // Returning to main arena out of combat restores DefaultRectArena cleanly.
            var respawnedMain = playerCombatMain with { InCombat = false, IsDead = false, PositionYalms = mainPos };
            UpdateAndEmit(module, sink, respawnedMain, [respawnedMain, boss], 15f, [respawnedMain], boss);
            Assert.Equal(ArenaShape.Rect, module.CurrentBounds.Shape);
            Assert.Equal(new Vector2(100f, 100f), module.CurrentBounds.CenterXZ);
            Assert.Equal(18f, module.CurrentBounds.HalfWidthOrRadius, 1);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Ex74_PostClearOnCar6_KeepsCar6BoundsAndResetsOnReturnToCar1()
    {
        using var loaded = LoadDutyScript("ex74", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var sink = new EncounterMechanicSink();

            var boss = new EncounterActor { EntityId = BossEntityId, DataId = 0x4A37u, IsHostile = true, IsTargetable = true, PositionYalms = new Vector3(100f, 0f, 350f), CurrentHp = 50_000_000u, MaxHp = 50_000_000u };
            var deadBoss = boss with { IsDead = true, CurrentHp = 0u };
            var playerCar6 = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(100f, 0f, 350f), CurrentHp = 150_000u, MaxHp = 150_000u };

            // Advance Car 1 -> 2 -> 3 -> 4 -> 5 -> 6 via Derail1 (45711u).
            for (var c = 1; c < 6; c++)
                module.DispatchCastFinished(in boss, new ActorCastInfo { ActionId = 45711u }, 10f + c);
            UpdateAndEmit(module, sink, playerCar6, [playerCar6, boss], 20f, [playerCar6], boss);
            Assert.Equal(350f, module.CurrentBounds.CenterXZ.Y, 1);

            // Kill boss + out of combat on Car 6 across 5 frames: must remain on Car 6.
            var playerPostClear = playerCar6 with { InCombat = false };
            for (var i = 1; i <= 5; i++)
            {
                UpdateAndEmit(module, sink, playerPostClear, [playerPostClear, deadBoss], 21f + (i * 0.016f), [playerPostClear], deadBoss);
                Assert.Equal(350f, module.CurrentBounds.CenterXZ.Y, 1);
            }

            // Wipe / respawn back on Car 1 immediately resets to Car 1 bounds.
            var playerCar1 = playerPostClear with { PositionYalms = new Vector3(100f, 0f, 100f) };
            UpdateAndEmit(module, sink, playerCar1, [playerCar1], 25f, [playerCar1]);
            Assert.Equal(100f, module.CurrentBounds.CenterXZ.Y, 1);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Un5_PostClearInP3_Keeps40x40BoundsAndResetsOnReturnToP1Elevation()
    {
        using var loaded = LoadDutyScript("un5", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var sink = new EncounterMechanicSink();

            var bossP1 = new EncounterActor { EntityId = BossEntityId, DataId = 0x4DDEu, IsHostile = true, IsTargetable = true, PositionYalms = new Vector3(0f, -380f, -20f), CurrentHp = 50_000_000u, MaxHp = 50_000_000u };
            var brokenTile = new EncounterActor { EntityId = Helper1Id, DataId = 0x1EA1A1u, EventState = 7, PositionYalms = new Vector3(-20f, -380f, -20f) };
            var playerP1Combat = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(0f, -380f, 0f), CurrentHp = 150_000u, MaxHp = 150_000u };

            // Mid-combat single-player death in P1 must NOT wipe broken tiles before raise.
            UpdateAndEmit(module, sink, playerP1Combat, [playerP1Combat, bossP1, brokenTile], 50f, [playerP1Combat], bossP1);
            Assert.False(module.CurrentBounds.ToArenaBounds().ContainsRawPoint(new Vector2(-20f, -20f)));
            var deadMidCombatP1 = playerP1Combat with { IsDead = true, CurrentHp = 0u };
            UpdateAndEmit(module, sink, deadMidCombatP1, [deadMidCombatP1, bossP1, brokenTile], 51f, [deadMidCombatP1], bossP1);
            Assert.False(module.CurrentBounds.ToArenaBounds().ContainsRawPoint(new Vector2(-20f, -20f)));

            var bossP3 = new EncounterActor { EntityId = BossEntityId, DataId = 0x4DDEu, IsHostile = true, IsTargetable = true, PositionYalms = new Vector3(0f, 0f, -20f), CurrentHp = 50_000_000u, MaxHp = 50_000_000u };
            var deadBoss = bossP3 with { IsDead = true, CurrentHp = 0u };
            var playerP3 = new EncounterActor { EntityId = SelfPlayerId, IsPlayer = true, IsLocalPlayer = true, PartySlot = 0, InCombat = true, PositionYalms = new Vector3(0f, 0f, 10f), CurrentHp = 150_000u, MaxHp = 150_000u };

            // Transition to P3 via AidShatter (50291u).
            module.DispatchEventCast(in bossP3, new ActorCastInfo { ActionId = 50291u }, 100f);
            UpdateAndEmit(module, sink, playerP3, [playerP3, bossP3], 101f, [playerP3], bossP3);
            Assert.Equal(40f, module.CurrentBounds.HalfWidthOrRadius, 1);
            Assert.Equal(40f, module.CurrentBounds.HalfLength, 1);

            // Kill boss + out of combat on upper P3 platform (Y=0) across 5 frames: must stay stably in P3 40x40.
            var playerPostClear = playerP3 with { InCombat = false };
            for (var i = 1; i <= 5; i++)
            {
                UpdateAndEmit(module, sink, playerPostClear, [playerPostClear, deadBoss], 102f + (i * 0.016f), [playerPostClear], deadBoss);
                Assert.Equal(40f, module.CurrentBounds.HalfWidthOrRadius, 1);
                Assert.Equal(40f, module.CurrentBounds.HalfLength, 1);
            }

            // Wipe / respawn back at P1 elevation (Y=-380) cleanly resets to P1 30x30.
            var playerP1 = playerPostClear with { PositionYalms = new Vector3(0f, -380f, 0f) };
            UpdateAndEmit(module, sink, playerP1, [playerP1], 110f, [playerP1]);
            Assert.Equal(30f, module.CurrentBounds.HalfWidthOrRadius, 1);
            Assert.Equal(30f, module.CurrentBounds.HalfLength, 1);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }
}
