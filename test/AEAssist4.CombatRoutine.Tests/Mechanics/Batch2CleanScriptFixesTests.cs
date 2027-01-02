using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Batch 2 静态审计与机制脚本清理回归测试：覆盖 0UL 清空保护、ex74 标点抠洞净空、
/// A24 PrimeBlade 形状修正、CLL1/CLL4 脱战边界与多施法者清理、7 副本多槽位清理、
/// 5 副本显式 actionId 补全与 a30shantoto 常驻洞口长视界。
/// </summary>
public sealed class Batch2CleanScriptFixesTests
{
    private const ulong PlayerId = 1001UL;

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

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore transient temp directory cleanup failures.
        }
    }

    private static EncounterModule ActivateRouterBoss(MultiBossEncounterScript router, uint territoryId, uint bossDataId, Vector3 bossPos, Vector3 playerPos, bool inCombat = true)
    {
        var boss = new EntitySnapshot(
            2001UL, bossDataId, CombatEntityCategory.Hostile, bossPos, 5f, 0f,
            false, false, null, null, true, true, false, true, 10_000_000u, 10_000_000u, 0u, 0u, null)
        {
            ObjectKind = EntityObjectKind.BattleNpc,
            IsBoss = true
        };
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(1000L, territoryId, 1UL),
            Player = new PlayerSnapshot(PlayerId, JobId.Summoner, 100, playerPos, 0f,
                170_000u, 170_000u, 10_000u, 10_000u, InCombat: inCombat, IsDead: false)
            {
                Role = JobRole.MagicDps
            },
            Entities = new[] { boss },
            Party = new PartyMemberSnapshot[]
            {
                new(0, PlayerId, JobId.Summoner, 100, 170_000u, 170_000u, 10_000u, 10_000u, false)
                {
                    Role = JobRole.MagicDps,
                    PositionYalms = playerPos
                }
            },
            Statuses = Array.Empty<StatusSnapshot>(),
            Events = new CombatEventBatch(980L, 1000L, new EventLoss(EventLossKind.Complete, null), Array.Empty<CombatEvent>())
        };
        var active = router.SyncActiveBoss(in frame);
        Assert.NotNull(active);
        return active!;
    }

    private static EncounterMechanicSink UpdateAndEmit(EncounterModule module, in EncounterWorldView world)
    {
        var sink = new EncounterMechanicSink();
        sink.BeginFrame(world.NowSec);
        module.Update(in world);
        module.Emit(in world, sink);
        return sink;
    }

    [Fact]
    public void A3nLivingLiquid_DrainageTether_ZeroTargetIdDoesNotWipeOtherTethers()
    {
        using var loaded = LoadDutyScript("a3nlivingliquid", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var boss1 = new EncounterActor { EntityId = 5001UL, DataId = 0x0FFCu, IsHostile = true, PositionYalms = new Vector3(50f, 0f, 50f) };
            var boss2 = new EncounterActor { EntityId = 5002UL, DataId = 0x0FFCu, IsHostile = true, PositionYalms = new Vector3(60f, 0f, 50f) };
            var pSelf = new EncounterActor { EntityId = 1001UL, PartySlot = 0, Role = JobRole.Healer, IsLocalPlayer = true, PositionYalms = new Vector3(55f, 0f, 65f) };
            var p1 = new EncounterActor { EntityId = 1002UL, PartySlot = 1, Role = JobRole.Tank, PositionYalms = new Vector3(45f, 0f, 55f) };
            var p2 = new EncounterActor { EntityId = 1003UL, PartySlot = 2, Role = JobRole.Tank, PositionYalms = new Vector3(65f, 0f, 55f) };

            module.DispatchTethered(in boss1, new ActorTetherEvent { TetherId = 5u, TargetEntityId = p1.EntityId }, 10f);
            module.DispatchTethered(in boss2, new ActorTetherEvent { TetherId = 5u, TargetEntityId = p2.EntityId }, 11f);

            // EventCast for boss1 with TargetEntityId == 0UL must remove only boss1's tether, preserving boss2 -> p2.
            module.DispatchEventCast(in boss1, new ActorCastInfo { ActionId = 4868u, TargetEntityId = 0UL }, 12f);

            var world = new EncounterWorldView
            {
                NowSec = 12.1f,
                Player = pSelf,
                PlayerSlot = 0,
                Party = [pSelf, p1, p2],
                Actors = [boss1, boss2, pSelf, p1, p2],
                Arena = module.CurrentBounds,
                RunState = module.RunState
            };
            var sink = UpdateAndEmit(module, in world);
            var hz = Assert.Single(sink.Hazards.ToArray(), h => h.ActionId == 4868u);
            Assert.Equal(p2.EntityId, hz.OwnerEntityId);

            // Re-add boss1 tether and dispatch synthetic zero-caster + zero-target event: must remove at most 1 (earliest).
            module.DispatchTethered(in boss1, new ActorTetherEvent { TetherId = 5u, TargetEntityId = p1.EntityId }, 13f);
            var unknown = new EncounterActor { EntityId = 0UL };
            module.DispatchEventCast(in unknown, new ActorCastInfo { ActionId = 4868u, TargetEntityId = 0UL }, 13.5f);

            var world2 = world with { NowSec = 13.6f };
            var sink2 = UpdateAndEmit(module, in world2);
            var hz2 = Assert.Single(sink2.Hazards.ToArray(), h => h.ActionId == 4868u);
            Assert.Equal(p1.EntityId, hz2.OwnerEntityId);
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void Ex74Waymarks_AllPresetsClearCar1CutoutsWithPlayerInsetMargin()
    {
        using var loaded = LoadDutyScript("ex74", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var car1Arena = module.CurrentBounds.ToArenaBounds();

            var catalog = new DutyDataCatalog();
            var report = catalog.LoadFromDirectory(Path.Combine(FindRepoRoot(), "data", "packs", "_official"));
            Assert.True(report.IsSuccess, string.Join(Environment.NewLine, report.Errors));
            Assert.True(catalog.TryGetByDutyKey("ex74", out var bundle));
            bundle.EnsureAssetsLoaded();
            Assert.NotNull(bundle.Waymarks);

            foreach (var preset in bundle.Waymarks!.Presets)
            {
                foreach (var (markKey, coord) in preset.Marks)
                {
                    var pos = new Vector2(coord.X, coord.Z);
                    Assert.True(car1Arena.ContainsPlayer(pos),
                        $"ex74 preset '{preset.StrategyId}' mark '{markKey}' at {pos} fails Car1 ContainsPlayer.");
                    // Verify extra clearance beyond 0.5y player inset against Car1Cut1 (97.5, 107.5) +- 2.01y.
                    var dx = MathF.Max(MathF.Abs(pos.X - 97.5f) - 2.01f, 0f);
                    var dz = MathF.Max(MathF.Abs(pos.Y - 107.5f) - 2.01f, 0f);
                    var distToCut1 = MathF.Sqrt((dx * dx) + (dz * dz));
                    Assert.True(distToCut1 >= 0.95f,
                        $"ex74 preset '{preset.StrategyId}' mark '{markKey}' at {pos} is only {distToCut1:F2}y from raw Car1Cut1.");
                }
            }
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void A20HeavyArtilleryUnit_A24Compound2P_PrimeBlade21537DonutAnd21536Rect()
    {
        using var loaded = LoadDutyScript("a20heavyartilleryunit", out var tempDir);
        try
        {
            var router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var module = ActivateRouterBoss(router, 917u, 0x2EC4u, new Vector3(200f, 0f, -700f), new Vector3(200f, 0f, -690f));
            var boss = new EncounterActor { EntityId = 2001UL, DataId = 0x2EC4u, IsHostile = true, PositionYalms = new Vector3(200f, 0f, -700f) };
            var player = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(200f, 0f, -690f) };

            module.DispatchCastStarted(in boss, new ActorCastInfo
            {
                ActionId = 21537u, HasLocation = true, LocationXZ = new Vector2(200f, -700f),
                StartSec = 10f, EndSec = 17f
            }, 10f);
            module.DispatchCastStarted(in boss, new ActorCastInfo
            {
                ActionId = 21536u, HasLocation = true, LocationXZ = new Vector2(200f, -700f), RotationRad = 0f,
                StartSec = 10f, EndSec = 17f
            }, 10f);

            var world = new EncounterWorldView
            {
                NowSec = 11f, Player = player, PlayerSlot = 0, Actors = [boss, player],
                Arena = module.CurrentBounds, RunState = module.RunState
            };
            var sink = UpdateAndEmit(module, in world);
            var hazards = sink.Hazards.ToArray();

            var donut = Assert.Single(hazards, h => h.ActionId == 21537u);
            Assert.Equal(HazardKind.Donut, donut.Kind);
            Assert.Equal(43f, donut.Param1, 2);
            Assert.Equal(7f, donut.Param2, 2);

            var rect = Assert.Single(hazards, h => h.ActionId == 21536u);
            Assert.Equal(HazardKind.Rect, rect.Kind);
            Assert.Equal(85f, rect.Param1, 2);
            Assert.Equal(10f, rect.Param2, 2);
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void Cll1AndCll4_OutOfCombatTopLayerAndMidCombatDeathPreserveExpectedBounds()
    {
        using var loaded = LoadDutyScript("cll1brionac4thlegionhelldiver", out var tempDir);
        try
        {
            var router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);

            // 1. CLL1: player on top layer out-of-combat keeps TopBounds without resetting to BottomBounds.
            var cll1 = ActivateRouterBoss(router, 920u, 0x2ECCu, new Vector3(80f, 249.5f, -222f), new Vector3(80f, 249.5f, -220f), inCombat: false);
            var topPlayerOoc = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, InCombat = false, PositionYalms = new Vector3(80f, 249.5f, -220f) };
            for (var t = 1f; t <= 3f; t += 1f)
            {
                var w = new EncounterWorldView { NowSec = t, Player = topPlayerOoc, PlayerSlot = 0, Arena = cll1.CurrentBounds, RunState = cll1.RunState };
                cll1.Update(in w);
                Assert.Equal(-222f, cll1.CurrentBounds.CenterXZ.Y, 1);
            }

            // 2. CLL4: mid-combat death keeps BottomShrunk (30y); out-of-combat wipe resets to BottomInitial (34.5y); OOC top stays TopInitial (24.5y).
            var cll4 = ActivateRouterBoss(router, 920u, 0x2EBDu, new Vector3(80f, 250f, -813f), new Vector3(80f, 250f, -810f), inCombat: true);
            var pBottomCombat = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, InCombat = true, IsDead = false, PositionYalms = new Vector3(80f, 250f, -810f) };
            var w1 = new EncounterWorldView { NowSec = 5f, Player = pBottomCombat, PlayerSlot = 0, Arena = cll4.CurrentBounds, RunState = cll4.RunState };
            cll4.Update(in w1);

            var deathwall = new EncounterActor { EntityId = 8001UL, DataId = 0x1EB03Cu, PositionYalms = new Vector3(80f, 250f, -813f) };
            cll4.DispatchActorCreated(in deathwall, 6f);
            var w2 = w1 with { NowSec = 6.1f };
            cll4.Update(in w2);
            Assert.Equal(30f, cll4.CurrentBounds.HalfWidthOrRadius, 2);

            // Mid-combat death must NOT reset shrunk arena.
            var pMidCombatDead = pBottomCombat with { IsDead = true, InCombat = true };
            var w3 = w1 with { NowSec = 7f, Player = pMidCombatDead };
            cll4.Update(in w3);
            Assert.Equal(30f, cll4.CurrentBounds.HalfWidthOrRadius, 2);

            // Out-of-combat wipe resets shrunk arena back to initial 34.5y.
            var pOoc = pBottomCombat with { IsDead = false, InCombat = false };
            var w4 = w1 with { NowSec = 8f, Player = pOoc };
            cll4.Update(in w4);
            Assert.Equal(34.5f, cll4.CurrentBounds.HalfWidthOrRadius, 2);

            // Out-of-combat on Lyon top layer stays on TopInitial (24.5y).
            var pTopOoc = pOoc with { PositionYalms = new Vector3(80f, 260f, -874f) };
            var w5 = w1 with { NowSec = 9f, Player = pTopOoc };
            cll4.Update(in w5);
            Assert.Equal(24.5f, cll4.CurrentBounds.HalfWidthOrRadius, 2);
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void Cll1Orbs_CE13DeadLeaves_CE34DemonEye_PerCasterFinishPreservesRemainingEntries()
    {
        using var loaded = LoadDutyScript("cll1brionac4thlegionhelldiver", out var tempDir);
        try
        {
            var router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);

            // 1. CLL1 orbs: orb1 finishing Lightburst must preserve orb2 ShadowBurst.
            var cll1 = ActivateRouterBoss(router, 920u, 0x2ECCu, new Vector3(80f, 249.5f, -222f), new Vector3(80f, 249.5f, -220f));
            var orb1 = new EncounterActor { EntityId = 3001UL, DataId = 0x2ECDu, PositionYalms = new Vector3(70f, 249.5f, -222f) };
            var orb2 = new EncounterActor { EntityId = 3002UL, DataId = 0x2ECEu, PositionYalms = new Vector3(90f, 249.5f, -222f) };
            cll1.DispatchActorCreated(in orb1, 10f);
            cll1.DispatchActorCreated(in orb2, 10f);
            cll1.DispatchCastFinished(in orb1, new ActorCastInfo { ActionId = 20945u }, 12f);

            var topPlayer = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(80f, 249.5f, -220f) };
            var sink1 = UpdateAndEmit(cll1, new EncounterWorldView { NowSec = 12.1f, Player = topPlayer, PlayerSlot = 0, Arena = cll1.CurrentBounds, RunState = cll1.RunState });
            var remOrb = Assert.Single(sink1.Hazards.ToArray());
            Assert.Equal(20946u, remOrb.ActionId);

            // 2. CE13DeadLeaves: caster1 finishing Tender cone preserves caster2 Tender cone and emits explicit actionId.
            var ce13 = ActivateRouterBoss(router, 920u, 0x2E2Fu, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 5f));
            var pCe13 = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(0f, 0f, 5f) };
            ce13.DispatchStatusGain(in pCe13, new ActorStatusEvent { StatusId = 2301u }, 10f);
            var h1 = new EncounterActor { EntityId = 4001UL, PositionYalms = new Vector3(-5f, 0f, 0f) };
            var h2 = new EncounterActor { EntityId = 4002UL, PositionYalms = new Vector3(5f, 0f, 0f) };
            ce13.DispatchCastStarted(in h1, new ActorCastInfo { ActionId = 20518u, HasLocation = true, LocationXZ = new Vector2(-5f, 0f), StartSec = 10f, EndSec = 15f }, 10f);
            ce13.DispatchCastStarted(in h2, new ActorCastInfo { ActionId = 20518u, HasLocation = true, LocationXZ = new Vector2(5f, 0f), StartSec = 10f, EndSec = 15f }, 10f);
            ce13.DispatchCastFinished(in h1, new ActorCastInfo { ActionId = 20518u, HasLocation = true, LocationXZ = new Vector2(-5f, 0f) }, 14f);

            var sink2 = UpdateAndEmit(ce13, new EncounterWorldView { NowSec = 14.1f, Player = pCe13, PlayerSlot = 0, Arena = ce13.CurrentBounds, RunState = ce13.RunState });
            var remCone = Assert.Single(sink2.Hazards.ToArray(), h => h.ActionId == 20518u);
            Assert.Equal(new Vector2(5f, 0f), remCone.Origin);

            // 3. CE34DemonEye: eye1 finishing FalseDemonEye preserves eye2 inverted gaze override.
            var ce34 = ActivateRouterBoss(router, 920u, 0x2ECFu, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 5f));
            var eye1 = new EncounterActor { EntityId = 5001UL, PositionYalms = new Vector3(-10f, 0f, 0f) };
            var eye2 = new EncounterActor { EntityId = 5002UL, PositionYalms = new Vector3(10f, 0f, 0f) };
            var boss34 = new EncounterActor { EntityId = 2001UL, DataId = 0x2ECFu };
            ce34.DispatchCastStarted(in eye1, new ActorCastInfo { ActionId = 20962u, HasLocation = true, LocationXZ = new Vector2(-10f, 0f), StartSec = 10f, EndSec = 15f }, 10f);
            ce34.DispatchCastStarted(in eye2, new ActorCastInfo { ActionId = 20962u, HasLocation = true, LocationXZ = new Vector2(10f, 0f), StartSec = 10f, EndSec = 15f }, 10f);
            ce34.DispatchCastStarted(in boss34, new ActorCastInfo { ActionId = 20961u, StartSec = 10f, EndSec = 15f }, 10f);
            ce34.DispatchCastFinished(in eye1, new ActorCastInfo { ActionId = 20962u, HasLocation = true, LocationXZ = new Vector2(-10f, 0f) }, 14f);

            var sink3 = UpdateAndEmit(ce34, new EncounterWorldView { NowSec = 14.1f, Player = pCe13, PlayerSlot = 0, Arena = ce34.CurrentBounds, RunState = ce34.RunState });
            var gaze = Assert.Single(sink3.Gazes.ToArray());
            Assert.Equal(new Vector2(10f, 0f), gaze.OriginXZ);
            Assert.Equal(1, gaze.ExtraParam);
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void CriticalEngagement_CE44TowerfallPreservesAppearAoe_AndDuel4SecondConePerCaster()
    {
        using var loaded = LoadDutyScript("criticalengagement", out var tempDir);
        try
        {
            var router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var player = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(330f, 0f, 390f) };

            // 1. CE44: Towerfall finishing on tower1 must NOT wipe active ControlTowerAppear cast from tower2.
            var ce44 = ActivateRouterBoss(router, 975u, 0x2DD2u, new Vector3(330f, 0f, 390f), new Vector3(330f, 0f, 395f));
            var t1 = new EncounterActor { EntityId = 6001UL, PositionYalms = new Vector3(320f, 0f, 390f) };
            var t2 = new EncounterActor { EntityId = 6002UL, PositionYalms = new Vector3(340f, 0f, 390f) };
            ce44.DispatchCastStarted(in t1, new ActorCastInfo { ActionId = 23830u, HasLocation = true, LocationXZ = new Vector2(320f, 390f), StartSec = 10f, EndSec = 14f }, 10f);
            ce44.DispatchCastFinished(in t1, new ActorCastInfo { ActionId = 23830u, HasLocation = true, LocationXZ = new Vector2(320f, 390f) }, 14f);
            ce44.DispatchCastStarted(in t2, new ActorCastInfo { ActionId = 23830u, HasLocation = true, LocationXZ = new Vector2(340f, 390f), StartSec = 15f, EndSec = 19f }, 15f);
            ce44.DispatchCastFinished(in t1, new ActorCastInfo { ActionId = 23818u }, 16f);

            var sink1 = UpdateAndEmit(ce44, new EncounterWorldView { NowSec = 16.1f, Player = player, PlayerSlot = 0, Arena = ce44.CurrentBounds, RunState = ce44.RunState });
            var appearHz = Assert.Single(sink1.Hazards.ToArray(), h => h.ActionId == 23830u);
            Assert.Equal(new Vector2(340f, 390f), appearHz.Origin);

            // 2. Duel4: first AidCutterAoe2 finishing must preserve second AidCutterAoe2 caster.
            var duel4 = ActivateRouterBoss(router, 975u, 0x3261u, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 5f));
            var arm1 = new EncounterActor { EntityId = 7001UL, PositionYalms = new Vector3(-5f, 0f, 0f) };
            var arm2 = new EncounterActor { EntityId = 7002UL, PositionYalms = new Vector3(5f, 0f, 0f) };
            duel4.DispatchCastStarted(in arm1, new ActorCastInfo { ActionId = 24254u, HasLocation = true, LocationXZ = new Vector2(-5f, 0f), StartSec = 20f, EndSec = 22f }, 20f);
            duel4.DispatchCastStarted(in arm2, new ActorCastInfo { ActionId = 24254u, HasLocation = true, LocationXZ = new Vector2(5f, 0f), StartSec = 20f, EndSec = 22.5f }, 20f);
            duel4.DispatchCastFinished(in arm1, new ActorCastInfo { ActionId = 24254u, HasLocation = true, LocationXZ = new Vector2(-5f, 0f) }, 22f);

            var sink2 = UpdateAndEmit(duel4, new EncounterWorldView { NowSec = 22.1f, Player = player, PlayerSlot = 0, Arena = duel4.CurrentBounds, RunState = duel4.RunState });
            var coneHz = Assert.Single(sink2.Hazards.ToArray(), h => h.ActionId == 24254u);
            Assert.Equal(new Vector2(5f, 0f), coneHz.Origin);
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void D06DeadEndsAndD13Burn_PerCasterFinishPreservesRemainingHazards()
    {
        using var loadedD06 = LoadDutyScript("d06dead_ends", out var tempD06);
        using var loadedD13 = LoadDutyScript("d13burn", out var tempD13);
        try
        {
            var player = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(-105f, 0f, -210f) };

            // 1. D062Peacekeeper: finishing Peacefire #1 keeps knockback cone for Peacefire #2.
            var d06Router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loadedD06.Script);
            var d062 = ActivateRouterBoss(d06Router, 973u, 0x34C6u, new Vector3(-105f, 0f, -210f), new Vector3(-105f, 0f, -208f));
            var boss06 = new EncounterActor { EntityId = 2001UL, DataId = 0x34C6u, PositionYalms = new Vector3(-105f, 0f, -210f) };
            var pf1 = new EncounterActor { EntityId = 3101UL, PositionYalms = new Vector3(-105f, 0f, -220f) };
            var pf2 = new EncounterActor { EntityId = 3102UL, PositionYalms = new Vector3(-95f, 0f, -210f) };
            d062.DispatchCastStarted(in boss06, new ActorCastInfo { ActionId = 25931u, HasLocation = true, LocationXZ = new Vector2(-105f, -210f), StartSec = 10f, EndSec = 16f }, 10f);
            d062.DispatchCastStarted(in pf1, new ActorCastInfo { ActionId = 25934u, HasLocation = true, LocationXZ = new Vector2(-105f, -220f), StartSec = 10f, EndSec = 14f }, 10f);
            d062.DispatchCastStarted(in pf2, new ActorCastInfo { ActionId = 25934u, HasLocation = true, LocationXZ = new Vector2(-95f, -210f), StartSec = 10f, EndSec = 16f }, 10f);
            d062.DispatchCastFinished(in pf1, new ActorCastInfo { ActionId = 25934u, HasLocation = true, LocationXZ = new Vector2(-105f, -220f) }, 14f);

            var sink06 = UpdateAndEmit(d062, new EncounterWorldView { NowSec = 14.1f, Player = player, PlayerSlot = 0, Arena = d062.CurrentBounds, RunState = d062.RunState });
            var kbCones = Array.FindAll(sink06.Hazards.ToArray(), h => h.ActionId == 25931u && h.Kind == HazardKind.Cone);
            Assert.Single(kbCones);

            // 2. D133MistDragon: FogPlumeCross finish on pos1 preserves crosses on pos2.
            var d13Router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loadedD13.Script);
            var d133 = ActivateRouterBoss(d13Router, 789u, 0x2431u, new Vector3(-300f, 0f, -400f), new Vector3(-300f, 0f, -395f));
            var fp1 = new EncounterActor { EntityId = 3201UL, PositionYalms = new Vector3(-310f, 0f, -400f) };
            var fp2 = new EncounterActor { EntityId = 3202UL, PositionYalms = new Vector3(-290f, 0f, -400f) };
            d133.DispatchCastStarted(in fp1, new ActorCastInfo { ActionId = 12613u, HasLocation = true, LocationXZ = new Vector2(-310f, -400f), StartSec = 10f, EndSec = 13f }, 10f);
            d133.DispatchCastStarted(in fp2, new ActorCastInfo { ActionId = 12613u, HasLocation = true, LocationXZ = new Vector2(-290f, -400f), StartSec = 10f, EndSec = 13f }, 10f);
            d133.DispatchCastFinished(in fp1, new ActorCastInfo { ActionId = 12614u, HasLocation = true, LocationXZ = new Vector2(-310f, -400f) }, 16f);

            var sink13 = UpdateAndEmit(d133, new EncounterWorldView { NowSec = 16.1f, Player = player, PlayerSlot = 0, Arena = d133.CurrentBounds, RunState = d133.RunState });
            var crosses = Array.FindAll(sink13.Hazards.ToArray(), h => h.ActionId == 12614u);
            Assert.Equal(2, crosses.Length);
            Assert.All(crosses, c => Assert.Equal(new Vector2(-290f, -400f), c.Origin));
        }
        finally
        {
            TryDelete(tempD06);
            TryDelete(tempD13);
        }
    }

    [Fact]
    public void Ex72_BlessedBarricadeSpearpointPush_AndShockTowers1_PerCasterRemoval()
    {
        using var loaded = LoadDutyScript("ex72", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var player = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(100f, 0f, 100f) };

            // 1. BlessedBarricade SpearpointPush: shade1 finish keeps shade2 cone/rect active.
            var shade1 = new EncounterActor { EntityId = 4101UL, PositionYalms = new Vector3(92f, 0f, 100f) };
            var shade2 = new EncounterActor { EntityId = 4102UL, PositionYalms = new Vector3(108f, 0f, 100f) };
            module.DispatchCastStarted(in shade1, new ActorCastInfo { ActionId = 43188u, HasLocation = true, LocationXZ = new Vector2(92f, 100f), StartSec = 10f, EndSec = 12.2f }, 10f);
            module.DispatchCastStarted(in shade2, new ActorCastInfo { ActionId = 43188u, HasLocation = true, LocationXZ = new Vector2(108f, 100f), StartSec = 10f, EndSec = 12.5f }, 10f);
            module.DispatchCastFinished(in shade1, new ActorCastInfo { ActionId = 43188u, HasLocation = true, LocationXZ = new Vector2(92f, 100f) }, 12.2f);

            var sink1 = UpdateAndEmit(module, new EncounterWorldView { NowSec = 12.3f, Player = player, PlayerSlot = 0, Arena = module.CurrentBounds, RunState = module.RunState });
            var remPush = Assert.Single(sink1.Hazards.ToArray(), h => h.ActionId == 43188u);
            Assert.Equal(new Vector2(108f, 100f), remPush.Origin);

            // 2. ShockAndTowers1: tower1 cancel removes only tower1, preserving tower2 slot.
            var t1 = new EncounterActor { EntityId = 4201UL, PositionYalms = new Vector3(94f, 0f, 94f) };
            var t2 = new EncounterActor { EntityId = 4202UL, PositionYalms = new Vector3(106f, 0f, 106f) };
            module.DispatchCastStarted(in t1, new ActorCastInfo { ActionId = 43226u, HasLocation = true, LocationXZ = new Vector2(94f, 94f), StartSec = 20f, EndSec = 27f }, 20f);
            module.DispatchCastStarted(in t2, new ActorCastInfo { ActionId = 43226u, HasLocation = true, LocationXZ = new Vector2(106f, 106f), StartSec = 20f, EndSec = 27f }, 20f);
            module.DispatchCastCancelled(in t1, new ActorCastInfo { ActionId = 43226u, HasLocation = true, LocationXZ = new Vector2(94f, 94f) }, 22f);

            var sink2 = UpdateAndEmit(module, new EncounterWorldView { NowSec = 22.1f, Player = player, PlayerSlot = 0, Arena = module.CurrentBounds, RunState = module.RunState });
            var assign = Assert.Single(sink2.SlotAssignments.ToArray(), s => s.RuleId == 72240u);
            Assert.Equal(1, assign.SlotCount);
            Assert.Equal(new Vector2(106f, 106f), assign.Slots[0].AnchorXZ);
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void P6sHegemone_SpreadStackExclusion_FirstSpreadFinishPreservesSecondSpreadExclusion()
    {
        using var loaded = LoadDutyScript("p6shegemone", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var p0 = new EncounterActor { EntityId = 1001UL, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(100f, 0f, 105f) };
            var p1 = new EncounterActor { EntityId = 1002UL, PartySlot = 1, PositionYalms = new Vector3(95f, 0f, 100f) };
            var p2 = new EncounterActor { EntityId = 1003UL, PartySlot = 2, PositionYalms = new Vector3(105f, 0f, 100f) };
            var c1 = new EncounterActor { EntityId = 5101UL };
            var c2 = new EncounterActor { EntityId = 5102UL };
            var cStack = new EncounterActor { EntityId = 5103UL };

            module.DispatchCastStarted(in c1, new ActorCastInfo { ActionId = 30862u, TargetEntityId = p1.EntityId, StartSec = 10f, EndSec = 15f }, 10f);
            module.DispatchCastStarted(in c2, new ActorCastInfo { ActionId = 30862u, TargetEntityId = p0.EntityId, StartSec = 10f, EndSec = 15.5f }, 10f);
            module.DispatchCastStarted(in cStack, new ActorCastInfo { ActionId = 30866u, TargetEntityId = p2.EntityId, StartSec = 10f, EndSec = 16f }, 10f);

            var world = new EncounterWorldView
            {
                NowSec = 12f,
                Player = p0,
                PlayerSlot = 0,
                Party = [p0, p1, p2],
                Actors = [p0, p1, p2],
                Arena = module.CurrentBounds,
                RunState = module.RunState
            };
            module.Update(in world);

            // c1 finishes early: p0 must STILL be forbidden from joining the 30866u stack!
            module.DispatchCastFinished(in c1, new ActorCastInfo { ActionId = 30862u, TargetEntityId = p1.EntityId }, 15f);
            var worldAfter = world with { NowSec = 15.1f };
            var sink = UpdateAndEmit(module, in worldAfter);

            Assert.Equal(GoalKind.None, sink.Goal.Kind);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 30866u);
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void PilgrimsTraverse1286_SpineshotAndOneTwoStoneMarch_ActionIdsAndPerCasterFinish()
    {
        using var loaded = LoadDutyScript("pilgrimstraverse_1286", out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var player = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(-600f, 0f, -300f) };
            var boss = new EncounterActor { EntityId = 2001UL, PositionYalms = new Vector3(-600f, 0f, -300f) };

            // 1. Spineshot emits both opposing cones with explicit AidSpineshot (44872u).
            module.DispatchCastStarted(in boss, new ActorCastInfo
            {
                ActionId = 44866u, HasLocation = true, LocationXZ = new Vector2(-600f, -300f), RotationRad = 0f,
                StartSec = 10f, EndSec = 15f
            }, 10f);
            var sink1 = UpdateAndEmit(module, new EncounterWorldView { NowSec = 11f, Player = player, PlayerSlot = 0, Arena = module.CurrentBounds, RunState = module.RunState });
            var cones = Array.FindAll(sink1.Hazards.ToArray(), h => h.Kind == HazardKind.Cone);
            Assert.Equal(2, cones.Length);
            Assert.All(cones, c => Assert.Equal(44872u, c.ActionId));
            module.DispatchEventCast(in boss, new ActorCastInfo { ActionId = 44872u }, 15f);

            // 2. OneTwoStoneMarch: 8 casters initialized; finishing 1 AidBig2 preserves remaining 7 with explicit actionIds.
            module.DispatchCastStarted(in boss, new ActorCastInfo { ActionId = 44862u, StartSec = 20f, EndSec = 22f }, 20f);
            for (var i = 0; i < 8; i++)
            {
                var isSmall = i < 4;
                var actor = new EncounterActor
                {
                    EntityId = 6000UL + (uint)i,
                    DataId = isSmall ? 0x49DFu : 0x49E0u,
                    PositionYalms = new Vector3(-615f + (i * 4f), 0f, -315f)
                };
                module.DispatchCastStarted(in actor, new ActorCastInfo { ActionId = isSmall ? 44864u : 44865u, StartSec = 21f, EndSec = 23f }, 21f);
            }
            module.DispatchMapEffect(new MapEffectEvent { Index = 0x00, State = 0x00020001u, ObservedAtSec = 22f });

            var firstBig = new EncounterActor { EntityId = 6004UL, DataId = 0x49E0u };
            module.DispatchCastFinished(in firstBig, new ActorCastInfo { ActionId = 44861u }, 30f);

            var sink2 = UpdateAndEmit(module, new EncounterWorldView { NowSec = 30.1f, Player = player, PlayerSlot = 0, Arena = module.CurrentBounds, RunState = module.RunState });
            var rects = Array.FindAll(sink2.Hazards.ToArray(), h => h.Kind == HazardKind.Rect);
            Assert.Equal(7, rects.Length);
            Assert.All(rects, r => Assert.True(r.ActionId is 44860u or 44861u, $"Expected AidSmall2/AidBig2, got {r.ActionId}."));
        }
        finally
        {
            TryDelete(tempDir);
        }
    }

    [Fact]
    public void MissingActionIdDuties_D10_DD774_PT1287_V20_EmitExplicitActionIds()
    {
        using var loadedD10 = LoadDutyScript("d10anamnesis_anyder", out var tempD10);
        using var loadedDd = LoadDutyScript("deepdungeon_774", out var tempDd);
        using var loadedPt = LoadDutyScript("pilgrimstraverse_1287", out var tempPt);
        using var loadedV20 = LoadDutyScript("v20shishuchochin", out var tempV20);
        try
        {
            // 1. d10anamnesis_anyder Wavebreaker -> ActionId 13268u.
            var d10Router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loadedD10.Script);
            var d103 = ActivateRouterBoss(d10Router, 898u, 0x2CFFu, new Vector3(0f, 0f, -450f), new Vector3(0f, 0f, -445f));
            var d10Player = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(0f, 0f, -445f) };
            var d10Helper = new EncounterActor { EntityId = 7101UL, PositionYalms = new Vector3(-10f, 0f, -450f), FacingRad = MathF.PI * 0.5f };
            d103.DispatchEventCast(in d10Helper, new ActorCastInfo { ActionId = 19333u }, 10f);
            var d10Sink = UpdateAndEmit(d103, new EncounterWorldView { NowSec = 11f, Player = d10Player, PlayerSlot = 0, Arena = d103.CurrentBounds, RunState = d103.RunState });
            Assert.Contains(d10Sink.Hazards.ToArray(), h => h.ActionId == 13268u);

            // 2. deepdungeon_774 Devour cone -> ActionId 12204u.
            var ddMod = Assert.IsAssignableFrom<EncounterModule>(loadedDd.Script);
            var ddSelf = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(-300f, 0f, -305f) };
            var ddAlly = new EncounterActor { EntityId = 1002UL, PartySlot = 1, PositionYalms = new Vector3(-295f, 0f, -300f) };
            var ddBoss = new EncounterActor { EntityId = 7201UL, IsHostile = true, PositionYalms = new Vector3(-300f, 0f, -300f) };
            ddMod.DispatchCastStarted(in ddBoss, new ActorCastInfo { ActionId = 12206u, TargetEntityId = ddAlly.EntityId, StartSec = 10f, EndSec = 15f }, 10f);
            var ddSink = UpdateAndEmit(ddMod, new EncounterWorldView { NowSec = 11f, Player = ddSelf, PlayerSlot = 0, Actors = [ddBoss, ddSelf, ddAlly], Party = [ddSelf, ddAlly], Arena = ddMod.CurrentBounds, RunState = ddMod.RunState });
            Assert.Contains(ddSink.Hazards.ToArray(), h => h.ActionId == 12204u && h.Kind == HazardKind.Cone);

            // 3. pilgrimstraverse_1287 OctupleSwipe -> ActionId 43434u.
            var ptMod = Assert.IsAssignableFrom<EncounterModule>(loadedPt.Script);
            var ptSelf = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(-600f, 0f, -300f) };
            var ptBoss = new EncounterActor { EntityId = 7301UL, IsHostile = true, PositionYalms = new Vector3(-600f, 0f, -300f) };
            ptMod.DispatchCastStarted(in ptBoss, new ActorCastInfo { ActionId = 43437u, HasLocation = true, LocationXZ = new Vector2(-600f, -300f), StartSec = 10f, EndSec = 11f }, 10f);
            var ptSink = UpdateAndEmit(ptMod, new EncounterWorldView { NowSec = 10.5f, Player = ptSelf, PlayerSlot = 0, Arena = ptMod.CurrentBounds, RunState = ptMod.RunState });
            Assert.Contains(ptSink.Hazards.ToArray(), h => h.ActionId == 43434u && h.Kind == HazardKind.Cone);

            // 4. v20shishuchochin GoraiFlameAndSulphur -> exact ActionIds 34010u/34011u/34013u/34014u.
            var v20Router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loadedV20.Script);
            var gorai = ActivateRouterBoss(v20Router, 1137u, 0x3F5Cu, new Vector3(741f, 0f, -190f), new Vector3(741f, 0f, -185f));
            var v20Self = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(741f, 0f, -185f) };
            var flame = new EncounterActor { EntityId = 7401UL, DataId = 0x1EB893u, PositionYalms = new Vector3(736f, 0f, -190f), FacingRad = 0f };
            var rock = new EncounterActor { EntityId = 7402UL, DataId = 0x1EB894u, PositionYalms = new Vector3(746f, 0f, -190f), FacingRad = 0f };
            var goraiBoss = new EncounterActor { EntityId = 2001UL, DataId = 0x3F5Cu };

            gorai.DispatchCastStarted(in goraiBoss, new ActorCastInfo { ActionId = 34008u, StartSec = 10f, EndSec = 15f }, 10f);
            var v20Expand = UpdateAndEmit(gorai, new EncounterWorldView { NowSec = 11f, Player = v20Self, PlayerSlot = 0, Actors = [goraiBoss, flame, rock, v20Self], Arena = gorai.CurrentBounds, RunState = gorai.RunState });
            Assert.Contains(v20Expand.Hazards.ToArray(), h => h.ActionId == 34010u && h.Kind == HazardKind.Rect);
            Assert.Contains(v20Expand.Hazards.ToArray(), h => h.ActionId == 34013u && h.Kind == HazardKind.Circle);

            gorai.DispatchEventCast(in goraiBoss, new ActorCastInfo { ActionId = 34010u }, 18f);
            gorai.DispatchCastStarted(in goraiBoss, new ActorCastInfo { ActionId = 34009u, StartSec = 20f, EndSec = 25f }, 20f);
            var v20Split = UpdateAndEmit(gorai, new EncounterWorldView { NowSec = 21f, Player = v20Self, PlayerSlot = 0, Actors = [goraiBoss, flame, rock, v20Self], Arena = gorai.CurrentBounds, RunState = gorai.RunState });
            Assert.Contains(v20Split.Hazards.ToArray(), h => h.ActionId == 34011u && h.Kind == HazardKind.Rect);
            Assert.Contains(v20Split.Hazards.ToArray(), h => h.ActionId == 34014u && h.Kind == HazardKind.Donut);
        }
        finally
        {
            TryDelete(tempD10);
            TryDelete(tempDd);
            TryDelete(tempPt);
            TryDelete(tempV20);
        }
    }

    [Fact]
    public void A30Shantoto_ShinryuParadoxFloorHoleHazardUsesLongPersistentHorizon()
    {
        using var loaded = LoadDutyScript("a30shantoto", out var tempDir);
        try
        {
            var router = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var shinryu = ActivateRouterBoss(router, 1368u, 0x4D92u, new Vector3(820f, 0f, -845f), new Vector3(820f, 0f, -835f));
            var player = new EncounterActor { EntityId = PlayerId, PartySlot = 0, IsLocalPlayer = true, PositionYalms = new Vector3(820f, 0f, -835f) };

            var sink = UpdateAndEmit(shinryu, new EncounterWorldView
            {
                NowSec = 25f,
                Player = player,
                PlayerSlot = 0,
                Arena = shinryu.CurrentBounds,
                RunState = shinryu.RunState
            });
            var hole = Assert.Single(sink.Hazards.ToArray(), h => h.Id == 0x93501u);
            Assert.True(hole.EndSec >= 25f + 1000f,
                $"Stationary floor hole hazard should use long persistent horizon, got EndSec={hole.EndSec}.");
        }
        finally
        {
            TryDelete(tempDir);
        }
    }
}
