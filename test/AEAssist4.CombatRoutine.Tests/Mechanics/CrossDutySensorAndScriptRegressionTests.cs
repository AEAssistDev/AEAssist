using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Mechanics;
using AEAssist4.Simulator.Mocks;
using AEAssist4.TargetSelector;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// 跨副本 AutoHazardSensor 连线/MapEffect 快照时机、多队友头标并发 SRD 晋升与脚本修复回归测试：
/// 覆盖敌对预告连线过滤、小队连线与 MapEffect 快照窗口、非脚本多队友分散头标晋升，
/// 以及 D02 直线分摊、M4S 2.3s 续期、D09 头标认领与 M8S 连线认领。
/// </summary>
public sealed class CrossDutySensorAndScriptRegressionTests
{
    private const ulong LocalPlayerId = 1000UL;
    private const ulong Ally1Id = 2001UL;
    private const ulong Ally2Id = 2002UL;
    private const ulong BossId = 9001UL;
    private const ulong CloneId = 9002UL;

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

    private static IMemApiData CreateEmptyActionGeometryData() =>
        DispatchProxyStub.Create<IMemApiData>((method, args) =>
        {
            if (method.Name == nameof(IMemApiData.TryGetActionGeometry) && args is { Length: 2 })
            {
                args[1] = default(ActionGeometryInfo);
                return false;
            }
            return DispatchProxyStub.Default(method.ReturnType);
        });

