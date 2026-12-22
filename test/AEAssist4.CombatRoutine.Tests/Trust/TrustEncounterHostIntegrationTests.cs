using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Components;
using AEAssist4.Trust.EncounterSdk.Flow;
using AEAssist4.Trust.EncounterSdk.Packs;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v3 Phase 1B 端到端集成测试：
/// 1) 合成绝巴哈（UCOB）跨阶段拘束器闭环（P1 带位生成 3 个 EventObj Neurolink → P2 → P3 灾厄三重奏顺时针分配与雷达地标 + 0 B GC + 零 SetPos）；
/// 2) 流式 C# <see cref="DungeonFlowModule"/> 溶洞珊瑚解谜 + T/H/D 职能矩阵 + <see cref="BranchGateNode"/> 闭环；
/// 3) <see cref="TrustEncounterHost"/> <c>1.0ms</c> 连续 5 帧超时熔断 + 异常自动无缝回退 <see cref="AutoHazardSensor"/>；
/// 4) <see cref="TrustPackLoader"/> 索引解析、可回收 ALC 按需加载/卸载零锁文件与用户热覆写优先验证。
/// </summary>
public sealed class TrustEncounterHostIntegrationTests
{
    private const uint UcobTerritoryId = 733u;
    private const uint TwintaniaDataId = 8167u;
    private const uint NeurolinkDataId = 2008819u;
    private const uint BahamutDataId = 8172u;
    private const uint P1PhaseCastId = 9895u;
    private const uint P2PhaseCastId = 9900u;

    private const ulong PlayerId = 1001UL;
    private const ulong OtId = 1002UL;
    private const ulong HealerId = 1003UL;
    private const ulong BossId = 2001UL;

    // ─────────────────────────── 测试 1：合成绝巴哈（UCOB）跨阶段拘束器闭环 ───────────────────────────

