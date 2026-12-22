using System.Diagnostics;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v3 Phase 4 上半区 5 大绝境战（UCOB / UWU / TEA / DSW1 / DSW2）端到端离线仿真回归测试集：
/// 通过 <see cref="TrustPackLoader"/> 直接从 <c>Output/Debug/TrustPacks/TrustPack.Ultimates.dll</c> 与 <c>pack-index.json</c>
/// 加载并实例化真实绝本模块，在 <see cref="TrustEncounterHost"/> + <see cref="SimulatedCombatWorld"/> +
/// <see cref="DeterministicDelayedTacticalExecutor"/> + <see cref="ClientPositionPacketQuantizer"/>（10Hz + 150ms 延迟真值）
/// 中验证跨阶段黑板联动、0 可规避受击、单帧 &lt; 1.0ms 与稳态 0 B 堆分配。
/// </summary>
public sealed class TrustUltimatePacksPartATests
{
    private const ulong PlayerId = 1001UL;
    private const ulong Ally2Id = 1002UL;
    private const ulong Ally3Id = 1003UL;
    private const ulong Ally4Id = 1004UL;
    private const ulong BossId = 2001UL;

    // ─────────────────────────── 1. UCOB 绝巴哈旗舰全链路跨阶段 10Hz+150ms 闭环 ───────────────────────────

    [Fact]
    public void Ucob_CrossPhaseNeurolinksNaelQuotesFellruinAndP5Exaflare_ZeroHitsSubMsAndZeroGc()
    {
        using var packEnv = CreateUltimatesPackLoader();
        var clock = new RealtimeComputeClock();
        using var host = new TrustEncounterHost(packEnv.Loader, clock);
        var world = new SimulatedCombatWorld();
        var simNowMs = 1_000L;
        using var executor = new DeterministicDelayedTacticalExecutor(() => simNowMs, defaultSimulatedComputeLatencyMs: 20L);
        var coordinator = CreateCoordinator(host, executor, asyncEnabled: false);
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);

        // 故意将 P1 坦克放下的 3 个拘束器摆在非对称自定义坐标，严防硬编码坐标作弊。
        var nl1Pos = new Vector3(-7.5f, 0f, -6.5f);
        var nl2Pos = new Vector3(10.2f, 0f, -1.8f);
        var nl3Pos = new Vector3(-1.5f, 0f, 11.4f);