    private static EncounterScriptLoadResult CompileDutyScript(string relativePath, out string tempCacheDir)
    {
        tempCacheDir = Path.Combine(Path.GetTempPath(), $"ae4_cross_duty_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCacheDir);
        var fullPath = Path.Combine(FindRepoRoot(), relativePath);
        var compiler = new EncounterScriptCompiler();
        var loaded = compiler.CompileFromFiles([fullPath], tempCacheDir);
        Assert.True(loaded.Succeeded, $"Script compile failed ({relativePath}): {loaded.ErrorSummary}");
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

    private static PlayerSnapshot MakePlayer(Vector3 pos) =>
        new(LocalPlayerId, JobId.BlackMage, 100, pos, 0f, 100_000u, 100_000u, 10_000u, 10_000u, InCombat: true)
        {
            Role = JobRole.MagicDps
        };

    private static PartyMemberSnapshot MakePartyMember(byte slot, ulong id, Vector3 pos, JobId job, JobRole role) =>
        new(slot, id, job, 100, 100_000u, 100_000u, 10_000u, 10_000u, false)
        {
            PositionYalms = pos,
            IsTargetable = true,
            Role = role
        };

    private static EntitySnapshot MakeBoss(ulong id, uint dataId, Vector3 pos) =>
        new(id, dataId, CombatEntityCategory.Hostile, pos, 4f, 0f, false, false, null, null,
            true, true, false, true, 10_000_000u, 10_000_000u, 0u, 0u, Ally1Id)
        {
            IsBoss = true,
            ObjectKind = EntityObjectKind.BattleNpc
        };

    private static EntitySnapshot MakeAllyEntity(ulong id, Vector3 pos, JobRole role) =>
        new(id, 0u, CombatEntityCategory.PartyMember, pos, 0.5f, 0f, false, false, null, null,
            true, false, false, true, 100_000u, 100_000u, 10_000u, 10_000u, null)
        {
            Role = role,
            ObjectKind = EntityObjectKind.BattleNpc
        };

    [Fact]
    public void AutoHazardSensorSkipsEnemyTelegraphTethersAndUsesSnapshotStartSecOnPartyTetherAndMapEffect()
    {
        var sensor = new AutoHazardSensor(CreateEmptyActionGeometryData());
        var playerPos = new Vector3(0f, 0f, 0f);
        var allyPos = new Vector3(8f, 0f, 0f);
        var bossPos = new Vector3(0f, 0f, -10f);
        var clonePos = new Vector3(12f, 0f, -10f);

        var entities = new[]
        {
            MakeBoss(BossId, 0x1000u, bossPos),
            MakeBoss(CloneId, 0x1001u, clonePos),
            MakeAllyEntity(Ally1Id, allyPos, JobRole.Healer)
        };
        var party = new[]
        {
            MakePartyMember(1, LocalPlayerId, playerPos, JobId.BlackMage, JobRole.MagicDps),
            MakePartyMember(2, Ally1Id, allyPos, JobId.WhiteMage, JobRole.Healer)
        };

        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(20_000L, 9999u, 1UL),
            Player = MakePlayer(playerPos),
            Entities = entities,
            Party = party,
            Events = new CombatEventBatch(19_984L, 20_000L, new EventLoss(EventLossKind.Complete, null),
                new CombatEvent[]
                {
                    // Enemy-to-enemy telegraph tether -> must NOT materialize.
                    new(CombatEventKind.Tether, BossId, 86u, 20_000L, SourceOrdinal: 2, SourceSequence: 1, TargetObjectId: CloneId),
                    // Boss-to-ally tether -> materializes with snapshot StartSec (20 + 5.65 = 25.65s).
                    new(CombatEventKind.Tether, BossId, 87u, 20_000L, SourceOrdinal: 2, SourceSequence: 2, TargetObjectId: Ally1Id),
                    // Positioned MapEffect -> materializes with snapshot StartSec (20 + 4.15 = 24.15s).
                    new(CombatEventKind.MapEffect, BossId, 0x00020001u, 20_000L, SourceOrdinal: 2, SourceSequence: 3, AuxiliaryValue: 1u)
                    {
                        EffectPositionYalms = new Vector3(-5f, 0f, 5f)
                    }
                })
        };

        Span<HazardPrimitive> dest = new HazardPrimitive[8];
        Span<HazardMetadata> meta = stackalloc HazardMetadata[8];
        var count = sensor.SenseHazards(in frame, dest, meta, nowSec: 20.0f);

        Assert.Equal(2, count);
        var tetherHz = Assert.Single(dest[..count].ToArray(), h => h.Kind == HazardKind.Capsule);
        Assert.Equal(HazardCertainty.AllyOwnedDynamic, tetherHz.Certainty);
        Assert.Equal(Ally1Id, tetherHz.OwnerEntityId);
        Assert.InRange(tetherHz.StartSec, 25.64f, 25.66f);
        Assert.InRange(tetherHz.EndSec, 25.99f, 26.01f);

        var mapHz = Assert.Single(dest[..count].ToArray(), h => h.Kind == HazardKind.Circle);
        Assert.InRange(mapHz.StartSec, 24.14f, 24.16f);
        Assert.InRange(mapHz.EndSec, 24.49f, 24.51f);
    }

    [Fact]
    public void YolAimsTheConeAtTheMarkedAllyUntilTheActionResolves()
    {
        using var loaded = CompileDutyScript("data/duties/scripts/d03bardams_mettle/D03bardamsMettleEncounterScript.cs", out var cache);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var player = new Vector3(37.712f, 0f, -484.104f);
            var ally = new Vector3(16.22f, 0f, -479.912f);
            var yol = MakeBoss(BossId, 6822u, new Vector3(23.972f, 0f, -475.517f)) with { IsTargetable = false };
            var add = MakeBoss(CloneId, 0x1AA7u, new Vector3(24f, 0f, -470f));

            void Advance(long now, EntitySnapshot enemy, params CombatEvent[] events)
            {
                var frame = new CombatFrame
                {
                    Header = new CombatFrameHeader(now, 1143u, 1UL),
                    Player = MakePlayer(player),
                    Entities = new[] { enemy, MakeAllyEntity(Ally1Id, ally, JobRole.Healer) },
                    Party = new[]
                    {
                        MakePartyMember(1, LocalPlayerId, player, JobId.BlackMage, JobRole.MagicDps),
                        MakePartyMember(2, Ally1Id, ally, JobId.WhiteMage, JobRole.Healer)
                    },
                    Events = new CombatEventBatch(now - 16, now, new EventLoss(EventLossKind.Complete, null), events)
                };
                var module = script.SyncActiveBoss(in frame);
                var world = tracker.ProcessFrame(in frame, module);
                sink.BeginFrame(world.NowSec);
                script.Update(in world);
                script.Emit(in world, sink);
            }

            var mark = new CombatEvent(CombatEventKind.Headmarker, Ally1Id, 16u, 1000, 2, 1, TargetObjectId: Ally1Id);
            Advance(1000, yol, mark);
            var cone = Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(7951u, sink.HazardMeta[0].ActionId);
            Assert.Equal(HazardKind.Cone, cone.Kind);
            Assert.Equal(HazardCertainty.AllyOwnedDynamic, cone.Certainty);
            Assert.Equal(Ally1Id, cone.OwnerEntityId);
            Assert.Equal(new Vector2(23.972f, -475.517f), cone.Origin);
            Assert.True(cone.SignedDistance(new Vector2(ally.X, ally.Z)) < 0f);
            Assert.True(cone.SignedDistance(new Vector2(player.X, player.Z)) > 0f);
            Assert.InRange(5.328f, cone.StartSec, cone.EndSec);

            ally = new Vector3(35.463f, 0f, -487.634f);
            Advance(6313, yol, new CombatEvent(CombatEventKind.ActionEffect, CloneId, 7951u, 6313, 2, 2, LocalPlayerId));
            cone = Assert.Single(sink.Hazards.ToArray());
            Assert.InRange(cone.FacingRadians, 2.38f, 2.39f);
            Assert.True(cone.SignedDistance(new Vector2(player.X, player.Z)) < 0f);
            Advance(6328, yol, new CombatEvent(CombatEventKind.ActionEffect, BossId, 7951u, 6328, 2, 3, LocalPlayerId));
            Assert.True(sink.Hazards.IsEmpty);

            Advance(7000, yol, new CombatEvent(CombatEventKind.Headmarker, LocalPlayerId, 16u, 7000, 2, 4, LocalPlayerId));
            Assert.True(sink.Hazards.IsEmpty);
            Advance(8000, add, mark with { ObservedAtMs = 8000, SourceSequence = 5 });
            Assert.True(sink.Hazards.IsEmpty);
            Advance(8100, yol);
            Assert.Single(sink.Hazards.ToArray());
            Advance(8200, add);
            Assert.True(sink.Hazards.IsEmpty);
            Advance(14000, yol);
            Assert.True(sink.Hazards.IsEmpty);
        }
        finally
        {
            TryDeleteTempDir(cache);
        }
    }