    [Fact]
    public void UcobCrossPhaseNeurolinkClosedLoopDrivesPlayerToAssignedNeurolinkWithRadarTelemetryAndZeroGc()
    {
        using var packLoader = new TrustPackLoader();
        packLoader.RegisterEncounterFactory(
            "ucob_synthetic",
            UcobTerritoryId,
            TwintaniaDataId,
            static () => new SyntheticUcobModule(),
            TrustEncounterCategory.Ultimate);

        using var encounterHost = new TrustEncounterHost(packLoader);
        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.AsyncSolverEnabled = false; // 同步确定性闭环驱动
        config.Trust.Radar.Enabled = true;

        var hintsChannel = new TrustWorldHintsChannel();
        var dataApi = new StubActionGeometryData();
        var hazardSensor = new AutoHazardSensor(dataApi);
        var kinematicsTracker = new AllyKinematicsTracker();
        var coopResolver = new CooperativeHazardResolver();
        var solver = new HybridAvoidanceSolver();
        var catalog = new BuiltInDungeonCatalog();
        var patch = new RollingWalkablePatch();
        var radarBuffer = new RadarSnapshotDoubleBuffer();
        var strategyCatalog = new StrategyProfileCatalog(StrategyPresetKind.Game8);
        var graphBuilder = new ChoreographyGraphBuilder();
        var slotSolver = new CombinatorialSlotSolver();

        var coordinator = new TrustCombatCoordinator(
            config,
            hintsChannel,
            hazardSensor,
            kinematicsTracker,
            coopResolver,
            solver,
            catalog,
            patch,
            radarBuffer,
            strategyCatalog: strategyCatalog,
            choreographyBuilder: graphBuilder,
            slotSolver: slotSolver,
            encounterHost: encounterHost);

        // 模拟 P1 坦克带位生成的 3 个非对称 EventObj 拘束器坐标：
        // 巴哈姆特在 P3 位于东侧 (14, 0)，因此顺时针（以 +X 为 0° 参考北，FFXIV 顺时针）顺序：
        // NL-2(9,-2) 在东偏北, NL-3(-2,10) 在南偏西, NL-1(-6,-8) 在西北；
        // 精确按 EncounterBlackboard.SortClockwiseAround((0,0), (1,0)) 排序后分配 OT / Party / MT。
        var nl1Pos = new Vector3(-6f, 0f, -8f);
        var nl2Pos = new Vector3(9f, 0f, -2f);
        var nl3Pos = new Vector3(-2f, 0f, 10f);

        var playerPos = new Vector3(0f, 0f, 0f);
        long nowMs = 1_000L;

        // 阶段 P1：Twintania 与 3 个 EventObj Neurolink 陆续落地。
        var p1Entities = new[]
        {
            CreateBossEntity(BossId, TwintaniaDataId, new Vector3(0f, 0f, -5f), isCasting: false, castActionId: 0u),
            CreateNeurolinkEntity(5001UL, nl1Pos),
            CreateNeurolinkEntity(5002UL, nl2Pos),
            CreateNeurolinkEntity(5003UL, nl3Pos)
        };

        var frameP1Start = CreateCombatFrame(nowMs, UcobTerritoryId, playerPos, PartyPosition.MT, p1Entities);
        coordinator.OnCombatFrame(in frameP1Start, isCombatPaused: false, isCombatStopped: false);

        Assert.True(encounterHost.IsModuleActive);
        Assert.Equal("ucob_synthetic", encounterHost.ActiveModuleKey);
        Assert.Equal("P1_Twintania", encounterHost.ActivePhaseId);

        var ucobModule = Assert.IsType<SyntheticUcobModule>(encounterHost.ActiveModule);
        Assert.Equal(3, ucobModule.Blackboard.SpatialCount);
        Assert.NotNull(ucobModule.FindComponent<P1TransientComponent>());

        // 触发 P1 → P2（Nael）转阶段：验证 phase-local 组件被卸载，但 KeepOnPhaseChange=true 的拘束器追踪器与黑板完整保留！
        nowMs += 500L;
        var p1TransitionEntities = new[]
        {
            CreateBossEntity(BossId, TwintaniaDataId, new Vector3(0f, 0f, -5f), isCasting: true, castActionId: P1PhaseCastId),
            CreateNeurolinkEntity(5001UL, nl1Pos),
            CreateNeurolinkEntity(5002UL, nl2Pos),
            CreateNeurolinkEntity(5003UL, nl3Pos)
        };
        var frameP1Cast = CreateCombatFrame(nowMs, UcobTerritoryId, playerPos, PartyPosition.MT, p1TransitionEntities);
        coordinator.OnCombatFrame(in frameP1Cast, isCombatPaused: false, isCombatStopped: false);
        Assert.Equal("P2_Nael", encounterHost.ActivePhaseId);
        Assert.Null(ucobModule.FindComponent<P1TransientComponent>());
        Assert.Equal(3, ucobModule.Blackboard.SpatialCount);

        // 触发 P2 → P3（Bahamut 灾厄三重奏）：巴哈姆特出现在东侧 (14, 0)。
        nowMs += 500L;
        var bahamutPos = new Vector3(14f, 0f, 0f);
        var p3Entities = new[]
        {
            CreateBossEntity(BossId, BahamutDataId, bahamutPos, isCasting: true, castActionId: P2PhaseCastId),
            CreateNeurolinkEntity(5001UL, nl1Pos),
            CreateNeurolinkEntity(5002UL, nl2Pos),
            CreateNeurolinkEntity(5003UL, nl3Pos)
        };
        var frameP3Enter = CreateCombatFrame(nowMs, UcobTerritoryId, playerPos, PartyPosition.MT, p3Entities);
        coordinator.OnCombatFrame(in frameP3Enter, isCombatPaused: false, isCombatStopped: false);

        Assert.Equal("P3_Bahamut", encounterHost.ActivePhaseId);
        Assert.Equal("calamity_trio", encounterHost.ActiveStateName);
        Assert.Equal(3, ucobModule.Blackboard.SpatialCount);

        // 计算相对巴哈姆特方位 (14, 0) 的精确顺时针排序，确认 MT 应前往第 3 个拘束器（index 2）。
        Span<PersistedSpatialMarker> expectedSorted = new PersistedSpatialMarker[3];
        var nCount = ucobModule.Blackboard.GetSpatialsByTag(SyntheticUcobModule.NeurolinkTag, expectedSorted);
        Assert.Equal(3, nCount);
        EncounterBlackboard.SortClockwiseAround(Vector2.Zero, Vector2.Normalize(new Vector2(bahamutPos.X, bahamutPos.Z)), expectedSorted);
        var expectedMtNeurolinkXZ = expectedSorted[2].PosXZ;

        // 闭环推进 60 帧（50ms/帧 = 3.0s），仅按 TrustCombatCoordinator.LatestMicroRequest 运动学积分移动（严禁 SetPos）！
        const float stepSec = 0.05f;
        const float moveSpeed = 6.0f;
        for (var step = 0; step < 60; step++)
        {
            nowMs += 50L;
            var frame = CreateCombatFrame(nowMs, UcobTerritoryId, playerPos, PartyPosition.MT, p3Entities);
            coordinator.OnCombatFrame(in frame, isCombatPaused: false, isCombatStopped: false);

            var micro = coordinator.LatestMicroRequest;
            if (micro.IsActive)
            {
                var curXZ = new Vector2(playerPos.X, playerPos.Z);
                var targetXZ = new Vector2(micro.TargetPoint3D.X, micro.TargetPoint3D.Z);
                var delta = targetXZ - curXZ;
                var dist = delta.Length();
                var maxStep = moveSpeed * stepSec;
                var nextXZ = dist <= maxStep ? targetXZ : curXZ + (delta / dist) * maxStep;
                playerPos = new Vector3(nextXZ.X, 0f, nextXZ.Y);
            }
        }

        // 断言 1：玩家已安全走到 MT 被分配的 P1 实测拘束器坐标内（<= 1.5y）。
        var finalPlayerXZ = new Vector2(playerPos.X, playerPos.Z);
        var distToAssigned = Vector2.Distance(finalPlayerXZ, expectedMtNeurolinkXZ);
        Assert.True(
            distToAssigned <= 1.5f,
            $"Expected MT to arrive inside assigned P1 Neurolink {expectedMtNeurolinkXZ}, actual={finalPlayerXZ}, dist={distToAssigned:F3}y");

        // 断言 2：2D 雷达快照包含 NL-1 / NL-2 / NL-3 持久地标与 P3_Bahamut / calamity_trio 遥测。
        Assert.True(coordinator.TryGetSnapshot(out var radarSnapshot));
        Assert.Equal(3, radarSnapshot.LandmarkCount);
        Assert.Equal("ucob_synthetic", radarSnapshot.EncounterModuleKey);
        Assert.Equal("P3_Bahamut", radarSnapshot.EncounterPhaseId);
        Assert.Equal("calamity_trio", radarSnapshot.EncounterStateName);

        var labels = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < radarSnapshot.LandmarkCount; i++)
        {
            if (!string.IsNullOrEmpty(radarSnapshot.Landmarks[i].Label))
                labels.Add(radarSnapshot.Landmarks[i].Label!);
        }
        Assert.Contains("NL-1", labels);
        Assert.Contains("NL-2", labels);
        Assert.Contains("NL-3", labels);

        // 断言 3：稳态热路径 0 B 堆分配（JIT 预热后测量单帧 OnCombatFrame）。
        var steadyFrame = CreateCombatFrame(nowMs + 50L, UcobTerritoryId, playerPos, PartyPosition.MT, p3Entities);
        coordinator.OnCombatFrame(in steadyFrame, isCombatPaused: false, isCombatStopped: false);