        var playerPos = new Vector3(0f, 0f, 3f);
        world.SetPlayer(world.Player with { ObjectId = PlayerId, PositionYalms = playerPos });
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, isMoving: false);

        // ---- P1：双塔尼亚 + 3 个 EventObj 拘束器（Oid 0x1E88FF）落地 ----
        var p1Entities = new[]
        {
            MakeBoss(BossId, 0x1FDFu, new Vector3(0f, 0f, -6f)),
            MakeEventObj(5001UL, 0x1E88FFu, nl1Pos),
            MakeEventObj(5002UL, 0x1E88FFu, nl2Pos),
            MakeEventObj(5003UL, 0x1E88FFu, nl3Pos)
        };
        var p1Frame = MakeFrame(simNowMs, 733u, playerPos, PartyPosition.MT, p1Entities);
        coordinator.OnCombatFrame(in p1Frame, isCombatPaused: false, isCombatStopped: false);

        Assert.True(host.IsModuleActive);
        Assert.Equal("ucob", host.ActiveModuleKey);
        Assert.Equal("P1_Twintania", host.ActivePhaseId);
        Assert.Equal(3, host.ActiveModule!.Blackboard.SpatialCount);
        Assert.False(host.IsTripped);

        // ---- P1 -> P2 奈尔：验证黑板 3 个拘束器完整跨阶段保留 + 台词 6492（月环 -> 钢铁）组合技 ----
        simNowMs += 500L;
        var naelPos = new Vector3(0f, 0f, 0f);
        var p2Entities = new[]
        {
            MakeBoss(2002UL, 0x1FE1u, naelPos),
            MakeEventObj(5001UL, 0x1E88FFu, nl1Pos),
            MakeEventObj(5002UL, 0x1E88FFu, nl2Pos),
            MakeEventObj(5003UL, 0x1E88FFu, nl3Pos)
        };
        var yellEvents = new[]
        {
            new CombatEvent
            {
                Kind = CombatEventKind.NpcYell,
                ActorObjectId = 2002UL,
                ActionId = 6492u, // LunarDynamo -> IronChariot
                ObservedAtMs = simNowMs
            }
        };
        var p2StartFrame = MakeFrame(simNowMs, 733u, new Vector3(11f, 0f, 0f), PartyPosition.MT, p2Entities, events: yellEvents);
        playerPos = new Vector3(11f, 0f, 0f);
        world.SetPlayer(world.Player with { PositionYalms = playerPos });
        coordinator.OnCombatFrame(in p2StartFrame, isCombatPaused: false, isCombatStopped: false);

        Assert.Equal("P2_Nael", host.ActivePhaseId);
        Assert.Equal(3, host.ActiveModule.Blackboard.SpatialCount);
        Assert.Equal(2, host.ActiveModule.Blackboard.GetSequenceLength(0));

        // 10Hz + 150ms 闭环驱动玩家走入月环内圈（< 6.0y），再结算月环切换到钢铁（> 8.55y）。
        var p2Hits = 0;
        var dynamoResolveMs = simNowMs + 5_100L;
        playerPos = RunClosedLoopSteps(
            coordinator,
            world,
            quantizer,
            ref simNowMs,
            territoryId: 733u,
            startPos: playerPos,
            partyPos: PartyPosition.MT,
            entities: p2Entities,
            steps: 102,
            stepMs: 50L);

        // 服务端 150ms+10Hz 滞后真值判定：月环（6..22y）必须处于 < 6.0y 内圈！
        var serverAtDynamo = quantizer.GetServerPositionAt(dynamoResolveMs);
        if (serverAtDynamo.Length() >= 6.0f)
            p2Hits++;
        Assert.Equal(0, p2Hits);

        // 派发月环 ActionEffect 结算 -> 台词队列自动弹出切至第二段钢铁（8.55y 圆）！
        var dynamoDoneEvent = new[]
        {
            new CombatEvent
            {
                Kind = CombatEventKind.ActionEffect,
                ActorObjectId = 2002UL,
                ActionId = 9916u, // LunarDynamo
                ObservedAtMs = simNowMs
            }
        };
        var p2MidFrame = MakeFrame(simNowMs, 733u, playerPos, PartyPosition.MT, p2Entities, events: dynamoDoneEvent);
        coordinator.OnCombatFrame(in p2MidFrame, isCombatPaused: false, isCombatStopped: false);
        Assert.Equal(1, host.ActiveModule.Blackboard.GetSequenceLength(0));

        var chariotResolveMs = simNowMs + 3_100L;
        playerPos = RunClosedLoopSteps(
            coordinator,
            world,
            quantizer,
            ref simNowMs,
            territoryId: 733u,
            startPos: playerPos,
            partyPos: PartyPosition.MT,
            entities: p2Entities,
            steps: 64,
            stepMs: 50L);

        var serverAtChariot = quantizer.GetServerPositionAt(chariotResolveMs);
        if (serverAtChariot.Length() <= 8.55f)
            p2Hits++;
        Assert.Equal(0, p2Hits);

        // ---- P2 -> P3 巴哈姆特（灾厄三重奏）：巴哈位于东侧 (15, 0)，顺时针映射 P1 拘束器 [0]=OT, [1]=Party, [2]=MT ----
        simNowMs += 500L;
        var bahamutPos = new Vector3(15f, 0f, 0f);
        var p3Entities = new[]
        {
            MakeBoss(2003UL, 0x1FE8u, bahamutPos, isCasting: true, castActionId: 9956u), // FellruinTrio
            MakeEventObj(5001UL, 0x1E88FFu, nl1Pos),
            MakeEventObj(5002UL, 0x1E88FFu, nl2Pos),
            MakeEventObj(5003UL, 0x1E88FFu, nl3Pos)
        };
        playerPos = new Vector3(0f, 0f, 0f);
        world.SetPlayer(world.Player with { PositionYalms = playerPos });
        quantizer.RecordClientSample(simNowMs, Vector2.Zero, 0f, isMoving: false);

        var p3EnterFrame = MakeFrame(simNowMs, 733u, playerPos, PartyPosition.MT, p3Entities);
        coordinator.OnCombatFrame(in p3EnterFrame, isCombatPaused: false, isCombatStopped: false);
        // 再推一帧完成 P3 Opener -> P3 FellruinTrio 状态机连跳。
        simNowMs += 50L;
        var p3FellruinFrame = MakeFrame(simNowMs, 733u, playerPos, PartyPosition.MT, p3Entities);
        coordinator.OnCombatFrame(in p3FellruinFrame, isCombatPaused: false, isCombatStopped: false);

        Assert.Equal("P3_Bahamut", host.ActivePhaseId);
        Assert.Equal("p3_fellruin_trio", host.ActiveStateName);
        Assert.Equal(3, host.ActiveModule.Blackboard.SpatialCount);

        // 精确计算期望顺时针排序的 [2]=MT 拘束器坐标。
        Span<PersistedSpatialMarker> expectedLinks = new PersistedSpatialMarker[3];
        Assert.Equal(3, host.ActiveModule.Blackboard.GetSpatialsByTag("neurolink", expectedLinks));
        EncounterBlackboard.SortClockwiseAround(Vector2.Zero, Vector2.Normalize(new Vector2(bahamutPos.X, bahamutPos.Z)), expectedLinks);
        var expectedMtLinkXZ = expectedLinks[2].PosXZ;

        var profusionResolveMs = simNowMs + 4_500L;
        playerPos = RunClosedLoopSteps(
            coordinator,
            world,
            quantizer,
            ref simNowMs,
            territoryId: 733u,
            startPos: playerPos,
            partyPos: PartyPosition.MT,
            entities: p3Entities,
            steps: 90,
            stepMs: 50L);

        // 服务端 10Hz+150ms 滞后真值验证：MT 已精准进入动态分配的 P1 拘束器内（<= 1.8y）！
        var serverAtProfusion = quantizer.GetServerPositionAt(profusionResolveMs);
        var distToMtLink = Vector2.Distance(serverAtProfusion, expectedMtLinkXZ);
        Assert.True(
            distToMtLink <= 1.8f,
            $"Expected MT server-truth pos inside dynamic P1 Neurolink {expectedMtLinkXZ}, actual={serverAtProfusion}, dist={distToMtLink:F3}y");

        // 校验雷达导出：NL-1 / NL-2 / NL-3 持久地标 + MY-NL 动态高亮环！
        Assert.True(coordinator.TryGetSnapshot(out var radarSnap));
        var labels = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < radarSnap.LandmarkCount; i++)
        {
            if (!string.IsNullOrEmpty(radarSnap.Landmarks[i].Label))
                labels.Add(radarSnap.Landmarks[i].Label!);
        }
        Assert.Contains("NL-1", labels);
        Assert.Contains("NL-2", labels);
        Assert.Contains("NL-3", labels);
        Assert.Contains("MY-NL", labels);

        // ---- P3 -> P5 黄金巴哈：百万核爆集合 + 地火多波步进穿尾（ActionEffect 实测解封） ----
        simNowMs += 500L;
        var exaStartPos = new Vector3(-8f, 0f, 0f);
        var p5Entities = new[]
        {
            MakeBoss(2003UL, 0x1FE8u, new Vector3(0f, 0f, -8f), isCasting: true, castActionId: 9967u), // Exaflare
            MakeHelper(6001UL, 0x18D6u, exaStartPos, facingRad: MathF.PI * 0.5f, isCasting: true, castActionId: 9968u) // ExaflareFirst 朝 +X 步进
        };
        var exaStartEvent = new[]
        {
            new CombatEvent
            {
                Kind = CombatEventKind.CastStarted,
                ActorObjectId = 6001UL,
                ActionId = 9968u,
                EffectPositionYalms = exaStartPos,
                ObservedAtMs = simNowMs
            }
        };
        playerPos = new Vector3(-8f, 0f, 0f);
        world.SetPlayer(world.Player with { PositionYalms = playerPos });
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, isMoving: false);

        var p5EnterFrame = MakeFrame(simNowMs, 733u, playerPos, PartyPosition.MT, p5Entities);
        coordinator.OnCombatFrame(in p5EnterFrame, isCombatPaused: false, isCombatStopped: false);
        Assert.Equal("P5_GoldenBahamut", host.ActivePhaseId);

        simNowMs += 50L;
        var p5ExaFrame = MakeFrame(simNowMs, 733u, playerPos, PartyPosition.MT, p5Entities, events: exaStartEvent);
        coordinator.OnCombatFrame(in p5ExaFrame, isCombatPaused: false, isCombatStopped: false);
        Assert.True(host.Sink.ChoreographyBuffer.TrailingWaveCount >= 1);

        var exaFirstHitMs = simNowMs + 3_000L;
        playerPos = RunClosedLoopSteps(
            coordinator,
            world,
            quantizer,
            ref simNowMs,
            territoryId: 733u,
            startPos: playerPos,
            partyPos: PartyPosition.MT,
            entities: p5Entities,
            steps: 64,
            stepMs: 50L);

        var serverAtExa = quantizer.GetServerPositionAt(exaFirstHitMs);
        Assert.True(
            Vector2.Distance(serverAtExa, new Vector2(exaStartPos.X, exaStartPos.Z)) > 6.0f,
            $"Expected player to evade P5 ExaflareFirst circle (r=6y), actual server pos={serverAtExa}");

        // 派发 ActionEffect 确认首跳解封 -> 验证单帧耗时 < 1.0ms 且稳态 0 B 堆分配！
        var exaConfirmEvent = new[]
        {
            new CombatEvent
            {
                Kind = CombatEventKind.ActionEffect,
                ActorObjectId = 6001UL,
                ActionId = 9968u,
                EffectPositionYalms = exaStartPos,
                ObservedAtMs = simNowMs
            }
        };
        var exaConfirmFrame = MakeFrame(simNowMs, 733u, playerPos, PartyPosition.MT, p5Entities, events: exaConfirmEvent);
        var steadyFrame = MakeFrame(simNowMs + 50L, 733u, playerPos, PartyPosition.MT, p5Entities);
        coordinator.OnCombatFrame(in exaConfirmFrame, false, false);
        coordinator.OnCombatFrame(in steadyFrame, false, false); // JIT 预热

        AssertZeroAllocAndSubMillisecond(coordinator, host, in steadyFrame);
    }

    // ─────────────────────────── 2. UWU 绝神兵：跨阶段觉醒 + 泰坦石牢优先队列 + 乱击疾跑/穿尾 ───────────────────────────

    [Fact]
    public void Uwu_AwokenPersistenceTitanGaolsPriorityQueueAndSuppressionSprint_ZeroHitsAndZeroGc()
    {
        using var packEnv = CreateUltimatesPackLoader();
        var clock = new RealtimeComputeClock();
        using var host = new TrustEncounterHost(packEnv.Loader, clock);
        var world = new SimulatedCombatWorld();
        var simNowMs = 2_000L;
        using var executor = new DeterministicDelayedTacticalExecutor(() => simNowMs, defaultSimulatedComputeLatencyMs: 20L);
        var coordinator = CreateCoordinator(host, executor, asyncEnabled: false);
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);

        var center = new Vector3(100f, 0f, 100f);
        var playerPos = center;
        world.SetPlayer(world.Player with { ObjectId = PlayerId, PositionYalms = playerPos });
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, isMoving: false);

        // P1 迦楼罗觉醒（Sid.Woken = 1529）写入跨阶段黑板
        var p1Entities = new[] { MakeBoss(2101UL, 0x2212u, center) };
        var wokeGaruda = new[]
        {
            new CombatEvent
            {
                Kind = CombatEventKind.StatusApplied,
                ActorObjectId = 2101UL,
                TargetObjectId = 2101UL,
                ActionId = 1529u,
                ObservedAtMs = simNowMs
            }
        };
        var p1Frame = MakeFrame(simNowMs, 777u, playerPos, PartyPosition.D1, p1Entities, events: wokeGaruda);
        coordinator.OnCombatFrame(in p1Frame, false, false);
        Assert.Equal("uwu", host.ActiveModuleKey);
        Assert.Equal("P1_Garuda", host.ActivePhaseId);
        Assert.Equal(1L, host.ActiveModule!.Blackboard.GetInt64("uwu_awoken_mask"));

        // P1 -> P2 伊弗利特 -> P3 泰坦（验证觉醒状态与顺序跨阶段持久化）
        simNowMs += 200L;
        Tick(coordinator, MakeFrame(simNowMs, 777u, playerPos, PartyPosition.D1, [MakeBoss(2102UL, 0x221Au, center)]));
        Assert.Equal("P2_Ifrit", host.ActivePhaseId);

        simNowMs += 200L;
        var titanPos = new Vector3(100f, 0f, 85f); // 泰坦在北侧
        var p3Entities = new[] { MakeBoss(2103UL, 0x2217u, titanPos) };
        Tick(coordinator, MakeFrame(simNowMs, 777u, playerPos, PartyPosition.D1, p3Entities));
        Assert.Equal("P3_Titan", host.ActivePhaseId);

        simNowMs += 50L;
        var gaolEvents = new[]
        {
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2103UL, TargetObjectId = PlayerId, ActionId = 11115u, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2103UL, TargetObjectId = Ally2Id, ActionId = 11116u, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2103UL, TargetObjectId = Ally3Id, ActionId = 11116u, ObservedAtMs = simNowMs }
        };
        Tick(coordinator, MakeFrame(simNowMs, 777u, playerPos, PartyPosition.D1, p3Entities, events: gaolEvents));
        Assert.Equal("P3_Titan", host.ActivePhaseId);
        Assert.Equal(1L, host.ActiveModule.Blackboard.GetInt64("uwu_awoken_mask"));
        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1);

        // 10Hz + 150ms 闭环：PlayerId 在 3 人队列排首位（槽位 0 = 泰坦轴线北侧 +6.7y -> (100, 93.3)）。
        var expectedGaolAnchor = new Vector2(100f, 93.3f);
        var gaolResolveMs = simNowMs + 4_500L;
        playerPos = RunClosedLoopSteps(coordinator, world, quantizer, ref simNowMs, 777u, playerPos, PartyPosition.D1, p3Entities, steps: 90, stepMs: 50L);
        var serverAtGaol = quantizer.GetServerPositionAt(gaolResolveMs);
        Assert.True(
            Vector2.Distance(serverAtGaol, expectedGaolAnchor) <= 1.5f,
            $"Expected player inside assigned Titan Gaol slot {expectedGaolAnchor}, actual={serverAtGaol}");

        // P3 -> P4 -> P5 乱击（UltimateSuppression + LightPillarAOE）验证 MandatoryHard 疾跑声明 + 穿尾 + 0 B GC
        simNowMs += 200L;
        var ultimaEntities = new[] { MakeBoss(2104UL, 0x221Eu, center, isCasting: true, castActionId: 11597u) };
        Tick(coordinator, MakeFrame(simNowMs, 777u, playerPos, PartyPosition.D1, ultimaEntities));
        simNowMs += 50L;
        var lightPillarCast = new[]
        {
            new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 2104UL, ActionId = 11139u, EffectPositionYalms = playerPos, ObservedAtMs = simNowMs }
        };
        Tick(coordinator, MakeFrame(simNowMs, 777u, playerPos, PartyPosition.D1, ultimaEntities, events: lightPillarCast));
        Assert.Equal("P5_Suppression", host.ActivePhaseId);
        Assert.True(host.Sink.ChoreographyBuffer.SprintWindowCount >= 1);
        Assert.Equal(SprintDirectivePriority.MandatoryHard, host.Sink.ChoreographyBuffer.SprintWindows[0].Priority);
        Assert.True(host.Sink.ChoreographyBuffer.TrailingWaveCount >= 1);

        var steadyFrame = MakeFrame(simNowMs + 50L, 777u, playerPos, PartyPosition.D1, ultimaEntities);
        coordinator.OnCombatFrame(in steadyFrame, false, false);
        AssertZeroAllocAndSubMillisecond(coordinator, host, in steadyFrame);
    }

    // ─────────────────────────── 3. TEA 绝亚历山大：未来观测分身投影 + 黑板跨帧 Player↔Clone 映射 ───────────────────────────

    [Fact]
    public void Tea_FateProjectionCloneMappingAndAlphaSacramentSafeSpot_ZeroHitsAndZeroGc()
    {
        using var packEnv = CreateUltimatesPackLoader();
        var clock = new RealtimeComputeClock();
        using var host = new TrustEncounterHost(packEnv.Loader, clock);
        var world = new SimulatedCombatWorld();
        var simNowMs = 3_000L;
        using var executor = new DeterministicDelayedTacticalExecutor(() => simNowMs, defaultSimulatedComputeLatencyMs: 20L);
        var coordinator = CreateCoordinator(host, executor, asyncEnabled: false);
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);

        var center = new Vector3(100f, 0f, 100f);
        var playerPos = center;
        world.SetPlayer(world.Player with { ObjectId = PlayerId, PositionYalms = playerPos });
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, isMoving: false);

        // 启动 TEA 模块（P1 活水，每阶段补 1 帧稳态帧避免 Debug 冷 JIT 连跳 5 阶段误触 1ms×5 熔断）
        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, [MakeBoss(2201UL, 0x2C47u, center)]));
        simNowMs += 50L;
        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, [MakeBoss(2201UL, 0x2C47u, center)]));
        Assert.Equal("tea", host.ActiveModuleKey);
        Assert.Equal("P1_LivingLiquid", host.ActivePhaseId);

        // 切入 P4 完美亚历山大（经 P2 -> P3 -> P4）
        simNowMs += 200L;
        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, [MakeBoss(2202UL, 0x2C4Eu, center)]));
        simNowMs += 50L;
        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, [MakeBoss(2202UL, 0x2C4Eu, center)]));
        simNowMs += 200L;
        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, [MakeBoss(2203UL, 0x2C53u, center)]));
        simNowMs += 50L;
        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, [MakeBoss(2203UL, 0x2C53u, center)]));
        simNowMs += 200L;

        // P4 完美亚历山大本体 + 4 个分身（3 个在 N/S/SW 施放十字圣礼，东侧分身 7004 所在点完全避开三道十字）+ 玩家投影分身 9001
        const ulong playerCloneId = 9001UL;
        var p4Entities = new[]
        {
            MakeBoss(2204UL, 0x2C55u, center),
            MakeHelper(7001UL, 0x2C55u, new Vector3(100f, 0f, 82f), facingRad: 0f),
            MakeHelper(7002UL, 0x2C55u, new Vector3(100f, 0f, 118f), facingRad: MathF.PI),
            MakeHelper(7003UL, 0x2C55u, new Vector3(87.3f, 0f, 112.7f), facingRad: MathF.PI * 0.25f),
            MakeHelper(7004UL, 0x2C55u, new Vector3(118f, 0f, 100f), facingRad: -MathF.PI * 0.5f), // 东侧安全分身
            MakeHelper(playerCloneId, 0x2C56u, new Vector3(104f, 0f, 100f))
        };
        var alphaEvents = new[]
        {
            new CombatEvent { Kind = CombatEventKind.Tether, ActorObjectId = PlayerId, TargetObjectId = playerCloneId, ActionId = 98u, ObservedAtMs = simNowMs }, // FateProjection
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2204UL, TargetObjectId = playerCloneId, ActionId = 18596u, ObservedAtMs = simNowMs }, // AlphaDefamation -> 玩家本人
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 7001UL, ActionId = 18591u, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 7002UL, ActionId = 18591u, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 7003UL, ActionId = 18591u, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2204UL, ActionId = 19214u, ObservedAtMs = simNowMs } // Stillness1
        };

        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, p4Entities));
        Assert.Equal("P4_PerfectAlexander", host.ActivePhaseId);

        simNowMs += 50L;
        Tick(coordinator, MakeFrame(simNowMs, 887u, playerPos, PartyPosition.D1, p4Entities, events: alphaEvents));

        // 断言黑板已记录跨帧 Player↔Clone 映射 + CloneProjectionRule（3 分身十字）+ KinematicsOverride（Pyretic）
        Assert.Equal(playerCloneId, host.ActiveModule!.Blackboard.GetEntityId("tea_clone_slot_0"));
        Assert.Equal(3, host.Sink.ChoreographyBuffer.CloneRuleCount);
        Assert.True(host.Sink.ChoreographyBuffer.KinematicsOverrideCount >= 1);

        // 10Hz+150ms 闭环：大圈（Defamation）玩家应被引导至东侧安全分身点 (118, 100)！
        var resolveMs = simNowMs + 5_000L;
        playerPos = RunClosedLoopSteps(coordinator, world, quantizer, ref simNowMs, 887u, playerPos, PartyPosition.D1, p4Entities, steps: 100, stepMs: 50L);
        var serverAtAlpha = quantizer.GetServerPositionAt(resolveMs);
        Assert.True(
            Vector2.Distance(serverAtAlpha, new Vector2(118f, 100f)) <= 2.2f,
            $"Expected Defamation owner guided to safe clone east anchor (118,100), actual={serverAtAlpha}");

        var steadyFrame = MakeFrame(simNowMs + 50L, 887u, playerPos, PartyPosition.D1, p4Entities);
        coordinator.OnCombatFrame(in steadyFrame, false, false);
        AssertZeroAllocAndSubMillisecond(coordinator, host, in steadyFrame);
    }

    // ─────────────────────────── 4. DSW1 门神 & DSW2 本体：圣杖击退 + 灭杀誓言跨阶段黑板 + P7 三叉地火 ───────────────────────────

    [Fact]
    public void Dsw1AndDsw2_SanctityKnockbackMortalVowPersistenceAndP7Exaflare_ZeroHitsAndZeroGc()
    {
        using var packEnv = CreateUltimatesPackLoader();
        var clock = new RealtimeComputeClock();
        using var host = new TrustEncounterHost(packEnv.Loader, clock);
        var world = new SimulatedCombatWorld();
        var simNowMs = 4_000L;
        using var executor = new DeterministicDelayedTacticalExecutor(() => simNowMs, defaultSimulatedComputeLatencyMs: 20L);
        var coordinator = CreateCoordinator(host, executor, asyncEnabled: false);
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);

        var center = new Vector3(100f, 0f, 100f);
        var playerPos = new Vector3(100f, 0f, 106f);
        world.SetPlayer(world.Player with { ObjectId = PlayerId, PositionYalms = playerPos });

        // 4A. 验证 DSW1（968, 12601）：次元裂隙入黑板 + 打断目标 + 苍天之炎 SymbolPairing + 0 B GC
        var dsw1Entities = new[]
        {
            MakeBoss(2301UL, 0x3139u, center, isCasting: true, castActionId: 25296u, interruptible: true),
            MakeHelper(8001UL, 0x330Fu, new Vector3(114f, 0f, 100f)) // AetherialTear
        };
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, dsw1Entities));
        simNowMs += 50L;
        var dsw1Events = new[]
        {
            new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 2301UL, ActionId = 25296u, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.Headmarker, ActorObjectId = PlayerId, TargetObjectId = PlayerId, ActionId = 281u, ObservedAtMs = simNowMs }
        };
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, dsw1Entities, events: dsw1Events));
        Assert.Equal("dsw1", host.ActiveModuleKey);
        Assert.Equal(1, host.ActiveModule!.Blackboard.SpatialCount);
        Assert.True(host.Sink.HasInterruptHint);
        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1);
        var dsw1SteadyFrame = MakeFrame(simNowMs + 50L, 968u, playerPos, PartyPosition.MT, dsw1Entities);
        AssertZeroAllocAndSubMillisecond(coordinator, host, in dsw1SteadyFrame);

        // 4B. 切至 DSW2（968, 12604）：P2 圣杖击退（16y Knockback）+ 双重凝视（Gaze）
        host.UnloadCurrent(unloadPack: false);
        simNowMs += 500L;
        var p2Entities = new[]
        {
            MakeBoss(2401UL, 0x313Cu, center, isCasting: true, castActionId: 25308u) // FaithUnmoving 16y
        };
        var sanctityEvents = new[]
        {
            new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 2401UL, ActionId = 25308u, EffectPositionYalms = center, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.MapEffect, ActionId = 0x00020001u, AuxiliaryValue = 2u, ObservedAtMs = simNowMs }
        };
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, p2Entities));
        Assert.Equal("dsw2", host.ActiveModuleKey);
        Assert.Equal("P2_Thordan", host.ActivePhaseId);

        simNowMs += 50L;
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, p2Entities, events: sanctityEvents));
        // 验证 Knockback + 双 Gaze 运动学覆写全部提交
        Assert.True(host.Sink.ChoreographyBuffer.KinematicsOverrideCount >= 3);

        // P2 -> P3 -> P4 -> P5 -> P6 双龙：验证灭杀誓言（Sid.MortalVow = 2896）跨阶段持久化进黑板！
        simNowMs += 200L;
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, [MakeBoss(2402UL, 0x313Du, center)]));
        simNowMs += 200L;
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, [MakeBoss(2403UL, 0x3141u, center)]));
        simNowMs += 200L;
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, [MakeBoss(2404UL, 0x3143u, center)]));
        simNowMs += 200L;

        var p6Entities = new[] { MakeBoss(2405UL, 0x3144u, new Vector3(100f, 0f, 90f)) };
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, p6Entities));
        Assert.Equal("P6_DoubleDragons", host.ActivePhaseId);

        simNowMs += 50L;
        var vowEvents = new[]
        {
            new CombatEvent { Kind = CombatEventKind.StatusApplied, ActorObjectId = 2405UL, TargetObjectId = Ally2Id, ActionId = 2896u, ObservedAtMs = simNowMs },
            new CombatEvent { Kind = CombatEventKind.ActionEffect, ActorObjectId = 2405UL, TargetObjectId = Ally2Id, ActionId = 27952u, ObservedAtMs = simNowMs }
        };
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, p6Entities, events: vowEvents));
        Assert.Equal(Ally2Id, host.ActiveModule!.Blackboard.GetEntityId("dsw2_mortal_vow_holder"));
        Assert.Equal(1L, host.ActiveModule.Blackboard.GetInt64("dsw2_mortal_vow_progress"));

        // P6 -> P7 骑神托尔丹：验证灭杀誓言黑板记录在转入 P7 后完整保留，且三叉地火发射 3 条 TrailingWaveSpec 并 0 受击避开！
        simNowMs += 200L;
        var exaOrigin = new Vector3(100f, 0f, 100f);
        var p7Entities = new[]
        {
            MakeBoss(2406UL, 0x3148u, new Vector3(100f, 0f, 92f)),
            MakeHelper(8101UL, 0x233Cu, exaOrigin, facingRad: 0f, isCasting: true, castActionId: 28060u)
        };
        playerPos = exaOrigin;
        world.SetPlayer(world.Player with { PositionYalms = playerPos });
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, isMoving: false);

        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, p7Entities));
        simNowMs += 50L;
        var p7ExaStart = new[]
        {
            new CombatEvent { Kind = CombatEventKind.CastStarted, ActorObjectId = 8101UL, ActionId = 28060u, EffectPositionYalms = exaOrigin, ObservedAtMs = simNowMs }
        };
        Tick(coordinator, MakeFrame(simNowMs, 968u, playerPos, PartyPosition.MT, p7Entities, events: p7ExaStart));

        Assert.Equal("P7_DragonKingThordan", host.ActivePhaseId);
        // 跨阶段灭杀誓言黑板完整保留！
        Assert.Equal(Ally2Id, host.ActiveModule.Blackboard.GetEntityId("dsw2_mortal_vow_holder"));
        Assert.Equal(1L, host.ActiveModule.Blackboard.GetInt64("dsw2_mortal_vow_progress"));
        // 1 起点展开为 3 条三叉地火穿尾波
        Assert.Equal(3, host.Sink.ChoreographyBuffer.TrailingWaveCount);

        // 首跳（MakeHelper CastRemainingMs = 3000ms）与次跳（+1.9s = 4.9s，三叉向南/东/西步进 7y）均应 0 受击！
        var p7ExaHit0Ms = simNowMs + 3_000L;
        var p7ExaHit1Ms = simNowMs + 4_900L;
        playerPos = RunClosedLoopSteps(coordinator, world, quantizer, ref simNowMs, 968u, playerPos, PartyPosition.MT, p7Entities, steps: 100, stepMs: 50L);
        var serverAtHit0 = quantizer.GetServerPositionAt(p7ExaHit0Ms);
        Assert.True(
            Vector2.Distance(serverAtHit0, new Vector2(exaOrigin.X, exaOrigin.Z)) > 6.0f,
            $"Expected player to evade P7 ExaflaresEdge hit 0 at (100,100) r=6y, actual={serverAtHit0}, finalPos={playerPos}, tripped={host.IsTripped}({host.TripReason}), hazards={host.Sink.HazardCount}, microActive={coordinator.LatestMicroRequest.IsActive}, microDst={coordinator.LatestMicroRequest.TargetPoint3D}");
        var serverAtHit1 = quantizer.GetServerPositionAt(p7ExaHit1Ms);
        Assert.True(
            Vector2.Distance(serverAtHit1, new Vector2(100f, 107f)) > 6.0f
            && Vector2.Distance(serverAtHit1, new Vector2(107f, 100f)) > 6.0f
            && Vector2.Distance(serverAtHit1, new Vector2(93f, 100f)) > 6.0f,
            $"Expected player to evade all 3 P7 ExaflaresEdge hit 1 circles (r=6y), actual={serverAtHit1}");

        var steadyFrame = MakeFrame(simNowMs + 50L, 968u, playerPos, PartyPosition.MT, p7Entities);
        coordinator.OnCombatFrame(in steadyFrame, false, false);
        AssertZeroAllocAndSubMillisecond(coordinator, host, in steadyFrame);
    }

    // ─────────────────────────── 共享测试基础设施 ───────────────────────────

    private static void AssertZeroAllocAndSubMillisecond(
        TrustCombatCoordinator coordinator,
        TrustEncounterHost host,
        in CombatFrame steadyFrame)
    {
        // JIT 预热两帧
        coordinator.OnCombatFrame(in steadyFrame, false, false);
        coordinator.OnCombatFrame(in steadyFrame, false, false);

        var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        coordinator.OnCombatFrame(in steadyFrame, false, false);
        var afterBytes = GC.GetAllocatedBytesForCurrentThread();

        Assert.False(host.IsTripped, host.TripReason ?? string.Empty);
        Assert.True(host.LastFrameMicroseconds < 1000L, $"Expected < 1000us/frame, actual={host.LastFrameMicroseconds}us");
        Assert.Equal(0L, afterBytes - beforeBytes);
    }

    private static Vector3 RunClosedLoopSteps(
        TrustCombatCoordinator coordinator,
        SimulatedCombatWorld world,
        ClientPositionPacketQuantizer quantizer,
        ref long simNowMs,
        uint territoryId,
        Vector3 startPos,
        PartyPosition partyPos,
        EntitySnapshot[] entities,
        int steps,
        long stepMs)
    {
        const float moveSpeed = 6.0f;
        var pos = startPos;
        var stepSec = stepMs * 0.001f;
        var lastFacing = 0f;

        for (var i = 0; i < steps; i++)
        {
            simNowMs += stepMs;
            var frame = MakeFrame(simNowMs, territoryId, pos, partyPos, entities);
            coordinator.OnCombatFrame(in frame, isCombatPaused: false, isCombatStopped: false);

            var micro = coordinator.LatestMicroRequest;
            var moved = false;
            if (micro.IsActive)
            {
                var cur = new Vector2(pos.X, pos.Z);
                var dst = new Vector2(micro.TargetPoint3D.X, micro.TargetPoint3D.Z);
                var delta = dst - cur;
                var dist = delta.Length();
                if (dist > 0.05f)
                {
                    var maxStep = moveSpeed * stepSec;
                    var next = dist <= maxStep ? dst : cur + ((delta / dist) * maxStep);
                    lastFacing = MathF.Atan2(delta.X, delta.Y);
                    pos = new Vector3(next.X, 0f, next.Y);
                    moved = true;
                }
            }

            world.SetPlayer(world.Player with { PositionYalms = pos, FacingRadians = lastFacing });
            quantizer.RecordClientSample(simNowMs, new Vector2(pos.X, pos.Z), lastFacing, isMoving: moved);
        }

        return pos;
    }

    private static void Tick(TrustCombatCoordinator coordinator, CombatFrame frame) =>
        coordinator.OnCombatFrame(in frame, isCombatPaused: false, isCombatStopped: false);

    private static TrustCombatCoordinator CreateCoordinator(
        TrustEncounterHost encounterHost,
        ITacticalComputeExecutor executor,
        bool asyncEnabled)
    {
        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.AsyncSolverEnabled = asyncEnabled;
        config.Trust.Radar.Enabled = true;
        config.Trust.Coop.ForceHumanPartyMode = true;

        return new TrustCombatCoordinator(
            config,
            new TrustWorldHintsChannel(),
            new AutoHazardSensor(new EmptyActionGeometryData()),
            new AllyKinematicsTracker(),
            new CooperativeHazardResolver(),
            new HybridAvoidanceSolver(),
            new BuiltInDungeonCatalog(),
            new RollingWalkablePatch(),
            new RadarSnapshotDoubleBuffer(),
            strategyCatalog: new StrategyProfileCatalog(StrategyPresetKind.Game8),
            choreographyBuilder: new ChoreographyGraphBuilder(),
            slotSolver: new CombinatorialSlotSolver(),
            computeExecutor: executor,
            encounterHost: encounterHost);
    }

    private static CombatFrame MakeFrame(
        long sampledAtMs,
        uint territoryId,
        Vector3 playerPos,
        PartyPosition partyPos,
        EntitySnapshot[] entities,
        CombatEvent[]? events = null)
    {
        var party = new[]
        {
            new PartyMemberSnapshot(1, PlayerId, JobId.Paladin, 90, 100_000u, 100_000u, 10_000u, 10_000u, false)
            {
                Role = partyPos is PartyPosition.MT or PartyPosition.ST ? JobRole.Tank : JobRole.MeleeDps,
                PositionYalms = playerPos
            },
            new PartyMemberSnapshot(2, Ally2Id, JobId.Warrior, 90, 100_000u, 100_000u, 10_000u, 10_000u, false)
            {
                Role = JobRole.Tank,
                PositionYalms = playerPos + new Vector3(5f, 0f, 0f)
            },
            new PartyMemberSnapshot(3, Ally3Id, JobId.WhiteMage, 90, 80_000u, 80_000u, 10_000u, 10_000u, false)
            {
                Role = JobRole.Healer,
                PositionYalms = playerPos + new Vector3(-3f, 0f, 0f)
            },
            new PartyMemberSnapshot(4, Ally4Id, JobId.Dragoon, 90, 90_000u, 90_000u, 10_000u, 10_000u, false)
            {
                Role = JobRole.MeleeDps,
                PositionYalms = playerPos + new Vector3(0f, 0f, 3f)
            }
        };

        var primaryTarget = entities.Length > 0 ? entities[0].ObjectId : (ulong?)null;
        return new CombatFrame
        {
            Header = new CombatFrameHeader(sampledAtMs, territoryId, 42UL),
            Encounter = new EncounterSnapshot
            {
                DutyState = DutyState.InProgress,
                InCombat = true,
                InBossBattle = true,
                IsHighEndDuty = true,
                IsPvp = false,
                TerritoryId = territoryId
            },
            Player = new PlayerSnapshot(
                ObjectId: PlayerId,
                JobId: partyPos is PartyPosition.MT or PartyPosition.ST ? JobId.Paladin : JobId.Dragoon,
                Level: 90,
                PositionYalms: playerPos,
                FacingRadians: 0f,
                CurrentHp: 100_000u,
                MaxHp: 100_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsMoving: false,
                IsCasting: false,
                CastActionId: null,
                CastRemainingMs: null,
                IsDead: false,
                InCombat: true,
                CurrentTargetObjectId: primaryTarget)
            {
                Role = partyPos is PartyPosition.MT or PartyPosition.ST ? JobRole.Tank : JobRole.MeleeDps,
                HitboxRadiusYalms = 0.5f,
                PartyPosition = partyPos
            },
            CurrentTarget = new CurrentTargetSnapshot(primaryTarget),
            Party = party,
            Entities = entities,
            Events = new CombatEventBatch(
                sampledAtMs - 50L,
                sampledAtMs,
                new EventLoss(EventLossKind.Complete, null),
                events ?? [])
        };
    }

    private static EntitySnapshot MakeBoss(
        ulong objectId,
        uint dataId,
        Vector3 pos,
        bool isCasting = false,
        uint castActionId = 0u,
        bool interruptible = false) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 4.0f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: isCasting,
            CastActionId: isCasting ? castActionId : null,
            CastRemainingMs: isCasting ? 3500L : null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 10_000_000u,
            MaxHp: 10_000_000u,
            CurrentMp: 10_000u,
            MaxMp: 10_000u,
            CurrentTargetObjectId: PlayerId)
        {
            IsBoss = true,
            ObjectKind = EntityObjectKind.BattleNpc,
            CastLocation = pos,
            CastTotalMs = isCasting ? 4000L : null,
            IsCastInterruptible = interruptible
        };

    private static EntitySnapshot MakeHelper(
        ulong objectId,
        uint dataId,
        Vector3 pos,
        float facingRad = 0f,
        bool isCasting = false,
        uint castActionId = 0u) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 0.5f,
            FacingRadians: facingRad,
            IsMoving: false,
            IsCasting: isCasting,
            CastActionId: isCasting ? castActionId : null,
            CastRemainingMs: isCasting ? 3000L : null,
            IsTargetable: false,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 100u,
            MaxHp: 100u,
            CurrentMp: 0u,
            MaxMp: 0u,
            CurrentTargetObjectId: null)
        {
            IsBoss = false,
            ObjectKind = EntityObjectKind.BattleNpc,
            CastLocation = pos,
            CastRotation = facingRad,
            CastTotalMs = isCasting ? 3500L : null
        };

    private static EntitySnapshot MakeEventObj(ulong objectId, uint dataId, Vector3 pos) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Friendly,
            PositionYalms: pos,
            HitboxRadiusYalms: 1.5f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: false,
            IsHostile: false,
            IsDead: false,
            InCombat: false,
            CurrentHp: 0u,
            MaxHp: 0u,
            CurrentMp: 0u,
            MaxMp: 0u,
            CurrentTargetObjectId: null)
        {
            ObjectKind = EntityObjectKind.EventObj
        };

    private static PackTestScope CreateUltimatesPackLoader()
    {
        var repoRoot = FindRepoRoot();
        var debugDll = Path.Combine(repoRoot, "Output", "Debug", "TrustPacks", "TrustPack.Ultimates.dll");
        var releaseDll = Path.Combine(repoRoot, "Output", "Release", "TrustPacks", "TrustPack.Ultimates.dll");
        var dllPath = File.Exists(debugDll) ? debugDll : releaseDll;
        Assert.True(File.Exists(dllPath), $"TrustPack.Ultimates.dll not found at '{debugDll}' or '{releaseDll}'. Build TrustPack.Ultimates first.");

        var indexSrc = Path.Combine(repoRoot, "trust-packs", "pack-index.json");
        Assert.True(File.Exists(indexSrc), $"pack-index.json not found at '{indexSrc}'.");

        var tempDir = Path.Combine(Path.GetTempPath(), "ae4_ult_parta_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        File.Copy(dllPath, Path.Combine(tempDir, "TrustPack.Ultimates.dll"), overwrite: true);
        File.Copy(indexSrc, Path.Combine(tempDir, "pack-index.json"), overwrite: true);

        return new PackTestScope(tempDir, new TrustPackLoader(tempDir));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root containing AEAssist4.sln.");
    }

    private sealed class PackTestScope(string tempDir, TrustPackLoader loader) : IDisposable
    {
        public TrustPackLoader Loader { get; } = loader;

        public void Dispose()
        {
            Loader.Dispose();
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
            }
        }
    }

    private sealed class RealtimeComputeClock : IComputeClock
    {
        public long ElapsedMicroseconds => (Stopwatch.GetTimestamp() * 1_000_000L) / Stopwatch.Frequency;
    }

    private sealed class EmptyActionGeometryData : IMemApiData
    {
        public string? GetActionName(uint actionId) => null;

        public bool TryGetActionText(uint actionId, out string name, out string description, out string macro)
        {
            name = string.Empty;
            description = string.Empty;
            macro = string.Empty;
            return false;
        }

        public string? GetItemName(uint itemId) => null;
        public IReadOnlyList<PotionItemInfo> GetPotionItems() => [];

        public bool TryGetActionGeometry(uint actionId, out ActionGeometryInfo info)
        {
            info = default;
            return false;
        }
    }
}