    [Fact]
    public void UnscriptedMultiAllyHeadmarkerSpreadsPromoteImmediatelyThroughCooperativeHazardResolver()
    {
        var sensor = new AutoHazardSensor(CreateEmptyActionGeometryData());
        var playerPos = new Vector3(0f, 0f, 0f);
        var ally1Pos = new Vector3(1.5f, 0f, 0f);
        var ally2Pos = new Vector3(9f, 0f, 0f);

        var party = new[]
        {
            MakePartyMember(1, LocalPlayerId, playerPos, JobId.BlackMage, JobRole.MagicDps),
            MakePartyMember(2, Ally1Id, ally1Pos, JobId.WhiteMage, JobRole.Healer),
            MakePartyMember(3, Ally2Id, ally2Pos, JobId.Monk, JobRole.MeleeDps)
        };
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(30_000L, 9999u, 1UL),
            Player = MakePlayer(playerPos),
            Entities = new[] { MakeAllyEntity(Ally1Id, ally1Pos, JobRole.Healer), MakeAllyEntity(Ally2Id, ally2Pos, JobRole.MeleeDps) },
            Party = party,
            Events = new CombatEventBatch(29_984L, 30_000L, new EventLoss(EventLossKind.Complete, null),
                new CombatEvent[]
                {
                    new(CombatEventKind.Headmarker, LocalPlayerId, 345u, 30_000L, SourceOrdinal: 2, SourceSequence: 1, TargetObjectId: LocalPlayerId),
                    new(CombatEventKind.Headmarker, Ally1Id, 345u, 30_000L, SourceOrdinal: 2, SourceSequence: 2, TargetObjectId: Ally1Id),
                    new(CombatEventKind.Headmarker, Ally2Id, 345u, 30_000L, SourceOrdinal: 2, SourceSequence: 3, TargetObjectId: Ally2Id)
                })
        };

        Span<HazardPrimitive> sensed = new HazardPrimitive[8];
        var sensedCount = sensor.SenseHazards(in frame, sensed, nowSec: 30.0f);
        Assert.Equal(2, sensedCount);