        var beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
        coordinator.OnCombatFrame(in steadyFrame, isCombatPaused: false, isCombatStopped: false);
        var afterAlloc = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, afterAlloc - beforeAlloc);
    }

    // ─────────────────────────── 测试 2：流式 C# DungeonFlowModule 珊瑚解谜 + T/H/D + BranchGate ───────────────────────────

    [Fact]
    public void FluentCSharpDungeonFlowSolvesCoralPuzzleAppliesRoleMatrixAndRoutesBranchGate()
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = Vector3.Zero });
        world.AddEventObject(objectId: 9101UL, dataId: 2000601u, new Vector3(30f, 0f, -4f), "Red Coral");
        world.AddEventObject(objectId: 9102UL, dataId: 2000602u, new Vector3(30f, 0f, 4f), "Blue Coral");
        world.AddEventObject(objectId: 9103UL, dataId: 2000900u, new Vector3(40f, 0f, 0f), "Shortcut Gate");

        var clock = new StepClock();
        var dutyControl = new MockMemApiDutyControl(world);
        var interaction = new MockMemApiWorldInteraction(world) { MaxInteractDistanceYalms = 4.0f };
        var movement = new MockMemApiMovement(world);
        var navigation = new MockMemApiNavigation(world) { IsAvailable = false };
        var action = new StubMemApiAction();
        var yesNoConfirmed = 0;

        var prep = new PrepAndRecoveryService(dutyControl, interaction, action, clock);
        var macroNav = new MacroNavexController(navigation);
        var watchdog = new StuckWatchdog();
        var flow = new DungeonFlowEngine(
            macroNav,
            interaction,
            dutyControl,
            movement,
            prep,
            watchdog,
            clock,
            confirmSelectYesNo: () =>
            {
                yesNoConfirmed++;
                return true;
            });

        var flowModule = new SastashaCoralFluentFlowModule();
        var plan = TrustSettings.CreateDefaultRunPlan();
        plan.OpenChests = false;

        // 1. 以近战 DPS 启动：验证 NpcRoleBehaviorProfile（MaxNpcHealerDistance + DragAggroToNpcTank）。
        flow.StartDungeonFlow(flowModule, plan, Vector3.Zero, JobRole.MeleeDps);
        Assert.Equal(NpcRoleCategory.Melee, flow.ActiveRoleProfile.Role);
        Assert.True(flow.ActiveRoleProfile.DragAggroToNpcTank);

        var clueActor = new EncounterActor
        {
            EntityId = 9000UL,
            DataId = SastashaCoralFluentFlowModule.CoralClueDataId,
            PositionYalms = new Vector3(5f, 0f, 0f),
            EventState = 2 // 蓝色珊瑚线索 → 写入黑板 2000602 + shortcut_open=true
        };

        // 1a. NPC 治疗掉队 25y（超过 MaxNpcHealerDistanceYalms=18y）：必须暂停前推等待。
        var farHealerParty = new[]
        {
            new EncounterActor { EntityId = 3001UL, Role = JobRole.Tank, IsNpcBuddy = true, PositionYalms = new Vector3(12f, 0f, 0f) },
            new EncounterActor { EntityId = 3002UL, Role = JobRole.Healer, IsNpcBuddy = true, PositionYalms = new Vector3(-25f, 0f, 0f) }
        };
        var waitOut = flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = Vector3.Zero,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            PartyActors = farHealerParty,
            NearbyActors = new[] { clueActor }
        });
        Assert.Equal(DungeonFlowState.WaitingForParty, waitOut.State);
        Assert.False(waitOut.MacroMovement.IsActive);
        // OnFrame 已同步识别线索并写入流式黑板！
        Assert.Equal(2000602L, flow.FlowBlackboard.GetInt64("coral_target_data_id"));
        Assert.True(flow.FlowBlackboard.GetFlag("shortcut_open"));

        // 1b. DPS 战斗中引到小怪仇恨（TargetId == PlayerId）：自动拖回给 NPC 坦克 (10, 0, 0)！
        var closeParty = new[]
        {
            new EncounterActor { EntityId = 3001UL, Role = JobRole.Tank, IsNpcBuddy = true, PositionYalms = new Vector3(10f, 0f, 0f) },
            new EncounterActor { EntityId = 3002UL, Role = JobRole.Healer, IsNpcBuddy = true, PositionYalms = new Vector3(2f, 0f, 0f) }
        };
        var aggroMob = new EncounterActor
        {
            EntityId = 4001UL,
            DataId = 100u,
            IsHostile = true,
            IsTargetable = true,
            TargetId = PlayerId,
            PositionYalms = new Vector3(1f, 0f, 1f)
        };
        var dragOut = flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = Vector3.Zero,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            InCombat = true,
            PartyActors = closeParty,
            NearbyActors = new[] { clueActor, aggroMob }
        });
        Assert.Equal(DungeonFlowState.EngagingCombat, dragOut.State);
        Assert.True(dragOut.MacroMovement.IsActive);
        Assert.Equal(new Vector3(10f, 0f, 0f), dragOut.MacroMovement.Destination3D);

        // 1c. 清怪并到达 pull_1 聚怪点 (20, 0, 0) → 推进至动态交互节点 coral_puzzle。
        var pullClearOut = flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = new Vector3(20f, 0f, 0f),
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            InCombat = false,
            PartyActors = new[]
            {
                new EncounterActor { EntityId = 3001UL, Role = JobRole.Tank, IsNpcBuddy = true, PositionYalms = new Vector3(22f, 0f, 0f) },
                new EncounterActor { EntityId = 3002UL, Role = JobRole.Healer, IsNpcBuddy = true, PositionYalms = new Vector3(15f, 0f, 0f) }
            },
            NearbyActors = new[] { clueActor }
        });
        Assert.Equal("coral_puzzle", flow.CurrentNodeId);

        // 2. 动态珊瑚交互节点：必须自动解析黑板 2000602（蓝珊瑚 9102UL）而非红珊瑚 9101UL，走近交互并确认 YesNo！
        var approachCoral = flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = new Vector3(20f, 0f, 0f),
            PlayerEntityId = PlayerId,
            IsDutyStarted = true,
            NearbyActors = new[] { clueActor }
        });
        Assert.True(approachCoral.MacroMovement.IsActive);
        Assert.Equal(new Vector3(30f, 0f, 4f), approachCoral.MacroMovement.Destination3D);

        // 走到蓝珊瑚旁并交互 + 确认 YesNo。
        world.SetPlayer(world.Player with { PositionYalms = new Vector3(29f, 0f, 4f) });
        clock.AdvanceMs(400);
        var interactOut = flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = new Vector3(29f, 0f, 4f),
            PlayerEntityId = PlayerId,
            IsDutyStarted = true,
            NearbyActors = new[] { clueActor }
        });
        Assert.Equal(DungeonFlowState.WaitingConfirmYesNo, interactOut.State);
        Assert.Contains(9102UL, interaction.InteractedEntityIds);
        Assert.DoesNotContain(9101UL, interaction.InteractedEntityIds);

        clock.AdvanceMs(400);
        flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = new Vector3(29f, 0f, 4f),
            PlayerEntityId = PlayerId,
            IsDutyStarted = true,
            NearbyActors = new[] { clueActor }
        });
        Assert.Equal(1, yesNoConfirmed);

        // 3. BranchGateNode 求值 shortcut_open == true：跳过 long_pull_node 直接路由至 shortcut_node！
        flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = new Vector3(29f, 0f, 4f),
            PlayerEntityId = PlayerId,
            IsDutyStarted = true,
            NearbyActors = new[] { clueActor }
        });
        Assert.Equal("shortcut_node", flow.CurrentNodeId);

        // 完成捷径传送到达落点 (70, 0, 0) → 推进至 BossNode（绑定 BossModuleKey 与圆形场地边界）。
        flow.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = new Vector3(70f, 0f, 0f),
            PlayerEntityId = PlayerId,
            IsDutyStarted = true,
            NearbyActors = new[] { clueActor }
        });
        Assert.Equal("boss_1", flow.CurrentNodeId);
        Assert.Equal("sastasha_boss1", flow.ActiveBossModuleKey);
        Assert.Equal(1200u, flow.ActiveBossPrimaryDataId);
        Assert.Equal(ArenaBoundsKind.Circle, flow.ActiveArenaBounds.Kind);
        Assert.Equal(16f, flow.ActiveArenaBounds.Param1);

        // 4. 切换坦克职能验证：坦克不拖仇恨且直接采用 WallToWall 领跑策略。
        flow.StartDungeonFlow(flowModule, plan, Vector3.Zero, JobRole.Tank);
        Assert.Equal(NpcRoleCategory.Tank, flow.ActiveRoleProfile.Role);
        Assert.False(flow.ActiveRoleProfile.DragAggroToNpcTank);
        Assert.Equal(PullPolicy.WallToWall, flow.ActiveRoleProfile.PreferredPullPolicy);
    }

    // ─────────────────────────── 测试 3：1.0ms×5 帧超时熔断 + 异常自动回退 AutoHazardSensor ───────────────────────────

    [Fact]
    public void TrustEncounterHostTripsAfterFiveSlowFramesOrExceptionAndFallsBackToAutoHazardSensor()
    {
        // 3A：1.0ms 连续 5 帧超时熔断后自动回退 AutoHazardSensor 继续躲避真实敌人读条圆形 AOE。
        var fakeClock = new ManualComputeClock();
        using var packLoader = new TrustPackLoader();
        var slowModule = new SlowEncounterModule(fakeClock, advanceMicrosecondsPerUpdate: 1500L);
        using var encounterHost = new TrustEncounterHost(packLoader, fakeClock);
        encounterHost.ActivateModule(slowModule, "slow_module", territoryId: 901u, primaryDataId: 500u);

        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.AsyncSolverEnabled = false;
        config.Trust.Coop.ForceHumanPartyMode = true;

        var dataApi = new StubActionGeometryData();
        dataApi.RegisterCircle(42001u, 6);
        var hazardSensor = new AutoHazardSensor(dataApi);

        var coordinator = new TrustCombatCoordinator(
            config,
            new TrustWorldHintsChannel(),
            hazardSensor,
            new AllyKinematicsTracker(),
            new CooperativeHazardResolver(),
            new HybridAvoidanceSolver(),
            new BuiltInDungeonCatalog(),
            new RollingWalkablePatch(),
            new RadarSnapshotDoubleBuffer(),
            encounterHost: encounterHost);

        var castingBoss = CreateBossEntity(BossId, 500u, new Vector3(0f, 0f, -6f), isCasting: true, castActionId: 42001u, castLoc: Vector3.Zero);
        for (var i = 1; i <= 4; i++)
        {
            var frame = CreateCombatFrame(1000L + (i * 100L), 901u, Vector3.Zero, PartyPosition.MT, [castingBoss]);
            coordinator.OnCombatFrame(in frame, isCombatPaused: false, isCombatStopped: false);
            Assert.True(encounterHost.IsModuleActive, $"Frame {i} should still be active before 5th slow frame.");
            Assert.False(encounterHost.IsTripped);
            Assert.Equal(i, encounterHost.ConsecutiveSlowFrames);
        }

        // 第 5 帧超时：立即触发熔断并清空模块输出，但 AutoHazardSensor 仍无缝接管并驱动玩家躲避地面圆形 AOE！
        var frame5 = CreateCombatFrame(1500L, 901u, Vector3.Zero, PartyPosition.MT, [castingBoss]);
        coordinator.OnCombatFrame(in frame5, isCombatPaused: false, isCombatStopped: false);

        Assert.True(encounterHost.IsTripped);
        Assert.False(encounterHost.IsModuleActive);
        Assert.Contains("1.0ms", encounterHost.TripReason);
        Assert.Equal(0, encounterHost.Sink.HazardCount);
        Assert.True(coordinator.LastRawHazardCount >= 1, "AutoHazardSensor must still sense the ground AoE after EncounterHost trips.");
        Assert.True(coordinator.LastSolverResult.NeedsMove, "Solver must still evade the AutoHazardSensor AoE after fallback.");

        // 3B：异常捕获熔断：单帧抛异常立即停用脚本且不向外抛崩主循环，无缝回退 AutoHazardSensor + FollowNpcOracle。
        var crashingModule = new CrashingEncounterModule();
        encounterHost.ActivateModule(crashingModule, "crash_module", territoryId: 902u, primaryDataId: 501u);

        var frameCrash = CreateCombatFrame(2000L, 902u, Vector3.Zero, PartyPosition.MT, [castingBoss]);
        coordinator.OnCombatFrame(in frameCrash, isCombatPaused: false, isCombatStopped: false);

        Assert.True(encounterHost.IsTripped);
        Assert.False(encounterHost.IsModuleActive);
        Assert.Contains("InvalidOperationException", encounterHost.TripReason);
        Assert.True(coordinator.LastRawHazardCount >= 1);
        Assert.True(coordinator.LastSolverResult.NeedsMove);
    }

    // ─────────────────────────── 测试 4：TrustPackLoader 索引解析 + 可回收 ALC 零锁文件 + 热覆写 ───────────────────────────

    [Fact]
    public void TrustPackLoaderParsesIndexLoadsCollectibleAlcWithZeroFileLockUnloadsCleanlyAndPrefersUserOverride()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ae4_trust_pack_test_" + Guid.NewGuid().ToString("N"));
        var packsDir = Path.Combine(tempRoot, "TrustPacks");
        var userScriptsDir = Path.Combine(tempRoot, "UserScripts");
        var cacheDir = Path.Combine(tempRoot, "Cache");
        Directory.CreateDirectory(packsDir);
        Directory.CreateDirectory(userScriptsDir);
        Directory.CreateDirectory(cacheDir);

        try
        {
            // 1. 动态编译真实测试剧本包 DLL 到磁盘并生成 pack-index.json。
            const string packSource = """
                using System.Numerics;
                using AEAssist4.Trust.EncounterSdk;
                using AEAssist4.Trust.EncounterSdk.Flow;
                using AEAssist4.Trust.EncounterSdk.Packs;

                namespace DynamicTestPack;

                [EncounterModule("dyn_pack_boss", 777u, 8888u, Category = TrustEncounterCategory.DungeonBoss)]
                public sealed class DynamicPackBossModule : EncounterModule
                {
                    public DynamicPackBossModule()
                        : base(SdkArenaBounds.Circle(new Vector2(10f, 10f), 18f))
                    {
                    }
                }

                [DungeonFlow(777u, "dyn_pack_dungeon", ContentFinderConditionId = 7770u, MinLevel = 15)]
                public sealed class DynamicPackFlowModule : DungeonFlowModule
                {
                    public override void Configure(IDungeonFlowBuilder flow)
                    {
                        flow.AddPull("p1", new Vector3(5f, 0f, 0f))
                            .AddBoss<DynamicPackBossModule>("b1", 8888u, SdkArenaBounds.Circle(new Vector2(10f, 10f), 18f), new Vector3(10f, 0f, 10f));
                    }
                }
                """;

            var dllPath = Path.Combine(packsDir, "DynamicTestPack.dll");
            var dllBytes = CompilePackAssemblyBytes("DynamicTestPack", packSource);
            File.WriteAllBytes(dllPath, dllBytes);

            var index = new TrustPackIndex
            {
                SchemaVersion = 1,
                GeneratedAtUtc = "2026-12-22T00:00:00Z",
                Packs =
                [
                    new TrustPackEntry
                    {
                        PackId = "test-runtime-pack",
                        AssemblyName = "DynamicTestPack.dll",
                        Version = "1.0.0",
                        ContentCategory = "Dungeon",
                        Sha256 = Convert.ToHexStringLower(SHA256.HashData(dllBytes)),
                        Encounters =
                        [
                            new TrustEncounterIndexEntry
                            {
                                ModuleKey = "dyn_pack_boss",
                                TypeFullName = "DynamicTestPack.DynamicPackBossModule",
                                TerritoryId = 777u,
                                PrimaryDataId = 8888u,
                                Category = TrustEncounterCategory.DungeonBoss
                            }
                        ],
                        Flows =
                        [
                            new TrustFlowIndexEntry
                            {
                                DutyKey = "dyn_pack_dungeon",
                                TypeFullName = "DynamicTestPack.DynamicPackFlowModule",
                                TerritoryId = 777u,
                                ContentFinderConditionId = 7770u,
                                MinLevel = 15,
                                MaxLevel = 100
                            }
                        ]
                    }
                ]
            };
            File.WriteAllText(Path.Combine(packsDir, "pack-index.json"), index.ToDeterministicJson(), Encoding.UTF8);

            // 2. 启动期仅解析索引，不加载任何 Pack DLL。
            using var loader = new TrustPackLoader(packsDir, userScriptsDir, cacheDir);
            Assert.Equal(1, loader.IndexedPackCount);
            Assert.Equal(1, loader.IndexedEncounterCount);
            Assert.Equal(1, loader.IndexedFlowCount);
            Assert.Null(loader.LoadedPackId);

            // 3. 在独立无内联作用域内按需加载、验证零磁盘文件锁、卸载并等待可回收 ALC 被 GC 彻底回收！
            var alcWeakRef = LoadVerifyZeroLockAndUnload(loader, dllPath);
            Assert.NotNull(alcWeakRef);

            for (var attempt = 0; attempt < 12 && alcWeakRef!.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Assert.False(alcWeakRef!.IsAlive, "TrustPackLoadContext must be collectible and fully unloaded after UnloadActivePack().");

            // 4. 用户热覆写目录（Config/Trust/Scripts/*.cs）优先覆盖内置 Pack。
            const string overrideSource = """
                using System.Numerics;
                using AEAssist4.Trust.EncounterSdk;
                using AEAssist4.Trust.EncounterSdk.Packs;

                namespace UserOverridePack;

                [EncounterModule("dyn_pack_boss", 777u, 8888u, Category = TrustEncounterCategory.DungeonBoss)]
                public sealed class UserOverrideBossModule : EncounterModule
                {
                    public UserOverrideBossModule()
                        : base(SdkArenaBounds.Circle(new Vector2(99f, 99f), 25f))
                    {
                    }
                }
                """;
            File.WriteAllText(Path.Combine(userScriptsDir, "CustomOverride.cs"), overrideSource, Encoding.UTF8);

            Assert.True(loader.TryCreateEncounter(777u, 8888u, out var overridden, out var overriddenKey));
            Assert.NotNull(overridden);
            Assert.Equal("dyn_pack_boss", overriddenKey);
            Assert.Equal(new Vector2(99f, 99f), overridden!.DefaultBounds.CenterXZ);
            Assert.Equal(25f, overridden.DefaultBounds.HalfWidthOrRadius);
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? LoadVerifyZeroLockAndUnload(TrustPackLoader loader, string dllPath)
    {
        Assert.True(loader.TryCreateEncounter(777u, 8888u, out var enc, out var encKey));
        Assert.NotNull(enc);
        Assert.Equal("dyn_pack_boss", encKey);
        Assert.Equal(new Vector2(10f, 10f), enc!.DefaultBounds.CenterXZ);
        Assert.Equal("test-runtime-pack", loader.LoadedPackId);

        Assert.True(loader.TryCreateFlow(777u, out var flow, out var dutyKey));
        Assert.NotNull(flow);
        Assert.Equal("dyn_pack_dungeon", dutyKey);
        Assert.Equal(2, flow!.GetGraph().NodeCount);

        // 零磁盘文件锁验证：DLL 尚在 ALC 中活跃执行，磁盘文件可直接删除不报 IOException！
        File.Delete(dllPath);
        Assert.False(File.Exists(dllPath));

        var weakRef = loader.CreateActivePackWeakReference();
        enc = null;
        flow = null;
        loader.UnloadActivePack();
        Assert.Null(loader.LoadedPackId);
        return weakRef;
    }

    // ─────────────────────────── 测试辅助类型与工厂 ───────────────────────────

    private sealed class P1TransientComponent : EncounterComponent
    {
        public P1TransientComponent(EncounterModule module)
            : base(module)
        {
        }
    }

    private sealed class P3CalamityTrioComponent : EncounterComponent
    {
        private readonly PersistedSpatialMarker[] _sortedScratch = new PersistedSpatialMarker[3];

        public P3CalamityTrioComponent(EncounterModule module)
            : base(module)
        {
        }

        public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
        {
            var count = Module.Blackboard.GetSpatialsByTag(SyntheticUcobModule.NeurolinkTag, _sortedScratch);
            if (count < 3)
                return;

            var bahamutPos = world.HasPrimaryBoss ? world.PrimaryBoss.PosXZ : new Vector2(0f, -14f);
            var refNorth = bahamutPos.LengthSquared() > 1e-4f ? Vector2.Normalize(bahamutPos) : new Vector2(0f, -1f);
            EncounterBlackboard.SortClockwiseAround(Vector2.Zero, refNorth, _sortedScratch.AsSpan(0, count));

            // 顺时针分配：0 = OT (ST), 1 = Party (D1), 2 = MT。
            var slotBuf = default(SdkSlotBuffer8);
            slotBuf[0] = new SdkSlotCandidate
            {
                SlotIndex = 0,
                AnchorXZ = _sortedScratch[0].PosXZ,
                CoreRadiusYalms = 1.5f,
                PreferredPosition = PartyPosition.ST,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true
            };
            slotBuf[1] = new SdkSlotCandidate
            {
                SlotIndex = 1,
                AnchorXZ = _sortedScratch[1].PosXZ,
                CoreRadiusYalms = 1.5f,
                PreferredPosition = PartyPosition.D1,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true
            };
            slotBuf[2] = new SdkSlotCandidate
            {
                SlotIndex = 2,
                AnchorXZ = _sortedScratch[2].PosXZ,
                CoreRadiusYalms = 1.5f,
                PreferredPosition = PartyPosition.MT,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true
            };

            sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
            {
                RuleId = 9901u,
                StageIndex = 0,
                Mode = SdkSlotAssignmentMode.PriorityQueue,
                SlotCount = 3,
                Slots = slotBuf,
                ResolveAtSec = world.NowSec + 5.0f,
                AllowedPartyMask = PartyBitMask.All8
            });

            var assignedIdx = world.Player.PartyPosition switch
            {
                PartyPosition.ST => 0,
                PartyPosition.MT => 2,
                _ => 1
            };
            var assignedPos = _sortedScratch[assignedIdx].PosXZ;

            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = assignedPos,
                RadiusYalms = 1.5f,
                Weight = 16.0f,
                StartSec = world.NowSec,
                EndSec = world.NowSec + 5.0f,
                DeadbandYalms = 0.25f,
                IsMandatory = true
            });
        }
    }

    private sealed class SyntheticUcobModule : EncounterModule
    {
        public const string NeurolinkTag = "neurolink";
        private static readonly string[] NeurolinkLabels = ["NL-1", "NL-2", "NL-3"];

        private readonly PersistentObjectTracker _neurolinkTracker;
        private readonly P1TransientComponent _p1Transient;
        private readonly P3CalamityTrioComponent _p3Calamity;

        public SyntheticUcobModule()
            : base(SdkArenaBounds.Circle(Vector2.Zero, 21f))
        {
            _neurolinkTracker = new PersistentObjectTracker(
                this,
                NeurolinkDataId,
                NeurolinkTag,
                exposeToRadar: true,
                customRadarLabels: NeurolinkLabels,
                removeOnDestroy: false);
            _p1Transient = new P1TransientComponent(this);
            _p3Calamity = new P3CalamityTrioComponent(this);
        }

        protected override void OnInitializeComponents()
        {
            ActivateComponent(_neurolinkTracker);
        }

        protected override EncounterStateMachine BuildStateMachine()
        {
            var builder = new EncounterStateMachineBuilder();
            builder
                .Phase("P1_Twintania", p =>
                {
                    p.CastStart(0x100u, P1PhaseCastId, 60f, "p1_twintania")
                        .OnEnter(m => ((SyntheticUcobModule)m).ActivateComponent(((SyntheticUcobModule)m)._p1Transient));
                })
                .Phase("P2_Nael", p =>
                {
                    p.CastStart(0x200u, P2PhaseCastId, 60f, "p2_nael");
                })
                .Phase("P3_Bahamut", p =>
                {
                    p.State(0x300u, "calamity_trio", 60f)
                        .Terminal()
                        .OnEnter(m => ((SyntheticUcobModule)m).ActivateComponent(((SyntheticUcobModule)m)._p3Calamity));
                });
            return builder.Build();
        }
    }

    private sealed class SastashaCoralFluentFlowModule : DungeonFlowModule
    {
        public const uint CoralClueDataId = 2000501u;

        public override void Configure(IDungeonFlowBuilder flow)
        {
            flow.AddPull("pull_1", new Vector3(20f, 0f, 0f), PullPolicy.NpcTankLead, maxNpcHealerDistanceYalms: 18f, dragAggroToNpcTank: true)
                .AddDynamicInteract("coral_puzzle", "coral_target_data_id", inCombatAllowed: false, requiresYesNo: true, maxInteractDistanceYalms: 4f)
                .AddBranchGate("shortcut_gate", "coral_shortcut", static (in _, bb) => bb.GetFlag("shortcut_open"), "shortcut_node", "long_pull_node")
                .AddTransition("shortcut_node", TransitionKind.Shortcut, new Vector3(40f, 0f, 0f), interactDataId: 2000900u, expectedTargetPos: new Vector3(70f, 0f, 0f))
                .AddPull("long_pull_node", new Vector3(55f, 0f, 0f))
                .AddBoss("boss_1", "sastasha_boss1", primaryDataId: 1200u, SdkArenaBounds.Circle(new Vector2(80f, 0f), 16f), new Vector3(80f, 0f, 0f), waitForNpcParty: false, followNpcOracleWeight: 0.7f)
                .Link("shortcut_node", "boss_1")
                .Link("long_pull_node", "boss_1");
        }

        public override void OnFrame(
            in DungeonFlowWorldView world,
            DungeonFlowBlackboard blackboard,
            IDungeonFlowCommandSink commands)
        {
            if (world.TryFindNearestActorByDataId(CoralClueDataId, out var clue) && clue.EventState == 2)
            {
                blackboard.SetInt64("coral_target_data_id", 2000602L);
                blackboard.SetFlag("shortcut_open", true);
            }
        }
    }

    private sealed class ManualComputeClock : IComputeClock
    {
        private long _us;
        public long ElapsedMicroseconds => _us;
        public void AdvanceUs(long deltaUs) => _us += deltaUs;
    }

    private sealed class SlowEncounterModule : EncounterModule
    {
        private readonly ManualComputeClock _clock;
        private readonly long _advanceUs;

        public SlowEncounterModule(ManualComputeClock clock, long advanceMicrosecondsPerUpdate)
            : base(SdkArenaBounds.Circle(Vector2.Zero, 20f))
        {
            _clock = clock;
            _advanceUs = advanceMicrosecondsPerUpdate;
        }

        public override void Update(in EncounterWorldView world)
        {
            _clock.AdvanceUs(_advanceUs);
            base.Update(in world);
        }
    }

    private sealed class CrashingEncounterModule : EncounterModule
    {
        public CrashingEncounterModule()
            : base(SdkArenaBounds.Circle(Vector2.Zero, 20f))
        {
        }

        public override void Update(in EncounterWorldView world)
        {
            throw new InvalidOperationException("Simulated script bug in EncounterModule.Update.");
        }
    }

    private static EntitySnapshot CreateBossEntity(
        ulong objectId,
        uint dataId,
        Vector3 pos,
        bool isCasting,
        uint castActionId,
        Vector3? castLoc = null) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 2.5f,
            FacingRadians: 0f,
            IsMoving: false,
            IsCasting: isCasting,
            CastActionId: isCasting ? castActionId : null,
            CastRemainingMs: isCasting ? 2500L : null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 100_000u,
            MaxHp: 100_000u,
            CurrentMp: 10_000u,
            MaxMp: 10_000u,
            CurrentTargetObjectId: PlayerId)
        {
            IsBoss = true,
            ObjectKind = EntityObjectKind.BattleNpc,
            CastLocation = castLoc ?? pos,
            CastTotalMs = isCasting ? 3000L : null
        };

    private static EntitySnapshot CreateNeurolinkEntity(ulong objectId, Vector3 pos) =>
        new(
            ObjectId: objectId,
            DataId: NeurolinkDataId,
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

    private static CombatFrame CreateCombatFrame(
        long sampledAtMs,
        uint territoryId,
        Vector3 playerPos,
        PartyPosition partyPosition,
        EntitySnapshot[] entities)
    {
        var party = new[]
        {
            new PartyMemberSnapshot(
                Slot: 1,
                ObjectId: PlayerId,
                JobId: JobId.Paladin,
                Level: 70,
                CurrentHp: 50_000u,
                MaxHp: 50_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsDead: false)
            {
                Role = JobRole.Tank,
                PositionYalms = playerPos
            },
            new PartyMemberSnapshot(
                Slot: 2,
                ObjectId: OtId,
                JobId: JobId.Warrior,
                Level: 70,
                CurrentHp: 50_000u,
                MaxHp: 50_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsDead: false)
            {
                Role = JobRole.Tank,
                PositionYalms = new Vector3(4f, 0f, 0f)
            },
            new PartyMemberSnapshot(
                Slot: 3,
                ObjectId: HealerId,
                JobId: JobId.WhiteMage,
                Level: 70,
                CurrentHp: 40_000u,
                MaxHp: 40_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsDead: false)
            {
                Role = JobRole.Healer,
                PositionYalms = new Vector3(-4f, 0f, 4f)
            }
        };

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
                JobId: JobId.Paladin,
                Level: 70,
                PositionYalms: playerPos,
                FacingRadians: 0f,
                CurrentHp: 50_000u,
                MaxHp: 50_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsMoving: false,
                IsCasting: false,
                CastActionId: null,
                CastRemainingMs: null,
                IsDead: false,
                InCombat: true,
                CurrentTargetObjectId: BossId)
            {
                Role = JobRole.Tank,
                PartyPosition = partyPosition
            },
            CurrentTarget = new CurrentTargetSnapshot(BossId),
            Entities = entities,
            Party = party
        };
    }

    private sealed class StepClock : IClock
    {
        private long _ms;
        public long ElapsedMs => _ms;
        public long ElapsedMicroseconds => _ms * 1000L;
        public void AdvanceMs(long deltaMs) => _ms += deltaMs;
    }

    private sealed class StubActionGeometryData : IMemApiData
    {
        private readonly Dictionary<uint, ActionGeometryInfo> _geometries = new();

        public void RegisterCircle(uint actionId, byte radiusYalms) =>
            _geometries[actionId] = new ActionGeometryInfo(CastType: 7, EffectRange: radiusYalms, XAxisModifier: 0, TargetArea: true);

        public string? GetActionName(uint actionId) => $"action-{actionId}";

        public bool TryGetActionText(uint actionId, out string name, out string description, out string macro)
        {
            name = $"action-{actionId}";
            description = string.Empty;
            macro = string.Empty;
            return true;
        }

        public string? GetItemName(uint itemId) => $"item-{itemId}";
        public IReadOnlyList<PotionItemInfo> GetPotionItems() => [];
        public bool TryGetActionGeometry(uint actionId, out ActionGeometryInfo info) => _geometries.TryGetValue(actionId, out info);
    }

    private sealed class StubMemApiAction : IMemApiAction
    {
        public float AnimationLock => 0f;
        public uint? SkillSpeed => null;
        public uint? SpellSpeed => null;
        public uint? CriticalHit => null;
        public uint? DirectHit => null;
        public uint? Determination => null;
        public bool IsUnlocked(uint spellId) => true;
        public bool IsReady(uint spellId) => true;
        public bool IsLevelEnough(uint spellId) => true;
        public bool IsActionOffCooldown(uint spellId) => true;
        public bool IsResourceSufficient(uint spellId) => true;
        public float GetGCDDurationMs() => 2500f;
        public float GetRemainingGCDMs() => 0f;
        public float GetCooldownMs(uint spellId) => 0f;
        public float GetNextChargeMs(uint spellId) => 0f;
        public TimeSpan GetRecastTime(uint spellId) => TimeSpan.Zero;
        public uint CurrentCharges(uint spellId) => 1;
        public int MaxCharges(uint spellId) => 1;
        public uint CheckActionChange(uint spellId) => spellId;
        public ActionRangeCheck CheckActionRange(uint spellId, ResolvedActionTarget frozenTarget) => ActionRangeCheck.Ok;
        public float GetActionRange(uint spellId) => 25f;
        public ushort? RecastGroup(uint spellId) => null;
        public uint CurrentCastingActionId() => 0;
        public long GetCastTimeMs(uint spellId) => 0;
        public ItemStateRead ReadItemState(uint itemId) => new(false, false, 0f, 0f);
        public ActionSequenceRead ReadActionSequence() => ActionSequenceRead.Unavailable;
        public ActionUseResult TryUseAction(uint actionId, NativeActionKind actionKind, ResolvedActionTarget target) => ActionUseResult.Success;
    }

    private static byte[] CompilePackAssemblyBytes(string assemblyName, string sourceText)
    {
        var refs = new List<MetadataReference>();
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (!string.IsNullOrEmpty(tpa))
        {
            foreach (var p in tpa.Split(Path.PathSeparator))
            {
                if (!string.IsNullOrEmpty(p) && File.Exists(p))
                    refs.Add(MetadataReference.CreateFromFile(p));
            }
        }

        refs.Add(MetadataReference.CreateFromFile(typeof(EncounterModule).Assembly.Location));
        refs.Add(MetadataReference.CreateFromFile(typeof(CombatFrame).Assembly.Location));

        var tree = CSharpSyntaxTree.ParseText(sourceText, new CSharpParseOptions(LanguageVersion.Latest));
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary).WithOptimizationLevel(OptimizationLevel.Release));

        using var ms = new MemoryStream();
        var emit = compilation.Emit(ms);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));
        return ms.ToArray();
    }
}
