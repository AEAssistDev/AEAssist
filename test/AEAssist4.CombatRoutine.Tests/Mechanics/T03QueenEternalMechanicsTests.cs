using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Mechanics;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Mechanics;

/// <summary>
/// Unit regression tests for <c>t03queeneternal</c> (The Interphos Normal, Territory 1202, CFC 984):
/// verifies owned IDs (including Mitigation visual IDs), zero Extreme (ex71) ID contamination,
/// Status 4130 corrected to NoMovement (does not suppress actions), Legitimate Force 60x15 rect coverage,
/// Status 3815 Petrifaction mitigation hint, and Split/X/Default arena transitions.
/// </summary>
public sealed class T03QueenEternalMechanicsTests
{
    private const uint TerritoryInterphos = 1202u;
    private const uint OidBoss = 0x41C0u;
    private const ulong BossEntityId = 0x40000300UL;
    private const ulong SelfPlayerId = 0x10000021UL;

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

    private static EncounterScriptLoadResult LoadScript(out string tempCacheDir)
    {
        tempCacheDir = Path.Combine(Path.GetTempPath(), $"ae4_t03q_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempCacheDir);
        var scriptPath = Path.Combine(
            FindRepoRoot(), "data", "packs", "_official", "duties", "t03queeneternal", "scripts", "T03queeneternalEncounterScript.cs");
        var loaded = new EncounterScriptCompiler().CompileFromFiles([scriptPath], tempCacheDir);
        Assert.True(loaded.Succeeded, $"t03queeneternal compile failed: {loaded.ErrorSummary}");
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

    private static EntitySnapshot MakeBoss() => new(
        BossEntityId, OidBoss, CombatEntityCategory.Hostile,
        new Vector3(100f, 0f, 80f), 6f, 0f,
        false, false, null, null, true, true, false, true,
        10_000_000u, 10_000_000u, 0u, 0u, SelfPlayerId)
    { ObjectKind = EntityObjectKind.BattleNpc };

    private static float Step(
        EncounterModule module,
        EncounterWorldTracker tracker,
        EncounterMechanicSink sink,
        long nowMs,
        ref ulong frameIdx,
        Vector2 playerXZ,
        CombatEvent[] events)
    {
        var frame = new CombatFrame
        {
            Header = new CombatFrameHeader(nowMs, TerritoryInterphos, frameIdx++),
            Player = new PlayerSnapshot(
                SelfPlayerId, JobId.Paladin, 100, new Vector3(playerXZ.X, 0f, playerXZ.Y), 0f,
                150_000u, 150_000u, 10_000u, 10_000u, false, false, null, null, false, true, BossEntityId)
            { Role = JobRole.Tank },
            Entities = new EntitySnapshot[] { MakeBoss() },
            Party = new PartyMemberSnapshot[]
            {
                new(0, SelfPlayerId, JobId.Paladin, 100, 150_000u, 150_000u, 10_000u, 10_000u, false)
                { Role = JobRole.Tank, PositionYalms = new Vector3(playerXZ.X, 0f, playerXZ.Y) }
            },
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
    public void RegisterOwnedIds_CoversNormalActionsAndExcludesEx71Ids()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            Step(module, tracker, sink, 1_000L, ref frameIdx, new Vector2(100f, 100f), []);

            var ownedActions = sink.EngineOwnedActionIds.ToArray();
            uint[] expectedActions =
            [
                36602u, 36603u, 36604u, 36605u, 36606u, 36607u, 36608u,
                36609u, 36610u, 36611u, 36612u, 36613u,
                36614u, 36615u, 36616u, 36617u, 36618u,
                36622u, 36626u, 36632u, 36633u, 36634u, 36636u, 36637u,
                36638u, 36639u, 36640u, 36641u, 36642u, 36643u,
                36647u, 36651u, 36657u, 36658u, 36659u, 39518u, 40059u
            ];
            foreach (var id in expectedActions)
                Assert.Contains(id, ownedActions);

            Assert.Contains(327u, sink.EngineOwnedHeadmarkerIds.ToArray());
            Assert.Contains(55u, sink.EngineOwnedHeadmarkerIds.ToArray());
            Assert.Contains(75u, sink.EngineOwnedHeadmarkerIds.ToArray());
            Assert.Contains(179u, sink.EngineOwnedHeadmarkerIds.ToArray());
            Assert.Contains(521u, sink.EngineOwnedHeadmarkerIds.ToArray());
            Assert.Contains(1u, sink.EngineOwnedHeadmarkerIds.ToArray());
            Assert.Contains(39531u, ownedActions);
            Assert.Contains(36645u, ownedActions);

            // Must never contaminate with ex71-exclusive IDs.
            uint[] forbiddenEx71 = [40970u, 40972u, 40985u, 40990u, 40992u, 41003u, 41013u, 41025u, 41039u, 30354u, 30418u];
            foreach (var id in forbiddenEx71)
                Assert.DoesNotContain(id, ownedActions);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Status4130_SetsNoMovementWithoutSuppressingActions()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            // Event-only StatusApplied without a <=1.5s snapshot assumes default 15s remaining -> must NOT lock stillness early.
            Step(module, tracker, sink, 10_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.StatusApplied, BossEntityId, 4130u, 10_000L, 1, 1UL, TargetObjectId: SelfPlayerId, AuxiliaryValue: 1u)
            ]);

            Assert.Equal(WorldSpecialMode.None, sink.ImminentSpecialMode);
            Assert.False(sink.StillnessWindow.IsActive);

            // Once snapshot reports RemainingMs <= 1500, enforce NoMovement without suppressing actions.
            var finalFrame = new CombatFrame
            {
                Header = new CombatFrameHeader(15_000L, TerritoryInterphos, frameIdx++),
                Player = new PlayerSnapshot(
                    SelfPlayerId, JobId.Paladin, 100, new Vector3(100f, 0f, 100f), 0f,
                    150_000u, 150_000u, 10_000u, 10_000u, false, false, null, null, false, true, BossEntityId)
                { Role = JobRole.Tank },
                Entities = new EntitySnapshot[] { MakeBoss() },
                Party = new PartyMemberSnapshot[]
                {
                    new(0, SelfPlayerId, JobId.Paladin, 100, 150_000u, 150_000u, 10_000u, 10_000u, false)
                    { Role = JobRole.Tank, PositionYalms = new Vector3(100f, 0f, 100f) }
                },
                Statuses = new StatusSnapshot[] { new(SelfPlayerId, 4130u, BossEntityId, 1_500L, 1) },
                Events = new CombatEventBatch(14_984L, 15_000L, new EventLoss(EventLossKind.Complete, null), Array.Empty<CombatEvent>())
            };
            var finalWorld = tracker.ProcessFrame(in finalFrame, module);
            sink.BeginFrame(finalWorld.NowSec);
            module.Update(in finalWorld);
            module.Emit(in finalWorld, sink);

            Assert.Equal(WorldSpecialMode.NoMovement, sink.ImminentSpecialMode);
            Assert.False(sink.SuppressActions);
            Assert.True(sink.StillnessWindow.IsActive);

            Step(module, tracker, sink, 16_600L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.StatusRemoved, BossEntityId, 4130u, 16_600L, 1, 2UL, TargetObjectId: SelfPlayerId)
            ]);
            Assert.Equal(WorldSpecialMode.None, sink.ImminentSpecialMode);
            Assert.False(sink.StillnessWindow.IsActive);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void LegitimateForce_60x15Rect_EmitsWithDelayedSnapshotAndClearsOnFinish()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            var nowSec = Step(module, tracker, sink, 20_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, 36638u, 20_000L, 1, 1UL)
                {
                    EffectPositionYalms = new Vector3(85f, 0f, 70f)
                }
            ]);

            Assert.Single(sink.Hazards.ToArray());
            var h = sink.Hazards[0];
            Assert.Equal(HazardKind.Rect, h.Kind);
            Assert.Equal(60f, h.Param1);
            Assert.Equal(15f, h.Param2);
            Assert.Equal(36638u, sink.Hazards[0].ActionId);
            Assert.True(h.StartSec >= h.EndSec - 0.5f);
            Assert.True(h.StartSec > nowSec + 5.0f);

            Step(module, tracker, sink, 28_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.CastFinished, BossEntityId, 36638u, 28_000L, 1, 2UL)
            ]);
            // First cleave finishing promotes follow-up 36642 (West) to an active hazard.
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(36642u, sink.Hazards[0].ActionId);

            Step(module, tracker, sink, 31_100L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, 36642u, 31_100L, 1, 3UL)
            ]);
            Assert.Empty(sink.Hazards.ToArray());
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Theory]
    [InlineData(36638u, 36642u, 85f)]
    [InlineData(36639u, 36643u, 115f)]
    [InlineData(36640u, 36643u, 115f)]
    [InlineData(36641u, 36642u, 85f)]
    public void LegitimateForce_FourVariants_ForecastAndPromoteCorrectSecondCleave(uint firstId, uint expectedFollowId, float expectedFollowX)
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            Step(module, tracker, sink, 10_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, firstId, 10_000L, 1, 1UL)
            ]);
            Assert.Single(sink.FutureHazards.ToArray());
            Assert.Equal(expectedFollowX, sink.FutureHazards[0].Origin.X, 1);

            Step(module, tracker, sink, 18_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, firstId, 18_000L, 1, 2UL)
            ]);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(expectedFollowId, sink.Hazards[0].ActionId);
            Assert.Equal(expectedFollowX, sink.Hazards[0].Origin.X, 1);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Aethertithe_MapEffect00_EmitsThreeDirectionalConesAndClears()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            Step(module, tracker, sink, 28_400L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x02000100u, 28_400L, 1, 1UL, AuxiliaryValue: 0u)
            ]);
            Assert.Empty(sink.Hazards.ToArray());

            Step(module, tracker, sink, 33_400L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x04000100u, 33_400L, 1, 2UL, AuxiliaryValue: 0u)
            ]);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(HazardKind.Cone, sink.Hazards[0].Kind);
            Assert.Equal(36657u, sink.Hazards[0].ActionId);

            Step(module, tracker, sink, 40_480L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x08000100u, 40_480L, 1, 3UL, AuxiliaryValue: 0u)
            ]);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(36658u, sink.Hazards[0].ActionId);
            Assert.Equal(0f, sink.Hazards[0].FacingRadians, 2);

            Step(module, tracker, sink, 47_630L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x10000100u, 47_630L, 1, 4UL, AuxiliaryValue: 0u)
            ]);
            Assert.Equal(36659u, sink.Hazards[0].ActionId);

            Step(module, tracker, sink, 54_740L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00080004u, 54_740L, 1, 5UL, AuxiliaryValue: 0u)
            ]);
            Assert.Empty(sink.Hazards.ToArray());
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void EarthPhase_SplitIslandsByGravityBuff_AndCastellationWalls_LeaveValidSafeGaps()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            CombatFrame MakeEarthFrame(long ms, Vector2 pPos, CombatEvent[] evs, StatusSnapshot[] sts) => new()
            {
                Header = new CombatFrameHeader(ms, TerritoryInterphos, frameIdx++),
                Player = new PlayerSnapshot(SelfPlayerId, JobId.Ninja, 100, new Vector3(pPos.X, 0f, pPos.Y), 0f,
                    123_756u, 123_756u, 10_000u, 10_000u, false, false, null, null, false, true, BossEntityId),
                Entities = new EntitySnapshot[] { MakeBoss() },
                Party = new PartyMemberSnapshot[]
                {
                    new(0, SelfPlayerId, JobId.Ninja, 100, 123_756u, 123_756u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(pPos.X, 0f, pPos.Y) }
                },
                Statuses = sts,
                Events = new CombatEventBatch(Math.Max(0L, ms - 16L), ms, new EventLoss(EventLossKind.Complete, null), evs)
            };

            void StepEarth(long ms, Vector2 pPos, CombatEvent[] evs, StatusSnapshot[] sts)
            {
                var f = MakeEarthFrame(ms, pPos, evs, sts);
                var w = tracker.ProcessFrame(in f, module);
                sink.BeginFrame(w.NowSec);
                module.Update(in w);
                module.Emit(in w, sink);
            }

            // 1. 进入土场但无 Status 3814：西侧玩家锁定西岛 [88, 96]，中间深渊 (97.2, 94.5) 与 (100, 94) 必须出界。
            StepEarth(234_800L, new Vector2(92f, 94f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 234_800L, 1, 1UL, AuxiliaryValue: 2u),
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 234_800L, 1, 2UL, AuxiliaryValue: 0u),
            ], []);
            var westBounds = module.CurrentBounds.ToArenaBounds();
            Assert.True(westBounds.ContainsRawPoint(new Vector2(92f, 94f)));
            Assert.False(westBounds.ContainsRawPoint(new Vector2(97.2f, 94.5f)));
            Assert.False(westBounds.ContainsRawPoint(new Vector2(100f, 94f)));
            Assert.False(westBounds.ContainsRawPoint(new Vector2(108f, 94f)));

            // 2. 东侧无 Status 3814 玩家锁定东岛 [104, 112]。
            StepEarth(235_000L, new Vector2(108f, 94f), [], []);
            var eastBounds = module.CurrentBounds.ToArenaBounds();
            Assert.True(eastBounds.ContainsRawPoint(new Vector2(108f, 94f)));
            Assert.False(eastBounds.ContainsRawPoint(new Vector2(100f, 94f)));
            Assert.False(eastBounds.ContainsRawPoint(new Vector2(92f, 94f)));

            // 3. 获得 Status 3814（重力异常）：合并为完整 24x16 矩形，允许跨越中间。
            StepEarth(235_200L, new Vector2(92f, 94f), [], [new StatusSnapshot(SelfPlayerId, 3814u, BossEntityId, 20_000L, 255)]);
            var gravityBounds = module.CurrentBounds.ToArenaBounds();
            Assert.True(gravityBounds.ContainsRawPoint(new Vector2(97.2f, 94.5f)));
            Assert.True(gravityBounds.ContainsRawPoint(new Vector2(100f, 94f)));

            // 4. 失去 Status 3814：立刻恢复当前侧岛。
            StepEarth(255_430L, new Vector2(91.617f, 96.997f),
            [
                new CombatEvent(CombatEventKind.StatusRemoved, BossEntityId, 3814u, 255_430L, 1, 3UL, TargetObjectId: SelfPlayerId)
            ], []);
            Assert.False(module.CurrentBounds.ToArenaBounds().ContainsRawPoint(new Vector2(100f, 94f)));
            Assert.True(module.CurrentBounds.ToArenaBounds().ContainsRawPoint(new Vector2(91.617f, 96.997f)));

            // 5. 验证日志实测 3 波 Castellation：波 1 (0x02000100) -> 波 2 (0x00800040, check=false) -> 波 3 (0x00800040, check=true)。
            StepEarth(242_185L, new Vector2(89.18f, 95.64f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x02000100u, 242_185L, 1, 4UL, AuxiliaryValue: 3u)
            ], []);
            Assert.Equal(3, sink.Hazards.Length);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36618u && MathF.Abs(h.Origin.X - 111f) < 0.1f && MathF.Abs(h.Param2 - 9f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36616u && MathF.Abs(h.Origin.X - 95f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36615u && MathF.Abs(h.Origin.X - 84f) < 0.1f);
            Assert.All(sink.Hazards.ToArray(), h => Assert.True(h.SignedDistance(new Vector2(89.18f, 95.64f)) > 0f));

            // 第 2 波 0x00800040 (waveCount == 1 -> check=false): 36617@114(6), 36616@101(5), 36615@90(4), 36614@82(2)
            StepEarth(259_358L, new Vector2(91.617f, 96.997f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00800040u, 259_358L, 1, 5UL, AuxiliaryValue: 3u)
            ], []);
            Assert.Equal(4, sink.Hazards.Length);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36617u && MathF.Abs(h.Origin.X - 114f) < 0.1f && MathF.Abs(h.Param2 - 6f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36616u && MathF.Abs(h.Origin.X - 101f) < 0.1f && MathF.Abs(h.Param2 - 5f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36615u && MathF.Abs(h.Origin.X - 90f) < 0.1f && MathF.Abs(h.Param2 - 4f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36614u && MathF.Abs(h.Origin.X - 82f) < 0.1f && MathF.Abs(h.Param2 - 2f) < 0.1f);

            // 第 3 波 0x00800040 (waveCount == 2 -> check=true): 36615@116(4), 36616@105(5), 36615@94(4), 36615@84(4)
            StepEarth(267_892L, new Vector2(89.18f, 95.64f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00800040u, 267_892L, 1, 6UL, AuxiliaryValue: 3u)
            ], []);
            Assert.Equal(4, sink.Hazards.Length);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36615u && MathF.Abs(h.Origin.X - 116f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36616u && MathF.Abs(h.Origin.X - 105f) < 0.1f && MathF.Abs(h.Param2 - 5f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36615u && MathF.Abs(h.Origin.X - 94f) < 0.1f);
            Assert.Contains(sink.Hazards.ToArray(), h => h.ActionId == 36615u && MathF.Abs(h.Origin.X - 84f) < 0.1f);

            // 离开土场后重置 waveCount 并恢复默认方形场地；再次进入第 1 波 0x08000400 / 0x00200010 可正确解析。
            StepEarth(298_376L, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00080004u, 298_376L, 1, 7UL, AuxiliaryValue: 2u)
            ], []);
            StepEarth(300_000L, new Vector2(111f, 94f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x08000400u, 300_000L, 1, 8UL, AuxiliaryValue: 3u)
            ], []);
            Assert.Equal(3, sink.Hazards.Length);
            Assert.All(sink.Hazards.ToArray(), h => Assert.True(h.SignedDistance(new Vector2(91f, 94f)) > 0f));
            Assert.All(sink.Hazards.ToArray(), h => Assert.True(h.SignedDistance(new Vector2(111f, 94f)) > 0f));
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void AbsoluteAuthority_FlareStaysOutsideGroup_HeelStacksOnAlly_AndAccel4130DelaysUntilFinal1500ms()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            const ulong ally1 = 0x10000022UL;
            const ulong ally2 = 0x10000023UL;

            CombatFrame MakePartyFrame(long ms, Vector2 pPos, CombatEvent[] evs, StatusSnapshot[] sts) => new()
            {
                Header = new CombatFrameHeader(ms, TerritoryInterphos, frameIdx++),
                Player = new PlayerSnapshot(SelfPlayerId, JobId.RedMage, 100, new Vector3(pPos.X, 0f, pPos.Y), 0f,
                    150_000u, 150_000u, 10_000u, 10_000u, false, false, null, null, false, true, BossEntityId),
                Entities = new EntitySnapshot[]
                {
                    MakeBoss(),
                    new(ally1, 0u, CombatEntityCategory.PartyMember, new Vector3(100f, 0f, 92f), 0.5f, 0f, false, false, null, null, true, false, false, true, 150_000u, 150_000u, 10_000u, 10_000u, null),
                    new(ally2, 0u, CombatEntityCategory.PartyMember, new Vector3(104f, 0f, 94f), 0.5f, 0f, false, false, null, null, true, false, false, true, 150_000u, 150_000u, 10_000u, 10_000u, null),
                },
                Party = new PartyMemberSnapshot[]
                {
                    new(0, SelfPlayerId, JobId.RedMage, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(pPos.X, 0f, pPos.Y) },
                    new(1, ally1, JobId.Paladin, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(100f, 0f, 92f) },
                    new(2, ally2, JobId.WhiteMage, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(104f, 0f, 94f) },
                },
                Statuses = sts,
                Events = new CombatEventBatch(Math.Max(0L, ms - 16L), ms, new EventLoss(EventLossKind.Complete, null), evs)
            };

            // 1. Flare HM 327 + 15s Status 4130 -> must NOT lock stillness early, and must StayOutside non-flare group.
            var f0 = MakePartyFrame(328_550L, new Vector2(98f, 93.5f),
            [
                new(CombatEventKind.Headmarker, BossEntityId, 327u, 328_550L, 1, 1UL, TargetObjectId: SelfPlayerId),
                new(CombatEventKind.Headmarker, BossEntityId, 327u, 328_550L, 1, 2UL, TargetObjectId: ally2),
            ], [new StatusSnapshot(SelfPlayerId, 4130u, BossEntityId, 15_000L, 1)]);
            var w0 = tracker.ProcessFrame(in f0, module);
            sink.BeginFrame(w0.NowSec);
            module.Update(in w0);
            module.Emit(in w0, sink);

            Assert.Equal(WorldSpecialMode.None, sink.ImminentSpecialMode);
            Assert.False(sink.StillnessWindow.IsActive);
            Assert.True(sink.HasGoal && sink.LastGoalHintKind == GoalHintKind.StayOutside);
            Assert.Single(sink.Hazards.ToArray()); // ally2 15y flare circle

            // 2. Self Flare resolves at +6.15s, HM 55 active -> StackOnAlly toward non-flare ally1.
            var f1 = MakePartyFrame(334_700L, new Vector2(86f, 114f),
            [
                new(CombatEventKind.ActionEffect, BossEntityId, 39518u, 334_700L, 1, 3UL, TargetObjectId: SelfPlayerId),
                new(CombatEventKind.ActionEffect, BossEntityId, 39518u, 334_700L, 1, 4UL, TargetObjectId: ally2),
                new(CombatEventKind.Headmarker, BossEntityId, 55u, 334_440L, 1, 5UL, TargetObjectId: SelfPlayerId),
            ], [new StatusSnapshot(SelfPlayerId, 4130u, BossEntityId, 8_850L, 1)]);
            var w1 = tracker.ProcessFrame(in f1, module);
            sink.BeginFrame(w1.NowSec);
            module.Update(in w1);
            module.Emit(in w1, sink);

            Assert.True(sink.HasGoal && sink.LastGoalHintKind == GoalHintKind.StackOnAlly);
            Assert.Equal(ally1, sink.Goal.TargetEntityId);
            Assert.False(sink.StillnessWindow.IsActive);

            // 3. Final 1.0s of Status 4130 -> now enforces NoMovement without suppressing actions.
            var f2 = MakePartyFrame(342_620L, new Vector2(100f, 92f), [],
                [new StatusSnapshot(SelfPlayerId, 4130u, BossEntityId, 1_000L, 1)]);
            var w2 = tracker.ProcessFrame(in f2, module);
            sink.BeginFrame(w2.NowSec);
            module.Update(in w2);
            module.Emit(in w2, sink);

            Assert.Equal(WorldSpecialMode.NoMovement, sink.ImminentSpecialMode);
            Assert.True(sink.StillnessWindow.IsActive);
            Assert.False(sink.SuppressActions);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void WaltzOfTheRegaliaAndDivideAndConquer_EmitImmediateRectAndLineBeam()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            var nowSec = Step(module, tracker, sink, 73_070L, ref frameIdx, new Vector2(108.6f, 100.1f),
            [
                new CombatEvent(CombatEventKind.CastStarted, 0x40000333UL, 36632u, 73_070L, 1, 1UL)
                {
                    EffectPositionYalms = new Vector3(105.3f, 0f, 99.4f)
                }
            ]);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(nowSec, sink.Hazards[0].StartSec, 2);
            Assert.True(sink.Hazards[0].EndSec >= nowSec + 0.99f);

            Step(module, tracker, sink, 74_070L, ref frameIdx, new Vector2(113f, 100f),
            [
                new CombatEvent(CombatEventKind.ActionEffect, 0x40000333UL, 36632u, 74_070L, 1, 2UL)
            ]);
            Assert.Empty(sink.Hazards.ToArray());

            Step(module, tracker, sink, 371_090L, ref frameIdx, new Vector2(98f, 92f),
            [
                new CombatEvent(CombatEventKind.Headmarker, BossEntityId, 521u, 371_090L, 1, 3UL, TargetObjectId: SelfPlayerId)
            ]);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(HazardKind.Rect, sink.Hazards[0].Kind);
            Assert.Equal(100f, sink.Hazards[0].Param1);
            Assert.Equal(2.5f, sink.Hazards[0].Param2);
            Assert.Equal(36637u, sink.Hazards[0].ActionId);

            Step(module, tracker, sink, 374_150L, ref frameIdx, new Vector2(98f, 92f),
            [
                new CombatEvent(CombatEventKind.ActionEffect, BossEntityId, 36637u, 374_150L, 1, 4UL, TargetObjectId: SelfPlayerId)
            ]);
            Assert.Empty(sink.Hazards.ToArray());
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void Status3815_EmitsMitigationHintUntilRemoved()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            Step(module, tracker, sink, 30_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.StatusApplied, BossEntityId, 3815u, 30_000L, 1, 1UL, TargetObjectId: SelfPlayerId, AuxiliaryValue: 1u)
            ]);
            Assert.NotNull(sink.NextMitigationInSec);

            Step(module, tracker, sink, 34_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.StatusRemoved, BossEntityId, 3815u, 34_000L, 1, 2UL, TargetObjectId: SelfPlayerId)
            ]);
            Assert.Null(sink.NextMitigationInSec);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void AbsoluteAuthority_ZeroTargetActionEffect_DoesNotClearAllFlares()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            const ulong ally1 = 0x10000022UL;
            const ulong ally2 = 0x10000023UL;

            CombatFrame MakePartyFrame(long ms, CombatEvent[] evs) => new()
            {
                Header = new CombatFrameHeader(ms, TerritoryInterphos, frameIdx++),
                Player = new PlayerSnapshot(SelfPlayerId, JobId.RedMage, 100, new Vector3(100f, 0f, 100f), 0f,
                    150_000u, 150_000u, 10_000u, 10_000u, false, false, null, null, false, true, BossEntityId),
                Entities = new EntitySnapshot[]
                {
                    MakeBoss(),
                    new(ally1, 0u, CombatEntityCategory.PartyMember, new Vector3(92f, 0f, 92f), 0.5f, 0f, false, false, null, null, true, false, false, true, 150_000u, 150_000u, 10_000u, 10_000u, null),
                    new(ally2, 0u, CombatEntityCategory.PartyMember, new Vector3(108f, 0f, 92f), 0.5f, 0f, false, false, null, null, true, false, false, true, 150_000u, 150_000u, 10_000u, 10_000u, null),
                },
                Party = new PartyMemberSnapshot[]
                {
                    new(0, SelfPlayerId, JobId.RedMage, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(100f, 0f, 100f) },
                    new(1, ally1, JobId.Paladin, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(92f, 0f, 92f) },
                    new(2, ally2, JobId.WhiteMage, 100, 150_000u, 150_000u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(108f, 0f, 92f) },
                },
                Statuses = Array.Empty<StatusSnapshot>(),
                Events = new CombatEventBatch(Math.Max(0L, ms - 16L), ms, new EventLoss(EventLossKind.Complete, null), evs)
            };

            var f0 = MakePartyFrame(10_000L,
            [
                new(CombatEventKind.Headmarker, BossEntityId, 327u, 10_000L, 1, 1UL, TargetObjectId: ally1),
                new(CombatEventKind.Headmarker, BossEntityId, 327u, 10_000L, 1, 2UL, TargetObjectId: ally2),
            ]);
            var w0 = tracker.ProcessFrame(in f0, module);
            sink.BeginFrame(w0.NowSec);
            module.Update(in w0);
            module.Emit(in w0, sink);
            Assert.Equal(2, sink.Hazards.Length);

            var f1 = MakePartyFrame(10_500L,
            [
                new(CombatEventKind.ActionEffect, BossEntityId, 39518u, 10_500L, 1, 3UL, TargetObjectId: 0UL),
            ]);
            var w1 = tracker.ProcessFrame(in f1, module);
            sink.BeginFrame(w1.NowSec);
            module.Update(in w1);
            module.Emit(in w1, sink);
            Assert.Equal(2, sink.Hazards.Length);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void LegitimateForce_OnCastCancelled_ClearsActiveHazards()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            Step(module, tracker, sink, 20_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.CastStarted, BossEntityId, 36638u, 20_000L, 1, 1UL)
                {
                    EffectPositionYalms = new Vector3(85f, 0f, 90f)
                }
            ]);
            Assert.NotEmpty(sink.Hazards.ToArray());

            Step(module, tracker, sink, 21_000L, ref frameIdx, new Vector2(100f, 100f),
            [
                new CombatEvent(CombatEventKind.CastCancelled, BossEntityId, 36638u, 21_000L, 1, 2UL)
            ]);
            Assert.Empty(sink.Hazards.ToArray());
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void WindPhase_XArena_DownburstAndPowerfulGust_EmitStopAfterWallAndRejectHoleCrossing()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            // 进入风场 X 场地。
            var nowSec = Step(module, tracker, sink, 114_158L, ref frameIdx, new Vector2(102.59f, 90.28f),
            [
                new CombatEvent(CombatEventKind.MapEffect, 0UL, 0x00020001u, 114_158L, 1, 1UL, AuxiliaryValue: 0u)
            ]);
            var xArena = module.CurrentBounds.ToArenaBounds();
            Assert.Equal(ArenaBoundsKind.ComplexPolygon, xArena.Kind);
            // X 场地内部对角连接无假墙，但南北三角深渊为空洞。
            Assert.True(xArena.ContainsRawPoint(new Vector2(100f, 92.5f)));
            Assert.True(xArena.ContainsRawPoint(new Vector2(102.59f, 90.28f)));
            Assert.False(xArena.ContainsRawPoint(new Vector2(100f, 87f)));
            Assert.False(xArena.ContainsRawPoint(new Vector2(100f, 98f)));

            // Downburst 36610（日志实测原点 (107.5, 100)，10y 径向击退）：必须启用 StopAfterWall。
            nowSec = Step(module, tracker, sink, 139_031L, ref frameIdx, new Vector2(102.59f, 90.28f),
            [
                new CombatEvent(CombatEventKind.CastStarted, 0x40000400UL, 36610u, 139_031L, 1, 2UL)
                {
                    EffectPositionYalms = new Vector3(107.5f, 0f, 100f)
                }
            ]);
            Assert.Single(sink.Knockbacks.ToArray());
            Assert.True(sink.Knockbacks[0].StopAfterWall);
            Assert.False(sink.Knockbacks[0].StopAtWall);

            var preImage = sink.Knockbacks[0].ToKnockbackPreImage();
            // 日志死位 (102.59, 90.28) 虽落点在北横条内，但中途穿过北三角形空洞 -> OutOfBounds。
            Assert.Equal(KnockbackLandingSafety.OutOfBounds, KnockbackPreImage.EvaluateLandingSafety(
                in preImage, new Vector2(102.59f, 90.28f), in xArena, ReadOnlySpan<HazardPrimitive>.Empty, nowSec, out _, out _));

            // 经求解器求解必须离开穿洞起跳点并落到全程不穿洞的安全起跳位。
            var kbPrim = preImage.ToHazardPrimitive(in xArena, id: 36610u);
            var solver = new HybridAvoidanceSolver();
            var ws = new SolverWorkspace();
            var domain = WalkableDomain.FromArena(xArena);
            var player = SolverPlayerState.Standing(new Vector2(102.59f, 90.28f), 6.0f);
            var cfg = SolverConfig.Default with { SafetyMarginYalms = 0.25f, ArrivalDeadbandYalms = 0.25f };
            var res = solver.Solve(ws, in domain, new[] { kbPrim }, GoalSpec.None(), in player, nowSec, in cfg);
            Assert.True(res.NeedsMove);
            Assert.Equal(KnockbackLandingSafety.Safe, KnockbackPreImage.EvaluateLandingSafety(
                in preImage, res.TargetPoint, in xArena, ReadOnlySpan<HazardPrimitive>.Empty, nowSec, out _, out _));

            // 结束 Downburst，触发 PowerfulGust 36612：同样必须启用 StopAfterWall。
            Step(module, tracker, sink, 145_069L, ref frameIdx, res.TargetPoint,
            [
                new CombatEvent(CombatEventKind.CastFinished, 0x40000400UL, 36610u, 145_069L, 1, 3UL)
            ]);
            Step(module, tracker, sink, 160_211L, ref frameIdx, new Vector2(92.5f, 90f),
            [
                new CombatEvent(CombatEventKind.CastStarted, 0x40000400UL, 36612u, 160_211L, 1, 4UL)
                {
                    EffectPositionYalms = new Vector3(70f, 0f, 96f)
                }
            ]);
            Assert.Single(sink.Knockbacks.ToArray());
            Assert.Equal(36612u, sink.Knockbacks[0].ActionId);
            Assert.True(sink.Knockbacks[0].StopAfterWall);
            Assert.False(sink.Knockbacks[0].StopAtWall);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void RuthlessRegalia_PlayActionTimelineAndTethers_EmitsWideAvoidanceAndLaser()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;
            const ulong cloneId = 0x40000399UL;
            const ulong allyId = 0x10000022UL;

            CombatFrame MakeFrame(long ms, Vector2 selfPos, Vector2 allyPos, CombatEvent[] evs) => new()
            {
                Header = new CombatFrameHeader(ms, TerritoryInterphos, frameIdx++),
                Player = new PlayerSnapshot(SelfPlayerId, JobId.Ninja, 100, new Vector3(selfPos.X, 0f, selfPos.Y), 0f,
                    123_756u, 123_756u, 10_000u, 10_000u, false, false, null, null, false, true, BossEntityId),
                Entities = new EntitySnapshot[]
                {
                    MakeBoss(),
                    new(cloneId, 0x41C2u, CombatEntityCategory.Hostile, new Vector3(87.5f, 0f, 90.8f), 0.5f, MathF.PI * 0.5f,
                        false, false, null, null, false, true, false, true, 1u, 1u, 0u, 0u, null),
                    new(allyId, 0u, CombatEntityCategory.PartyMember, new Vector3(allyPos.X, 0f, allyPos.Y), 0.5f, 0f,
                        false, false, null, null, true, false, false, true, 123_756u, 123_756u, 10_000u, 10_000u, null),
                },
                Party = new PartyMemberSnapshot[]
                {
                    new(0, SelfPlayerId, JobId.Ninja, 100, 123_756u, 123_756u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(selfPos.X, 0f, selfPos.Y) },
                    new(1, allyId, JobId.Paladin, 100, 123_756u, 123_756u, 10_000u, 10_000u, false) { PositionYalms = new Vector3(allyPos.X, 0f, allyPos.Y) },
                },
                Statuses = Array.Empty<StatusSnapshot>(),
                Events = new CombatEventBatch(Math.Max(0L, ms - 16L), ms, new EventLoss(EventLossKind.Complete, null), evs)
            };

            // 1. PlayActionTimeline 0x11D2 on QueenEternal2 (0x41C2) activates Ruthless Regalia laser.
            var f0 = MakeFrame(121_888L, new Vector2(99.8f, 92.5f), new Vector2(100.7f, 93.1f),
            [
                new(CombatEventKind.PlayActionTimeline, cloneId, 0x11D2u, 121_888L, 1, 0UL)
            ]);
            var w0 = tracker.ProcessFrame(in f0, module);
            sink.BeginFrame(w0.NowSec);
            module.Update(in w0);
            module.Emit(in w0, sink);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(36634u, sink.Hazards[0].ActionId);
            Assert.Equal(6f, sink.Hazards[0].Param2, 2);

            // 2. 连线 270/271 绑定本地玩家与搭档后，发射以搭档 Z 为中心、半宽 12y 的互斥避让矩形。
            var f1 = MakeFrame(122_903L, new Vector2(99.8f, 92.5f), new Vector2(100.7f, 93.1f),
            [
                new(CombatEventKind.Tether, SelfPlayerId, 271u, 122_903L, 1, 1UL, TargetObjectId: cloneId),
                new(CombatEventKind.Tether, allyId, 270u, 122_903L, 1, 2UL, TargetObjectId: cloneId),
            ]);
            var w1 = tracker.ProcessFrame(in f1, module);
            sink.BeginFrame(w1.NowSec);
            module.Update(in w1);
            module.Emit(in w1, sink);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(36634u, sink.Hazards[0].ActionId);
            Assert.Equal(12f, sink.Hazards[0].Param2, 2);
            Assert.Equal(93.1f, sink.Hazards[0].Origin.Y, 2);

            // 3. 断线（早于 ActionEffect 80ms）后仍保持 6y 激光矩形不提前消失。
            var f2 = MakeFrame(132_889L, new Vector2(104.5f, 85.8f), new Vector2(96.6f, 95.9f),
            [
                new(CombatEventKind.TetherBroken, SelfPlayerId, 0u, 132_889L, 1, 3UL),
                new(CombatEventKind.TetherBroken, allyId, 0u, 132_889L, 1, 4UL),
            ]);
            var w2 = tracker.ProcessFrame(in f2, module);
            sink.BeginFrame(w2.NowSec);
            module.Update(in w2);
            module.Emit(in w2, sink);
            Assert.Single(sink.Hazards.ToArray());
            Assert.Equal(6f, sink.Hazards[0].Param2, 2);

            // 4. ActionEffect 36634 结算后清除。
            var f3 = MakeFrame(132_971L, new Vector2(104.5f, 85.8f), new Vector2(96.6f, 95.9f),
            [
                new(CombatEventKind.ActionEffect, cloneId, 36634u, 132_971L, 1, 5UL, TargetObjectId: allyId),
            ]);
            var w3 = tracker.ProcessFrame(in f3, module);
            sink.BeginFrame(w3.NowSec);
            module.Update(in w3);
            module.Emit(in w3, sink);
            Assert.Empty(sink.Hazards.ToArray());
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }

    [Fact]
    public void FinalPhase_PlayActionTimeline2BFE_SwitchesToFinalBounds()
    {
        using var loaded = LoadScript(out var tempDir);
        try
        {
            var module = Assert.IsAssignableFrom<EncounterModule>(loaded.Script);
            var tracker = new EncounterWorldTracker();
            var sink = new EncounterMechanicSink();
            var frameIdx = 1UL;

            Step(module, tracker, sink, 534_368L, ref frameIdx, new Vector2(100f, 105f),
            [
                new(CombatEventKind.PlayActionTimeline, 0x40000500UL, 0x2BFEu, 534_368L, 1, 1UL)
            ]);
            var finalBounds = module.CurrentBounds.ToArenaBounds();
            Assert.Equal(ArenaBoundsKind.Rect, finalBounds.Kind);
            Assert.Equal(new Vector2(100f, 105f), finalBounds.Center);
            Assert.Equal(20f, finalBounds.Param1, 2);
            Assert.Equal(15f, finalBounds.Param2, 2);
        }
        finally
        {
            TryDeleteTempDir(tempDir);
        }
    }
}