        var kinematics = new AllyKinematicsTracker();
        kinematics.Update(
            [
                new AllySnapshot { EntityId = Ally1Id, Position = new Vector2(1.5f, 0f), Role = JobRole.Healer },
                new AllySnapshot { EntityId = Ally2Id, Position = new Vector2(9f, 0f), Role = JobRole.MeleeDps }
            ],
            Vector2.Zero,
            nowSec: 30.0f);

        var resolver = new CooperativeHazardResolver();
        Span<HazardPrimitive> resolved = new HazardPrimitive[8];
        Span<CooperativeHazardVisual> visuals = stackalloc CooperativeHazardVisual[8];
        var output = resolver.Resolve(sensed[..sensedCount], kinematics, SrdResolverOptions.Default, Vector2.Zero, 6f, 30.0f, 0.25f, resolved, visuals);

        Assert.Equal(2, output.ResolvedHazardCount);
        Assert.Equal(HazardCertainty.DeterministicStatic, resolved[0].Certainty);
        Assert.Equal(HazardCertainty.DeterministicStatic, resolved[1].Certainty);
    }

    [Fact]
    public void BardamTrialReleasesForbiddenTargetsBeforeTheNextTrashPull()
    {
        using var loaded = CompileDutyScript("data/duties/scripts/d03bardams_mettle/D03bardamsMettleEncounterScript.cs", out var cache);
        try
        {
            var script = Assert.IsAssignableFrom<MultiBossEncounterScript>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var targets = DispatchProxyStub.Create<IMemApiTarget>((method, _) =>
                method.Name == nameof(IMemApiTarget.TrySetHostileTarget) ? true : DispatchProxyStub.Default(method.ReturnType));
            var selector = new TargetSelectorService(
                new Configuration { TargetSelector = new() { Enabled = true, KeepCurrentTarget = true } },
                targets, [], priorityTargetSource: sink);

            CombatFrame Advance(long now, Vector3 position, bool inCombat, params EntitySnapshot[] enemies)
            {
                var frame = new CombatFrame
                {
                    Header = new CombatFrameHeader(now, 1143u, 1UL),
                    Encounter = new EncounterSnapshot(inCombat, now, null, 1143, 240, DutyState.InProgress, 1, false, true, false, 66),
                    Player = MakePlayer(position) with { InCombat = inCombat, JobId = JobId.Bard, Role = JobRole.RangedDps },
                    Entities = enemies,
                    EnemyList = new EnemyListSnapshot(Availability.Available, enemies.Select(e => new EnemyListEntry(e.ObjectId, 1)).ToArray())
                };
                var module = script.SyncActiveBoss(in frame);
                var world = tracker.ProcessFrame(in frame, module);
                sink.BeginFrame(world.NowSec);
                script.Update(in world);
                script.Emit(in world, sink);
                return frame;
            }

            var center = new Vector3(-28.5f, 0, -14.2f);
            var trial = Advance(1000, center, true, MakeBoss(BossId, 6821, center));
            Assert.True(sink.ForbidAllTargets);
            Assert.False(selector.TrySelectTarget(in trial, out _));
            Advance(2000, center, true);
            Assert.True(sink.ForbidAllTargets);
            Advance(2500, new Vector3(-44.331f, 0, -206.875f), true);
            Assert.True(sink.ForbidAllTargets);
            Advance(3000, new Vector3(-26.499f, 0, -31.821f), false);
            Assert.True(sink.ForbidAllTargets);
            Advance(5000, new Vector3(-44.331f, 0, -206.875f), false);
            Assert.False(sink.ForbidAllTargets);

            var trash = MakeBoss(CloneId, 7016, new Vector3(25.409f, 0, -346.637f)) with { IsBoss = false };
            var pull = Advance(6000, new Vector3(25.751f, 0, -326.593f), true, trash);
            Assert.True(selector.TrySelectTarget(in pull, out var selected));
            Assert.Equal(CloneId, selected);
            Assert.False(sink.ForbidAllTargets);

            var yol = new Vector3(24, 0, -475.7f);
            Advance(8000, yol, true, MakeBoss(BossId, 6822, yol));
            Assert.True(sink.HasArenaBounds);
            Assert.Equal(new Vector2(24, -475.7f), sink.ArenaBounds.Center);
        }
        finally
        {
            TryDeleteTempDir(cache);
        }
    }

    [Fact]
    public void FixedDutyScriptsEmitLineStackCorridorRenewMultiHit2Point3SecAndRegisterHeadmarkerAndTetherOwnership()
    {
        // 1. D02 Worqor Zormor Boss 3 (Gurfurlur 0x415Fu) SledgeHammerLineStack emits GoalHintKind.LineStack.
        using (var d02 = CompileDutyScript(Path.Combine("data", "duties", "scripts", "d02worqor_zormor", "D02worqorZormorEncounterScript.cs"), out var cacheDir))
        {
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(d02.Script);
                var tracker = new EncounterWorldTracker();
                var sink = new EncounterMechanicSink();
                var bossPos = new Vector3(-54f, 0f, -195f);
                var allyPos = new Vector3(-54f, 0f, -185f);
                var playerPos = new Vector3(-48f, 0f, -190f);
                var frame = new CombatFrame
                {
                    Header = new CombatFrameHeader(10_000L, 1193u, 1UL),
                    Player = MakePlayer(playerPos),
                    Entities = new[] { MakeBoss(BossId, 0x415Fu, bossPos), MakeAllyEntity(Ally1Id, allyPos, JobRole.Healer) },
                    Party = new[]
                    {
                        MakePartyMember(1, LocalPlayerId, playerPos, JobId.BlackMage, JobRole.MagicDps),
                        MakePartyMember(2, Ally1Id, allyPos, JobId.WhiteMage, JobRole.Healer)
                    },
                    Events = new CombatEventBatch(9_984L, 10_000L, new EventLoss(EventLossKind.Complete, null),
                        new CombatEvent[] { new(CombatEventKind.ActionEffect, BossId, 36315u, 10_000L, SourceOrdinal: 2, SourceSequence: 1, TargetObjectId: Ally1Id) })
                };
                multi.SyncActiveBoss(in frame);
                var mod = multi.ActiveBossModule;
                Assert.NotNull(mod);
                var world = tracker.ProcessFrame(in frame, mod!);
                sink.BeginFrame(world.NowSec);
                mod.Update(in world);
                mod.Emit(in world, sink);
                Assert.True(sink.HasGoal);
                Assert.Equal(GoalHintKind.LineStack, sink.LastGoalHintKind);
                Assert.Equal(GoalKind.SoakCorridor, sink.Goal.Kind);
            }
            finally
            {
                TryDeleteTempDir(cacheDir);
            }
        }

        // 2. M8S registers explicit party tether IDs (e.g. Winds of Decay) in EngineOwnedTetherIds.
        using (var m8s = CompileDutyScript(Path.Combine("data", "duties", "scripts", "m8s", "M8sEncounterScript.cs"), out var cacheDir))
        {
            try
            {
                var tracker = new EncounterWorldTracker();
                var sink = new EncounterMechanicSink();
                var mod = Assert.IsAssignableFrom<EncounterModule>(m8s.Script);
                var frame = new CombatFrame
                {
                    Header = new CombatFrameHeader(10_000L, 1263u, 1UL),
                    Player = MakePlayer(new Vector3(100f, 0f, 100f)),
                    Entities = new[] { MakeBoss(BossId, 0x475Eu, new Vector3(100f, 0f, 95f)) },
                    Party = new[] { MakePartyMember(1, LocalPlayerId, new Vector3(100f, 0f, 100f), JobId.BlackMage, JobRole.MagicDps) }
                };
                var world = tracker.ProcessFrame(in frame, mod);
                sink.BeginFrame(world.NowSec);
                mod.Update(in world);
                mod.Emit(in world, sink);
                Assert.NotEmpty(sink.EngineOwnedTetherIds.ToArray());
            }
            finally
            {
                TryDeleteTempDir(cacheDir);
            }
        }

        // 3. M4S WickedBoltBlazeComponent renews subsequent multi-hit deadline by 2.3s (not 1.1s).
        using (var m4s = CompileDutyScript(Path.Combine("data", "duties", "scripts", "m4s", "M4sEncounterScript.cs"), out var cacheDir))
        {
            try
            {
                var tracker = new EncounterWorldTracker();
                var sink = new EncounterMechanicSink();
                var mod = Assert.IsAssignableFrom<EncounterModule>(m4s.Script);
                var playerPos = new Vector3(100f, 0f, 105f);
                var allyPos = new Vector3(100f, 0f, 100f);
                var entities = new[] { MakeBoss(BossId, 0x430Fu, new Vector3(100f, 0f, 95f)), MakeAllyEntity(Ally1Id, allyPos, JobRole.Healer) };
                var party = new[]
                {
                    MakePartyMember(1, LocalPlayerId, playerPos, JobId.BlackMage, JobRole.MagicDps),
                    MakePartyMember(2, Ally1Id, allyPos, JobId.WhiteMage, JobRole.Healer)
                };

                var iconFrame = new CombatFrame
                {
                    Header = new CombatFrameHeader(10_000L, 1232u, 1UL),
                    Player = MakePlayer(playerPos),
                    Entities = entities,
                    Party = party,
                    Events = new CombatEventBatch(9_984L, 10_000L, new EventLoss(EventLossKind.Complete, null),
                        new CombatEvent[]
                        {
                            new(CombatEventKind.Headmarker, Ally1Id, 316u, 10_000L, SourceOrdinal: 2, SourceSequence: 1, TargetObjectId: Ally1Id)
                        })
                };
                var w1 = tracker.ProcessFrame(in iconFrame, mod);
                sink.BeginFrame(w1.NowSec);
                mod.Update(in w1);
                mod.Emit(in w1, sink);

                var hitFrame = iconFrame with
                {
                    Header = new CombatFrameHeader(15_100L, 1232u, 1UL),
                    Events = new CombatEventBatch(15_084L, 15_100L, new EventLoss(EventLossKind.Complete, null),
                        new CombatEvent[]
                        {
                            new(CombatEventKind.ActionEffect, BossId, 38392u, 15_100L, SourceOrdinal: 2, SourceSequence: 2, TargetObjectId: Ally1Id)
                        })
                };
                var w2 = tracker.ProcessFrame(in hitFrame, mod);
                sink.BeginFrame(w2.NowSec);
                mod.Update(in w2);
                mod.Emit(in w2, sink);
                Assert.True(sink.HasGoal);
                Assert.InRange(sink.GoalDeadlineSec, w2.NowSec + 2.29f, w2.NowSec + 2.31f);
            }
            finally
            {
                TryDeleteTempDir(cacheDir);
            }
        }

        // 4. D09 Grand Cosmos Boss 3 (Lugus 0x2C13u) FiresDomainComponent registers headmarkers 50u..53u.
        using (var d09 = CompileDutyScript(Path.Combine("data", "duties", "scripts", "d09grand_cosmos", "D09grandCosmosEncounterScript.cs"), out var cacheDir))
        {
            try
            {
                var multi = Assert.IsAssignableFrom<MultiBossEncounterScript>(d09.Script);
                var tracker = new EncounterWorldTracker();
                var sink = new EncounterMechanicSink();
                var frame = new CombatFrame
                {
                    Header = new CombatFrameHeader(10_000L, 884u, 1UL),
                    Player = MakePlayer(new Vector3(0f, 0f, -340f)),
                    Entities = new[] { MakeBoss(BossId, 0x2C13u, new Vector3(0f, 0f, -340f)) },
                    Party = new[] { MakePartyMember(1, LocalPlayerId, new Vector3(0f, 0f, -340f), JobId.BlackMage, JobRole.MagicDps) }
                };
                multi.SyncActiveBoss(in frame);
                var mod = multi.ActiveBossModule;
                Assert.NotNull(mod);
                var world = tracker.ProcessFrame(in frame, mod!);
                sink.BeginFrame(world.NowSec);
                mod.Update(in world);
                mod.Emit(in world, sink);
                Assert.Contains(50u, sink.EngineOwnedHeadmarkerIds.ToArray());
                Assert.Contains(53u, sink.EngineOwnedHeadmarkerIds.ToArray());
            }
            finally
            {
                TryDeleteTempDir(cacheDir);
            }
        }
    }
}
