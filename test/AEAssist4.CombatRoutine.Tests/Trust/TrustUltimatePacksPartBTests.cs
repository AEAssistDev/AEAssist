using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v3 Phase 4 下半区（TOP / FRU / DMU）端到端离线仿真回归测试集：
/// 直接经由 <see cref="TrustPackLoader"/> 从 <c>Output/Debug/TrustPacks/TrustPack.Ultimates.dll</c> 按需装入可回收 ALC 并实例化
/// <c>TOPModule</c> / <c>FRUModule</c> / <c>DMUModule</c>，串联真实 <see cref="TrustEncounterHost"/>、<see cref="SimulatedCombatWorld"/>、
/// <see cref="TrustCombatCoordinator"/>、<see cref="DeterministicDelayedTacticalExecutor"/>（20ms 虚拟求解延迟）与
/// <see cref="ClientPositionPacketQuantizer"/>（10Hz + 150ms 双向网络延迟真值）进行全链路闭环仿真与 0 B 稳态堆分配验收。
/// </summary>
public sealed class TrustUltimatePacksPartBTests
{
    private const ulong PlayerId = 1001UL;
    private const ulong PartnerId = 1002UL;
    private const ulong BossId = 2001UL;
    private const ulong HelperId = 3001UL;

    // ─────────────────────────── 测试 1：TOP 全链路（10Hz + 150ms） ───────────────────────────

    [Fact]
    public void TopFullChain_P1SprintReserveAndTrailing_P2SymbolGlitch_P5DynamisBlackboard_Passes10Hz150MsAndZeroGc()
    {
        using var packStage = StagedUltimatesPack.Create();
        using var loader = new TrustPackLoader(packStage.PacksDirectory);
        using var host = new TrustEncounterHost(loader);

        var simNowMs = 1_000L;
        using var executor = new DeterministicDelayedTacticalExecutor(() => simNowMs, defaultSimulatedComputeLatencyMs: 20L);
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);
        var sprintAdvisor = new TimelineSprintReservationAdvisor();
        var world = new SimulatedCombatWorld();
        var coordinator = CreateCoordinator(host, executor, sprintAdvisor);

        var playerPos = new Vector3(100f, 0f, 108f);
        var partnerPos = new Vector3(88f, 0f, 100f);
        world.SetPlayer(world.Player with { ObjectId = PlayerId, PositionYalms = playerPos });

        // 1) P1 Looper：触发 ProgramLoop + InLine1 + Tower2 + Blaster，验证 63s 疾跑预留阻止 Looper 提前交疾跑！
        var p1Boss = CreateBossEntity(BossId, 0x3D5Cu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x7B03u);
        var tower1 = CreateEventObj(4001UL, 0x1EB83Du, new Vector3(100f, 0f, 88f));
        var tower2 = CreateEventObj(4002UL, 0x1EB83Du, new Vector3(100f, 0f, 112f));
        var p1Events = new[]
        {
            new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = BossId, ActionId = 0x7B03u, EffectPositionYalms = new Vector3(100f, 0f, 100f) },
            new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = BossId, TargetObjectId = PlayerId, ActionId = 0xBBCu, AuxiliaryValue = 1u },
            new CombatEvent { Kind = CombatEventKind.Tether, ObservedAtMs = simNowMs, ActorObjectId = PartnerId, TargetObjectId = BossId, ActionId = 0x59u }
        };
        var p1Statuses = new[]
        {
            new StatusSnapshot(PlayerId, 0xBBCu, BossId, 20_000L, 1)
        };

        var fLooper = CreateCombatFrame(simNowMs, 1122u, playerPos, partnerPos, [p1Boss, tower1, tower2], p1Statuses, p1Events);
        coordinator.OnCombatFrame(in fLooper, false, false);

        Assert.True(host.IsModuleActive);
        Assert.Equal("top", host.ActiveModuleKey);
        Assert.Equal("P1", host.ActivePhaseId);
        Assert.Equal("p1_looper", host.ActiveStateName);
        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1, "P1 Looper must emit SlotAssignmentRule.");
        Assert.True(host.Sink.ChoreographyBuffer.SprintWindowCount >= 1, "P1 Looper must declare 63s Pantokrator sprint reservation.");

        var reserveDecl = host.Sink.ChoreographyBuffer.SprintWindows[0];
        Assert.Equal(SprintDirectivePriority.MandatoryHard, reserveDecl.Priority);
        Assert.Equal("top_p1_pantokrator_reserve_63s", reserveDecl.Tag);
        Assert.True(reserveDecl.WindowStartSec >= 60f, $"Expected >=60s future sprint reservation, got {reserveDecl.WindowStartSec:F1}s");

        // 用 TimelineSprintReservationAdvisor 验证：Looper 期间距 Pantokrator 还有 63s，60s CD 疾跑禁止提前交出（保留给硬窗口）。
        var reserveState = sprintAdvisor.Evaluate(
            schedule: null,
            phaseState: new TimelinePhaseState(PhaseId: "P1", PhaseElapsedMs: simNowMs, TransitionCount: 0),
            nowMs: simNowMs,
            sprintCooldownRemainingMs: 0f,
            declaredHints: [reserveDecl.ToSprintWindowHint()]);
        Assert.True(reserveState.IsReservedForUpcomingMechanic);
        Assert.False(TimelineSprintReservationAdvisor.AllowsSprintRequest(SprintSchedulePriority.UptimeOptimization, in reserveState));
        Assert.True(reserveState.NextMandatoryWindowInMs is >= 55_000L and <= 63_000L);

        // 2) P1 Pantokrator：切入龙神 + 喷火 + 弹道黄圈穿尾 + ActionEffect 实测解封！
        simNowMs += 200L;
        var pantoBoss = CreateBossEntity(BossId, 0x3D5Cu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x7B0Bu);
        var puddleHelper = CreateHelperEntity(HelperId, 0x233Cu, new Vector3(104f, 0f, 108f), isCasting: true, castActionId: 0x7B0Cu);
        var fPantoEnter = CreateCombatFrame(
            simNowMs,
            1122u,
            playerPos,
            partnerPos,
            [pantoBoss, puddleHelper],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = BossId, ActionId = 0x7B0Bu },
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = HelperId, ActionId = 0x7B0Cu, EffectPositionYalms = new Vector3(104f, 0f, 108f) }
            ]);
        coordinator.OnCombatFrame(in fPantoEnter, false, false);
        Assert.Equal("p1_pantokrator", host.ActiveStateName);

        // 下一帧收到 BallisticImpact CastStarted + ActionEffect 确认：验证 TrailingWaveSpec 实测解封时间戳被写入！
        simNowMs += 100L;
        var fPantoCast = CreateCombatFrame(
            simNowMs,
            1122u,
            playerPos,
            partnerPos,
            [pantoBoss, puddleHelper],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = HelperId, ActionId = 0x7B0Cu, EffectPositionYalms = new Vector3(104f, 0f, 108f) },
                new CombatEvent { Kind = CombatEventKind.ActionEffect, ObservedAtMs = simNowMs, ActorObjectId = HelperId, ActionId = 0x7B0Cu, EffectPositionYalms = new Vector3(104f, 0f, 108f) }
            ]);
        coordinator.OnCombatFrame(in fPantoCast, false, false);

        Assert.True(host.Sink.ChoreographyBuffer.TrailingWaveCount >= 1, "Pantokrator must submit TrailingWaveSpec.");
        var trailingWave = host.Sink.ChoreographyBuffer.TrailingWaves[0];
        Assert.True(trailingWave.ConfirmedResolvedAtSec > 0f, "ActionEffect must unlock ConfirmedResolvedAtSec on TrailingWaveSpec.");
        Assert.True(host.Sink.ChoreographyBuffer.SprintWindowCount >= 1, "Pantokrator must activate MandatoryHard sprint window.");
        Assert.Equal("top_p1_pantokrator_active", host.Sink.ChoreographyBuffer.SprintWindows[0].Tag);

        // 3) P2 Party Synergy（○×△□ + Mid Glitch [20, 26]y + Remote Glitch >= 35y + 10Hz/150ms 闭环拉距）
        simNowMs += 500L;
        var omegaM = CreateBossEntity(2010UL, 0x3D60u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x7B3Eu);
        var opticalUnit = CreateHelperEntity(2011UL, 0x3D64u, new Vector3(100f, 0f, 80f));
        var fP2Enter = CreateCombatFrame(simNowMs, 1122u, playerPos, partnerPos, [omegaM, opticalUnit], [], []);
        coordinator.OnCombatFrame(in fP2Enter, false, false);
        Assert.Equal("P2", host.ActivePhaseId);

        // 施加 MidGlitch (0xD63) + ○ 符号配对 (0x1A0) 给 Player 与 Partner，驱动 10Hz + 150ms 闭环移动。
        simNowMs += 100L;
        playerPos = new Vector3(106f, 0f, 100f); // 初始距搭档 (88, 100) 仅 18y（低于 MidGlitch 下限 20y！）
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, isMoving: false);

        var p2MidStatuses = new[]
        {
            new StatusSnapshot(PlayerId, 0xD63u, 2010UL, 10_000L, 1),
            new StatusSnapshot(PartnerId, 0xD63u, 2010UL, 10_000L, 1)
        };
        var p2MidEvents = new[]
        {
            new CombatEvent { Kind = CombatEventKind.Headmarker, ObservedAtMs = simNowMs, ActorObjectId = PlayerId, TargetObjectId = PlayerId, ActionId = 0x1A0u },
            new CombatEvent { Kind = CombatEventKind.Headmarker, ObservedAtMs = simNowMs, ActorObjectId = PartnerId, TargetObjectId = PartnerId, ActionId = 0x1A0u },
            new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2010UL, TargetObjectId = PlayerId, ActionId = 0xD63u },
            new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 2011UL, ActionId = 0x7B21u, EffectPositionYalms = new Vector3(100f, 0f, 80f) }
        };

        var fP2Mid = CreateCombatFrame(simNowMs, 1122u, playerPos, partnerPos, [omegaM, opticalUnit], p2MidStatuses, p2MidEvents);
        coordinator.OnCombatFrame(in fP2Mid, false, false);

        var p2Buf = host.Sink.ChoreographyBuffer;
        Assert.True(p2Buf.SlotRuleCount >= 1);
        Assert.Equal(SlotAssignmentMode.SymbolPairing, p2Buf.SlotRules[0].Mode);
        Assert.Equal(8, p2Buf.SlotRules[0].SlotCount);
        Assert.True(p2Buf.CoupledConstraintCount >= 1);
        Assert.Equal(20f, p2Buf.CoupledConstraints[0].MinDistanceYalms);
        Assert.Equal(26f, p2Buf.CoupledConstraints[0].MaxDistanceYalms);
        Assert.True(p2Buf.KinematicsOverrideCount >= 1);
        Assert.Equal(KinematicsOverrideKind.GazeAway, p2Buf.KinematicsOverrides[0].Kind);

        // 10Hz + 150ms 闭环运动学积分 3.0s（每步 50ms），按协调器输出向东拉距并校验服务端滞后坐标进入 [20, 26]y。
        for (var step = 0; step < 60; step++)
        {
            simNowMs += 50L;
            executor.FlushDueDeliveries(simNowMs);
            var frame = CreateCombatFrame(simNowMs, 1122u, playerPos, partnerPos, [omegaM, opticalUnit], p2MidStatuses, []);
            coordinator.OnCombatFrame(in frame, false, false);
            playerPos = StepPlayerKinematics(playerPos, coordinator.LatestMicroRequest, stepSec: 0.05f, speedYalmsPerSec: 6f, out var moved);
            quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, moved);
        }

        // 结算时刻加上 150ms 双向延迟观测服务端真值位置：确认连线距离严格落于 [20, 26]y，且异步延迟求解器已交付方案！
        Assert.True(coordinator.IsAsyncEngineActive, "Async dual-track tactical engine must be active.");
        Assert.True(executor.CompletedSolveCount > 0, "DeterministicDelayedTacticalExecutor must deliver delayed plans.");
        var serverObsP2 = quantizer.GetServerPositionAt(simNowMs + 75L);
        var serverDistP2 = Vector2.Distance(serverObsP2, new Vector2(partnerPos.X, partnerPos.Z));
        Assert.InRange(serverDistP2, 20f, 26f);

        // 切换 Remote Glitch (0xD64)：验证双边距离带 Min >= 35y 且触发必交疾跑窗口。
        simNowMs += 100L;
        var fP2Remote = CreateCombatFrame(
            simNowMs,
            1122u,
            playerPos,
            partnerPos,
            [omegaM, opticalUnit],
            [new StatusSnapshot(PlayerId, 0xD64u, 2010UL, 8_000L, 1)],
            [new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2010UL, TargetObjectId = PlayerId, ActionId = 0xD64u }]);
        coordinator.OnCombatFrame(in fP2Remote, false, false);
        Assert.True(host.Sink.ChoreographyBuffer.CoupledConstraintCount >= 1);
        Assert.Equal(35f, host.Sink.ChoreographyBuffer.CoupledConstraints[0].MinDistanceYalms);
        Assert.True(host.Sink.ChoreographyBuffer.SprintWindowCount >= 1);

        // 4) P5 跨阶段 Dynamis 黑板持久追踪（P2 -> P3 -> P4 -> P5）：验证 KeepOnPhaseChange=true 跨阶段保留层数与 Near/Distant 状态！
        simNowMs += 200L;
        var bossP3 = CreateBossEntity(2020UL, 0x3D65u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x7B55u);
        var fP3 = CreateCombatFrame(
            simNowMs,
            1122u,
            playerPos,
            partnerPos,
            [bossP3],
            [
                new StatusSnapshot(PlayerId, 0xD74u, 2020UL, 60_000L, 2),
                new StatusSnapshot(PlayerId, 0xD72u, 2020UL, 25_000L, 1),
                new StatusSnapshot(PartnerId, 0xD73u, 2020UL, 25_000L, 1)
            ],
            [
                new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2020UL, TargetObjectId = PlayerId, ActionId = 0xD74u, AuxiliaryValue = 2u },
                new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2020UL, TargetObjectId = PlayerId, ActionId = 0xD72u },
                new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2020UL, TargetObjectId = PartnerId, ActionId = 0xD73u }
            ]);
        coordinator.OnCombatFrame(in fP3, false, false);
        Assert.Equal("P3", host.ActivePhaseId);

        // 跨阶段切入 P5（Delta），验证 Dynamis 层数与 Near/Distant 在黑板完整留存并驱动 DynamicStackRank 排位！
        simNowMs += 200L;
        host.ActiveModule!.StateMachine.ForcePhase("P5", host.ActiveModule, simNowMs * 0.001f);
        var bossP5 = CreateBossEntity(2030UL, 0x3D68u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x7B88u);
        var fP5 = CreateCombatFrame(
            simNowMs,
            1122u,
            playerPos,
            partnerPos,
            [bossP5],
            [],
            [new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 2030UL, ActionId = 0x7B88u }]);
        coordinator.OnCombatFrame(in fP5, false, false);

        Assert.Equal("P5", host.ActivePhaseId);
        var bb = host.ActiveModule.Blackboard;
        Assert.True(bb.GetInt64("top_dynamis_phase_changes") >= 2L, "DynamisTracker must survive multiple phase transitions.");
        Assert.True(bb.GetInt64("top_dynamis_stacks_packed") != 0L, "Dynamis stacks must persist across phases in EncounterBlackboard.");
        Assert.Equal(PlayerId, bb.GetEntityId("top_dynamis_near_entity"));
        Assert.Equal(PartnerId, bb.GetEntityId("top_dynamis_distant_entity"));
        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1);
        Assert.Equal(SlotAssignmentMode.DynamicStackRank, host.Sink.ChoreographyBuffer.SlotRules[0].Mode);

        // 5) 稳态热路径 0 B 堆分配门禁（JIT 预热后测量单帧 TrustEncounterHost.UpdateFrame）。
        var steadyFrame = CreateCombatFrame(simNowMs + 50L, 1122u, playerPos, partnerPos, [bossP5], [], []);
        host.UpdateFrame(in steadyFrame);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        host.UpdateFrame(in steadyFrame);
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
    }

    // ─────────────────────────── 测试 2：FRU 全链路（10Hz + 150ms） ───────────────────────────

    [Fact]
    public void FruFullChain_P2LightRampant_P3ReturnShadoweye_P4CrossPhaseNorthCrystalAndSprint_Passes10Hz150MsAndZeroGc()
    {
        using var packStage = StagedUltimatesPack.Create();
        using var loader = new TrustPackLoader(packStage.PacksDirectory);
        using var host = new TrustEncounterHost(loader);

        var simNowMs = 1_000L;
        using var executor = new DeterministicDelayedTacticalExecutor(() => simNowMs, defaultSimulatedComputeLatencyMs: 20L);
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);
        var sprintAdvisor = new TimelineSprintReservationAdvisor();
        var coordinator = CreateCoordinator(host, executor, sprintAdvisor);

        var playerPos = new Vector3(100f, 0f, 105f);
        var partnerPos = new Vector3(100f, 0f, 102f);

        // 1) P1 开怪激活并记录 Fall of Faith 火雷连线序列入黑板。
        var p1Boss = CreateBossEntity(BossId, 0x459Bu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x9CC9u);
        var fP1Pull = CreateCombatFrame(simNowMs, 1238u, playerPos, partnerPos, [p1Boss], [], []);
        coordinator.OnCombatFrame(in fP1Pull, false, false);
        Assert.True(host.IsModuleActive);
        Assert.Equal("fru", host.ActiveModuleKey);
        Assert.Equal("P1", host.ActivePhaseId);

        simNowMs += 50L;
        var fP1 = CreateCombatFrame(
            simNowMs,
            1238u,
            playerPos,
            partnerPos,
            [p1Boss],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.Tether, ObservedAtMs = simNowMs, ActorObjectId = BossId, TargetObjectId = PlayerId, ActionId = 0xF9u },
                new CombatEvent { Kind = CombatEventKind.Tether, ObservedAtMs = simNowMs, ActorObjectId = BossId, TargetObjectId = PartnerId, ActionId = 0x11Fu }
            ]);
        coordinator.OnCombatFrame(in fP1, false, false);
        Assert.Equal(2, host.ActiveModule!.Blackboard.GetSequenceLength(0));

        // 2) P2 光之暴走（Light Rampant 防交叉 + 最小链长 >= 8y）+ 提前于 P2.5 生成北侧友方水晶！
        simNowMs += 300L;
        var p2Boss = CreateBossEntity(2100UL, 0x459Fu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x9D14u);
        var northCrystal = CreateHelperEntity(6001UL, 0x45A3u, new Vector3(100f, 0f, 84f)); // 北侧 CrystalOfLight
        var fP2Enter = CreateCombatFrame(simNowMs, 1238u, playerPos, partnerPos, [p2Boss, northCrystal], [], []);
        coordinator.OnCombatFrame(in fP2Enter, false, false);
        Assert.Equal("P2", host.ActivePhaseId);

        simNowMs += 100L;
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, false);
        var fP2Lr = CreateCombatFrame(
            simNowMs,
            1238u,
            playerPos,
            partnerPos,
            [p2Boss, northCrystal],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 2100UL, ActionId = 0x9D14u },
                new CombatEvent { Kind = CombatEventKind.Tether, ObservedAtMs = simNowMs, ActorObjectId = PlayerId, TargetObjectId = PartnerId, ActionId = 0x6Eu }
            ]);
        coordinator.OnCombatFrame(in fP2Lr, false, false);

        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1);
        Assert.Equal(SlotAssignmentMode.TopologyUncrossing, host.Sink.ChoreographyBuffer.SlotRules[0].Mode);
        Assert.True(host.Sink.ChoreographyBuffer.CoupledConstraintCount >= 1);
        Assert.Equal(8f, host.Sink.ChoreographyBuffer.CoupledConstraints[0].MinDistanceYalms);

        // 10Hz + 150ms 闭环推进 2.5s，验证玩家拉开光链使服务端滞后链长 >= 8y！
        for (var step = 0; step < 50; step++)
        {
            simNowMs += 50L;
            executor.FlushDueDeliveries(simNowMs);
            var frame = CreateCombatFrame(simNowMs, 1238u, playerPos, partnerPos, [p2Boss, northCrystal], [], []);
            coordinator.OnCombatFrame(in frame, false, false);
            playerPos = StepPlayerKinematics(playerPos, coordinator.LatestMicroRequest, stepSec: 0.05f, speedYalmsPerSec: 6f, out var moved);
            quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, moved);
        }

        var lrServerPos = quantizer.GetServerPositionAt(simNowMs + 75L);
        var lrChainDist = Vector2.Distance(lrServerPos, new Vector2(partnerPos.X, partnerPos.Z));
        Assert.True(lrChainDist >= 8f, $"Light Rampant chain length under 10Hz+150ms must be >= 8y, actual={lrChainDist:F2}y");

        // 3) P3 时间压缩·绝（Return 回返锚点 + 定身前 Shadoweye 凝视背对锁向）
        simNowMs += 200L;
        var p3Boss = CreateBossEntity(2200UL, 0x45A7u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x9D4Au);
        playerPos = new Vector3(100f, 0f, 90.5f); // 锚点位于正北 9.5y（背对中心应朝向正北 π rad）
        var fP3Enter = CreateCombatFrame(simNowMs, 1238u, playerPos, partnerPos, [p3Boss], [], []);
        coordinator.OnCombatFrame(in fP3Enter, false, false);
        Assert.Equal("P3", host.ActivePhaseId);

        simNowMs += 100L;
        var p3Statuses = new[]
        {
            new StatusSnapshot(PlayerId, 0x997u, 2200UL, 11_000L, 1), // Short DarkFire
            new StatusSnapshot(PlayerId, 0x998u, 2200UL, 18_000L, 1), // Shadoweye
            new StatusSnapshot(PlayerId, 0x994u, 2200UL, 10_000L, 1)  // Return
        };
        var p3Events = new[]
        {
            new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2200UL, TargetObjectId = PlayerId, ActionId = 0x997u },
            new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2200UL, TargetObjectId = PlayerId, ActionId = 0x998u },
            new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2200UL, TargetObjectId = PlayerId, ActionId = 0x994u }
        };
        var fP3Rel = CreateCombatFrame(simNowMs, 1238u, playerPos, partnerPos, [p3Boss], p3Statuses, p3Events);
        coordinator.OnCombatFrame(in fP3Rel, false, false);

        var p3Buf = host.Sink.ChoreographyBuffer;
        Assert.True(p3Buf.DebuffRuleCount >= 1, "Ultimate Relativity must emit DebuffWaveExpander.");
        Assert.True(p3Buf.TemporalAnchorCount >= 1, "Ultimate Relativity must emit TemporalAnchorConstraint for Return.");
        var anchor = p3Buf.TemporalAnchors[0];
        Assert.True(anchor.RequiresPreStunFacingLock, "Shadoweye requires pre-stun facing lock.");
        Assert.Equal(new Vector2(100f, 90.5f), anchor.RecordedAnchorXZ);
        Assert.True(MathF.Abs(MathF.Abs(anchor.LockedFacingRad) - MathF.PI) < 0.05f, $"Expected outward north facing (~PI rad), got {anchor.LockedFacingRad:F3}");
        Assert.True(p3Buf.KinematicsOverrideCount >= 1);
        Assert.Equal(KinematicsOverrideKind.GazeAway, p3Buf.KinematicsOverrides[0].Kind);

        // 4) P4 结晶时间（跨阶段北侧水晶黑板保护 + 雷达 "CRYSTAL" 地标 + 强制疾跑窗口 + 二次回返）
        simNowMs += 300L;
        playerPos = new Vector3(100f, 0f, 89f); // 初始距离北侧水晶 (100, 84) 仅 5y，处于 Minkowski 禁区内！
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, false);

        var p4Usurper = CreateBossEntity(2300UL, 0x45A9u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0x9D30u);
        var fP4Enter = CreateCombatFrame(simNowMs, 1238u, playerPos, partnerPos, [p4Usurper], [], []);
        coordinator.OnCombatFrame(in fP4Enter, false, false);
        Assert.Equal("P4", host.ActivePhaseId);

        // 注意：P4 帧里故意不再放 northCrystal 实体，严格检验 P2 跨 P3 到 P4 的黑板持久性！
        simNowMs += 100L;
        var fP4Ct = CreateCombatFrame(
            simNowMs,
            1238u,
            playerPos,
            partnerPos,
            [p4Usurper],
            [new StatusSnapshot(PlayerId, 0x994u, 2300UL, 8_000L, 1)],
            [
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 2300UL, ActionId = 0x9D30u },
                new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2300UL, TargetObjectId = PlayerId, ActionId = 0x994u }
            ]);
        coordinator.OnCombatFrame(in fP4Ct, false, false);

        // 校验跨阶段黑板北侧水晶、2D 雷达 "CRYSTAL" 地标、Minkowski 友方水晶保护带、MandatoryHard 疾跑与二次回返！
        var fruBb = host.ActiveModule.Blackboard;
        Assert.Equal(new Vector2(100f, 84f), fruBb.GetVector2("fru_north_crystal_pos"));
        Assert.True(fruBb.GetInt64("fru_north_crystal_phase_changes") >= 2L);

        var hasCrystalRadar = false;
        for (var i = 0; i < host.Sink.RadarMarkerCount; i++)
        {
            if (string.Equals(host.Sink.RadarMarkers[i].Label, "CRYSTAL", StringComparison.Ordinal))
            {
                hasCrystalRadar = true;
                break;
            }
        }
        Assert.True(hasCrystalRadar, "2D radar must expose persisted north friendly crystal landmark 'CRYSTAL'.");

        var p4Buf = host.Sink.ChoreographyBuffer;
        Assert.True(p4Buf.CoupledConstraintCount >= 1);
        Assert.Equal(CoupledConstraintKind.FriendlyExclusionMinkowski, p4Buf.CoupledConstraints[0].Kind);
        Assert.Equal(new Vector2(100f, 84f), p4Buf.CoupledConstraints[0].StaticAnchorXZ);
        Assert.True(p4Buf.SprintWindowCount >= 1);
        Assert.Equal(SprintDirectivePriority.MandatoryHard, p4Buf.SprintWindows[0].Priority);
        Assert.Equal("fru_p4_crystallize_time_mandatory", p4Buf.SprintWindows[0].Tag);
        Assert.True(p4Buf.TemporalAnchorCount >= 1, "Crystallize Time must emit second Return TemporalAnchorConstraint.");

        // 10Hz + 150ms 闭环驱动 3.0s，验证玩家自动撤离北侧水晶 Minkowski 禁区（服务端观测距离 >= 15.5y），水晶零受击！
        for (var step = 0; step < 60; step++)
        {
            simNowMs += 50L;
            executor.FlushDueDeliveries(simNowMs);
            var frame = CreateCombatFrame(simNowMs, 1238u, playerPos, partnerPos, [p4Usurper], [], []);
            coordinator.OnCombatFrame(in frame, false, false);
            playerPos = StepPlayerKinematics(playerPos, coordinator.LatestMicroRequest, stepSec: 0.05f, speedYalmsPerSec: 7.8f, out var moved);
            quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, moved);
        }

        Assert.True(coordinator.IsAsyncEngineActive, "Async dual-track tactical engine must be active.");
        Assert.True(executor.CompletedSolveCount > 0, "DeterministicDelayedTacticalExecutor must deliver delayed plans.");
        var ctServerPos = quantizer.GetServerPositionAt(simNowMs + 75L);
        var distToCrystal = Vector2.Distance(ctServerPos, new Vector2(100f, 84f));
        Assert.True(distToCrystal >= 15.5f, $"Player AoE must clear north crystal Minkowski exclusion (>=15.5y) under 10Hz+150ms, actual={distToCrystal:F2}y");

        // 5) 稳态热路径 0 B 堆分配门禁。
        var steadyFrame = CreateCombatFrame(simNowMs + 50L, 1238u, playerPos, partnerPos, [p4Usurper], [], []);
        host.UpdateFrame(in steadyFrame);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        host.UpdateFrame(in steadyFrame);
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
    }

    // ─────────────────────────── 测试 3：DMU 5 阶段核心机制与 0 B 堆分配回归 ───────────────────────────

    [Fact]
    public void DmuFivePhaseMechanics_TruthLieBlackboard_TrailingExaflare_Passes10Hz150MsAndZeroGc()
    {
        using var packStage = StagedUltimatesPack.Create();
        using var loader = new TrustPackLoader(packStage.PacksDirectory);
        using var host = new TrustEncounterHost(loader);

        var simNowMs = 1_000L;
        using var executor = new DeterministicDelayedTacticalExecutor(() => simNowMs, defaultSimulatedComputeLatencyMs: 20L);
        var quantizer = new ClientPositionPacketQuantizer(NetworkSimulationProfile.Standard150Ms);
        var sprintAdvisor = new TimelineSprintReservationAdvisor();
        var coordinator = CreateCoordinator(host, executor, sprintAdvisor);

        var playerPos = new Vector3(100f, 0f, 106f);
        var partnerPos = new Vector3(106f, 0f, 100f);

        // P1：开怪入场，随后真实 BlizzardIIIBlowout (0xBA9E) 产生危险扇形，假 BlizzardIIIBlowoutFake (0xBA9B) 被过滤 + 假火环 (0x2A1) 翻转分摊为分散！
        var kefkaP1 = CreateBossEntity(BossId, 0x4C30u, new Vector3(100f, 0f, 100f));
        var fP1Pull = CreateCombatFrame(simNowMs, 1094u, playerPos, partnerPos, [kefkaP1], [], []);
        coordinator.OnCombatFrame(in fP1Pull, false, false);
        Assert.True(host.IsModuleActive);
        Assert.Equal("dmu", host.ActiveModuleKey);
        Assert.Equal("P1", host.ActivePhaseId);

        simNowMs += 50L;
        var helperReal = CreateHelperEntity(3101UL, 0x233Cu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0xBA9Eu);
        var helperFake = CreateHelperEntity(3102UL, 0x233Cu, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0xBA9Bu);

        var fP1 = CreateCombatFrame(
            simNowMs,
            1094u,
            playerPos,
            partnerPos,
            [kefkaP1, helperReal, helperFake],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 3101UL, ActionId = 0xBA9Eu },
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 3102UL, ActionId = 0xBA9Bu },
                new CombatEvent { Kind = CombatEventKind.Headmarker, ObservedAtMs = simNowMs, ActorObjectId = BossId, TargetObjectId = BossId, ActionId = 0x2A1u }, // Lie
                new CombatEvent { Kind = CombatEventKind.Headmarker, ObservedAtMs = simNowMs, ActorObjectId = PlayerId, TargetObjectId = PlayerId, ActionId = 0x80u } // Stack icon -> inverted to Spread!
            ]);
        coordinator.OnCombatFrame(in fP1, false, false);

        Assert.Equal(1, host.Sink.HazardCount); // 仅 1 个真实冰扇，假冰扇被精准过滤！
        Assert.Equal(HazardKind.Cone, host.Sink.Hazards[0].Kind);
        Assert.True(host.Sink.ChoreographyBuffer.DebuffRuleCount >= 1);
        Assert.Equal(DebuffWaveBehavior.SpreadCircle, host.Sink.ChoreographyBuffer.DebuffRules[0].Behavior);

        // P2：MapEffect PathOfLight 塔 + AllThingsEnding 分身投影。
        simNowMs += 200L;
        var bossP2 = CreateBossEntity(2400UL, 0x4C32u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0xBABCu);
        var fP2Enter = CreateCombatFrame(simNowMs, 1094u, playerPos, partnerPos, [bossP2], [], []);
        coordinator.OnCombatFrame(in fP2Enter, false, false);
        Assert.Equal("P2", host.ActivePhaseId);

        simNowMs += 100L;
        var fP2Tower = CreateCombatFrame(
            simNowMs,
            1094u,
            playerPos,
            partnerPos,
            [bossP2],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.MapEffect, ObservedAtMs = simNowMs, ActionId = 0x00020001u, AuxiliaryValue = 1u },
                new CombatEvent { Kind = CombatEventKind.MapEffect, ObservedAtMs = simNowMs, ActionId = 0x00020001u, AuxiliaryValue = 3u },
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 2400UL, ActionId = 0xBADDu }
            ]);
        coordinator.OnCombatFrame(in fP2Tower, false, false);
        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1);
        Assert.True(host.Sink.ChoreographyBuffer.CloneRuleCount >= 1);

        // P3：Chaos/Exdeath + 空间元素水晶入黑板 + Limit Cut 麻将槽位 + BlizzardIII Freezing。
        simNowMs += 200L;
        var chaosP3 = CreateBossEntity(2500UL, 0x4C34u, new Vector3(95f, 0f, 100f));
        var exdeathP3 = CreateBossEntity(2501UL, 0x4C35u, new Vector3(105f, 0f, 100f), isCasting: true, castActionId: 0xBB11u);
        var fireCrystal = CreateEventObj(6101UL, 0x1EC03Au, new Vector3(100f, 0f, 88f));
        var fP3Enter = CreateCombatFrame(simNowMs, 1094u, playerPos, partnerPos, [chaosP3, exdeathP3, fireCrystal], [], []);
        coordinator.OnCombatFrame(in fP3Enter, false, false);
        Assert.Equal("P3", host.ActivePhaseId);

        simNowMs += 100L;
        var fP3Mech = CreateCombatFrame(
            simNowMs,
            1094u,
            playerPos,
            partnerPos,
            [chaosP3, exdeathP3, fireCrystal],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.Headmarker, ObservedAtMs = simNowMs, ActorObjectId = PlayerId, TargetObjectId = PlayerId, ActionId = 0x150u },
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 2501UL, ActionId = 0xBB11u }
            ]);
        coordinator.OnCombatFrame(in fP3Mech, false, false);
        Assert.True(host.ActiveModule!.Blackboard.SpatialCount >= 1);
        Assert.True(host.Sink.ChoreographyBuffer.SlotRuleCount >= 1);
        Assert.True(host.Sink.ChoreographyBuffer.KinematicsOverrideCount >= 1);
        Assert.Equal(KinematicsOverrideKind.DeepFreeze, host.Sink.ChoreographyBuffer.KinematicsOverrides[0].Kind);

        // P4：NeoExdeath 伪装真伪 Buff (0x461 = Fake) 写入跨阶段黑板并翻转 ForkedLightning 为 Stack！
        simNowMs += 200L;
        var neoExdeath = CreateBossEntity(2600UL, 0x4C36u, new Vector3(100f, 0f, 95f), isCasting: true, castActionId: 0xBB14u);
        var fP4Enter = CreateCombatFrame(simNowMs, 1094u, playerPos, partnerPos, [neoExdeath], [], []);
        coordinator.OnCombatFrame(in fP4Enter, false, false);
        Assert.Equal("P4", host.ActivePhaseId);

        simNowMs += 100L;
        var fP4Truth = CreateCombatFrame(
            simNowMs,
            1094u,
            playerPos,
            partnerPos,
            [neoExdeath],
            [
                new StatusSnapshot(2600UL, 0x808u, 2600UL, 10_000L, 1) { ExtraParam = 0x461 },
                new StatusSnapshot(PlayerId, 0x15A8u, 2600UL, 8_000L, 1),
                new StatusSnapshot(PlayerId, 0x15AAu, 2600UL, 5_000L, 1)
            ],
            [
                new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2600UL, TargetObjectId = 2600UL, ActionId = 0x808u, AuxiliaryValue = 0x461u },
                new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2600UL, TargetObjectId = PlayerId, ActionId = 0x15A8u },
                new CombatEvent { Kind = CombatEventKind.StatusApplied, ObservedAtMs = simNowMs, ActorObjectId = 2600UL, TargetObjectId = PlayerId, ActionId = 0x15AAu }
            ]);
        coordinator.OnCombatFrame(in fP4Truth, false, false);
        Assert.Equal(1L, host.ActiveModule.Blackboard.GetInt64("dmu_p4_neo_truth_count"));
        Assert.True(host.Sink.ChoreographyBuffer.DebuffRuleCount >= 1);
        Assert.Equal(DebuffWaveBehavior.StackGroup, host.Sink.ChoreographyBuffer.DebuffRules[0].Behavior);
        Assert.True(host.Sink.ChoreographyBuffer.KinematicsOverrideCount >= 1);
        Assert.Equal(KinematicsOverrideKind.Stillness, host.Sink.ChoreographyBuffer.KinematicsOverrides[0].Kind);

        // P5：神凯夫卡 StrayApocalypse 7 步高速地火 + ActionEffect 确认 + 10Hz/150ms 避险闭环 + 0 B 稳态堆分配！
        simNowMs += 200L;
        var kefkaP5 = CreateBossEntity(2700UL, 0x4C37u, new Vector3(100f, 0f, 100f), isCasting: true, castActionId: 0xBB3Bu);
        var exaHelper = CreateHelperEntity(3201UL, 0x233Cu, new Vector3(100f, 0f, 106f), isCasting: true, castActionId: 0xBB3Cu);
        var fP5Enter = CreateCombatFrame(simNowMs, 1094u, playerPos, partnerPos, [kefkaP5, exaHelper], [], []);
        coordinator.OnCombatFrame(in fP5Enter, false, false);
        Assert.Equal("P5", host.ActivePhaseId);

        simNowMs += 100L;
        quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, false);
        var fP5Exa = CreateCombatFrame(
            simNowMs,
            1094u,
            playerPos,
            partnerPos,
            [kefkaP5, exaHelper],
            [],
            [
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 3201UL, ActionId = 0xBB3Cu },
                new CombatEvent { Kind = CombatEventKind.CastStarted, ObservedAtMs = simNowMs, ActorObjectId = 2700UL, ActionId = 0xC24Eu }
            ]);
        coordinator.OnCombatFrame(in fP5Exa, false, false);

        Assert.True(host.Sink.HazardCount >= 2, "DMU P5 must submit real Exaflare and Quake hazards.");
        Assert.True(host.Sink.ChoreographyBuffer.TrailingWaveCount >= 1, "DMU P5 StrayApocalypse must submit TrailingWaveSpec.");
        Assert.True(host.Sink.ChoreographyBuffer.SprintWindowCount >= 1);

        // 10Hz + 150ms 避险步进 2.0s，确保玩家走出中心 10y Quake 钢铁圈外（服务端滞后坐标距中心 >= 10.0y）。
        for (var step = 0; step < 40; step++)
        {
            simNowMs += 50L;
            executor.FlushDueDeliveries(simNowMs);
            var frame = CreateCombatFrame(simNowMs, 1094u, playerPos, partnerPos, [kefkaP5, exaHelper], [], []);
            coordinator.OnCombatFrame(in frame, false, false);
            playerPos = StepPlayerKinematics(playerPos, coordinator.LatestMicroRequest, stepSec: 0.05f, speedYalmsPerSec: 6f, out var moved);
            quantizer.RecordClientSample(simNowMs, new Vector2(playerPos.X, playerPos.Z), 0f, moved);
        }

        Assert.True(coordinator.IsAsyncEngineActive, "Async dual-track tactical engine must be active.");
        Assert.True(executor.CompletedSolveCount > 0, "DeterministicDelayedTacticalExecutor must deliver delayed plans.");
        var dmuServerPos = quantizer.GetServerPositionAt(simNowMs + 75L);
        var distFromQuake = Vector2.Distance(dmuServerPos, new Vector2(100f, 100f));
        Assert.True(
            distFromQuake >= 10.0f,
            $"DMU P5 player must evade 10y Quake circle under 10Hz+150ms, actual dist={distFromQuake:F2}y, playerPos={playerPos}, microActive={coordinator.LatestMicroRequest.IsActive}, microTarget={coordinator.LatestMicroRequest.TargetPoint3D}, hazards={host.Sink.HazardCount}, tier={coordinator.LastSolverResult.Tier}, needsMove={coordinator.LastSolverResult.NeedsMove}, asyncActive={coordinator.IsAsyncEngineActive}");

        // 稳态热路径 0 B 堆分配门禁！
        var steadyFrame = CreateCombatFrame(simNowMs + 50L, 1094u, playerPos, partnerPos, [kefkaP5], [], []);
        host.UpdateFrame(in steadyFrame);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        host.UpdateFrame(in steadyFrame);
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
    }

    // ─────────────────────────── 辅助工厂与真实 TrustPack.Ultimates.dll 挂载 ───────────────────────────

    private sealed class StagedUltimatesPack : IDisposable
    {
        public string RootDirectory { get; }
        public string PacksDirectory { get; }

        private StagedUltimatesPack(string root, string packs)
        {
            RootDirectory = root;
            PacksDirectory = packs;
        }

        public static StagedUltimatesPack Create()
        {
            var repoRoot = FindRepoRoot();
            var packDll = Path.Combine(repoRoot, "Output", "Debug", "TrustPacks", "TrustPack.Ultimates.dll");
            if (!File.Exists(packDll))
                packDll = Path.Combine(repoRoot, "Output", "Release", "TrustPacks", "TrustPack.Ultimates.dll");
            Assert.True(File.Exists(packDll), $"TrustPack.Ultimates.dll not found under Output/Debug/TrustPacks or Output/Release/TrustPacks (repoRoot={repoRoot}).");

            var indexPath = Path.Combine(repoRoot, "trust-packs", "pack-index.json");
            Assert.True(File.Exists(indexPath), $"pack-index.json not found at {indexPath}.");

            var root = Path.Combine(Path.GetTempPath(), "ae4_ult_partb_" + Guid.NewGuid().ToString("N"));
            var packsDir = Path.Combine(root, "TrustPacks");
            Directory.CreateDirectory(packsDir);
            File.Copy(packDll, Path.Combine(packsDir, "TrustPack.Ultimates.dll"), overwrite: true);
            File.Copy(indexPath, Path.Combine(packsDir, "pack-index.json"), overwrite: true);
            return new StagedUltimatesPack(root, packsDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(RootDirectory))
                    Directory.Delete(RootDirectory, recursive: true);
            }
            catch
            {
            }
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
            throw new DirectoryNotFoundException("Unable to locate AEAssist4.sln above AppContext.BaseDirectory.");
        }
    }

    private static TrustCombatCoordinator CreateCoordinator(
        TrustEncounterHost encounterHost,
        DeterministicDelayedTacticalExecutor delayedExecutor,
        TimelineSprintReservationAdvisor sprintAdvisor)
    {
        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.AsyncSolverEnabled = true;
        config.Trust.Radar.Enabled = true;
        config.Trust.SprintReservationEnabled = true;
        config.Trust.Coop.ForceHumanPartyMode = true;

        return new TrustCombatCoordinator(
            config,
            new TrustWorldHintsChannel(),
            new AutoHazardSensor(new StubActionGeometryData()),
            new AllyKinematicsTracker(),
            new CooperativeHazardResolver(),
            new HybridAvoidanceSolver(),
            new BuiltInDungeonCatalog(),
            new RollingWalkablePatch(),
            new RadarSnapshotDoubleBuffer(),
            computeExecutor: delayedExecutor,
            realtimeGuard: new SyncRealtimeGuard(),
            strategyCatalog: new StrategyProfileCatalog(StrategyPresetKind.Game8),
            choreographyBuilder: new ChoreographyGraphBuilder(),
            slotSolver: new CombinatorialSlotSolver(),
            sprintReservationAdvisor: sprintAdvisor,
            encounterHost: encounterHost);
    }

    private static Vector3 StepPlayerKinematics(
        Vector3 currentPos,
        in MicroMovementRequest micro,
        float stepSec,
        float speedYalmsPerSec,
        out bool moved)
    {
        if (!micro.IsActive)
        {
            moved = false;
            return currentPos;
        }

        var curXZ = new Vector2(currentPos.X, currentPos.Z);
        var tgtXZ = new Vector2(micro.TargetPoint3D.X, micro.TargetPoint3D.Z);
        var delta = tgtXZ - curXZ;
        var dist = delta.Length();
        if (dist <= 0.05f)
        {
            moved = false;
            return currentPos;
        }

        var maxStep = speedYalmsPerSec * stepSec;
        var nextXZ = dist <= maxStep ? tgtXZ : curXZ + ((delta / dist) * maxStep);
        moved = true;
        return new Vector3(nextXZ.X, 0f, nextXZ.Y);
    }

    private static EntitySnapshot CreateBossEntity(
        ulong objectId,
        uint dataId,
        Vector3 pos,
        bool isCasting = false,
        uint castActionId = 0u) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 5.0f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: isCasting,
            CastActionId: isCasting ? castActionId : null,
            CastRemainingMs: isCasting ? 3500L : null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 1_000_000u,
            MaxHp: 1_000_000u,
            CurrentMp: 10_000u,
            MaxMp: 10_000u,
            CurrentTargetObjectId: PlayerId)
        {
            IsBoss = true,
            ObjectKind = EntityObjectKind.BattleNpc,
            CastLocation = pos,
            CastTotalMs = isCasting ? 5000L : null
        };

    private static EntitySnapshot CreateHelperEntity(
        ulong objectId,
        uint dataId,
        Vector3 pos,
        bool isCasting = false,
        uint castActionId = 0u) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 0.5f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: isCasting,
            CastActionId: isCasting ? castActionId : null,
            CastRemainingMs: isCasting ? 3000L : null,
            IsTargetable: false,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 100_000u,
            MaxHp: 100_000u,
            CurrentMp: 0u,
            MaxMp: 0u,
            CurrentTargetObjectId: null)
        {
            IsBoss = false,
            ObjectKind = EntityObjectKind.BattleNpc,
            CastLocation = pos,
            CastTotalMs = isCasting ? 4000L : null
        };

    private static EntitySnapshot CreateEventObj(ulong objectId, uint dataId, Vector3 pos) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Friendly,
            PositionYalms: pos,
            HitboxRadiusYalms: 0.5f,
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

    private static CombatFrame CreateCombatFrame(
        long sampledAtMs,
        uint territoryId,
        Vector3 playerPos,
        Vector3 partnerPos,
        EntitySnapshot[] entities,
        StatusSnapshot[] statuses,
        CombatEvent[] events)
    {
        var party = new[]
        {
            new PartyMemberSnapshot(
                Slot: 1,
                ObjectId: PlayerId,
                JobId: JobId.Samurai,
                Level: 100,
                CurrentHp: 100_000u,
                MaxHp: 100_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsDead: false)
            {
                Role = JobRole.MeleeDps,
                PositionYalms = playerPos
            },
            new PartyMemberSnapshot(
                Slot: 2,
                ObjectId: PartnerId,
                JobId: JobId.Paladin,
                Level: 100,
                CurrentHp: 120_000u,
                MaxHp: 120_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsDead: false)
            {
                Role = JobRole.Tank,
                PositionYalms = partnerPos
            }
        };

        var allEntities = new EntitySnapshot[entities.Length + 1];
        Array.Copy(entities, allEntities, entities.Length);
        allEntities[entities.Length] = new EntitySnapshot(
            ObjectId: PartnerId,
            DataId: 0u,
            Category: CombatEntityCategory.PartyMember,
            PositionYalms: partnerPos,
            HitboxRadiusYalms: 0.5f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: false,
            CastActionId: null,
            CastRemainingMs: null,
            IsTargetable: true,
            IsHostile: false,
            IsDead: false,
            InCombat: true,
            CurrentHp: 120_000u,
            MaxHp: 120_000u,
            CurrentMp: 10_000u,
            MaxMp: 10_000u,
            CurrentTargetObjectId: null)
        {
            ObjectKind = EntityObjectKind.Player
        };

        var targetId = entities.Length > 0 ? entities[0].ObjectId : (ulong?)null;
        return new CombatFrame
        {
            Header = new CombatFrameHeader(sampledAtMs, territoryId, 1UL),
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
                JobId: JobId.Samurai,
                Level: 100,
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
                CurrentTargetObjectId: targetId)
            {
                Role = JobRole.MeleeDps,
                PartyPosition = PartyPosition.D1
            },
            CurrentTarget = new CurrentTargetSnapshot(targetId),
            Entities = allEntities,
            Party = party,
            Statuses = statuses,
            Events = new CombatEventBatch(
                WindowStartMs: Math.Max(0L, sampledAtMs - 50L),
                WindowEndMs: sampledAtMs,
                Loss: default,
                Events: events)
        };
    }

    private sealed class StubActionGeometryData : IMemApiData
    {
        public string? GetActionName(uint actionId) => null;
        public string? GetStatusName(uint statusId) => null;
        public string? GetItemName(uint itemId) => null;
        public string? GetTerritoryName(uint territoryId) => null;
        public byte? GetActionCastType(uint actionId) => null;
        public byte? GetActionEffectRange(uint actionId) => null;
        public byte? GetActionXAxisModifier(uint actionId) => null;
        public bool? GetActionCanTargetHostile(uint actionId) => null;
        public bool? GetActionCanTargetFriendly(uint actionId) => null;
        public bool? GetActionCanTargetSelf(uint actionId) => null;
        public bool? GetActionCanTargetDead(uint actionId) => null;
        public bool? GetStatusCanDispel(uint statusId) => null;
        public bool? GetStatusIsHarmful(uint statusId) => null;

        public bool TryGetActionText(uint actionId, out string name, out string description, out string macro)
        {
            name = string.Empty;
            description = string.Empty;
            macro = string.Empty;
            return false;
        }

        public IReadOnlyList<PotionItemInfo> GetPotionItems() => [];
    }
}
