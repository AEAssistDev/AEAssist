using System.Numerics;
using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Flow;
using AEAssist4.Trust.EncounterSdk.Packs;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v3 真实编译剧本包（<c>Output/Debug/TrustPacks/*.dll</c>）集成仿真测试：
/// 1) 验证 <c>pack-index.json</c> 包含全部 14 个 Pack、103 个 <see cref="DungeonFlowModule"/> 与 >= 1360 个 <see cref="EncounterModule"/>；
/// 2) 抽样动态加载真实编译包中的 <c>D01SastashaFlow</c> / <c>D06HaukkeFlow</c> / <c>D02WorqorZormorFlow</c> / <c>D06AlexandriaFlow</c> / <c>D11MesoTerminalFlow</c>，
///    以 Tank / Healer / DPS 三职能驱动 <see cref="DungeonFlowEngine"/> 验证节点推进、非 <c>(0,0)</c> Boss 场地绑定、溶洞动态珊瑚选点与零 SetPos；
/// 3) 动态加载真实 Boss 模块（<c>D011ChopperModule</c>、<c>D021RyoqorTertehModule</c>、<c>M01SBlackCatModule</c>）装入 <see cref="TrustEncounterHost"/>，
///    验证在 <see cref="SimulatedCombatWorld"/> 中触发真实机制危险原语、稳态 0 B 堆分配以及卸载后可回收 ALC 干净回收。
/// </summary>
public sealed class TrustDungeonFlowPacksTests
{
    private const ulong PlayerId = 1001UL;
    private const ulong BossEntityId = 2001UL;

    // ─────────────────────────── 测试 1：pack-index.json 全量规模与延迟装载验证 ───────────────────────────

    [Fact]
    public void PackIndexContainsAll14Packs103DungeonFlowsAndAtLeast1360Encounters()
    {
        var packsDir = ResolveCompiledDebugPacksDir();
        Assert.True(File.Exists(Path.Combine(packsDir, "pack-index.json")), $"Missing pack-index.json in '{packsDir}'.");

        using var loader = new TrustPackLoader(packsDir);
        Assert.Equal(14, loader.IndexedPackCount);
        Assert.Equal(103, loader.IndexedFlowCount);
        Assert.True(
            loader.IndexedEncounterCount >= 1360,
            $"Expected >= 1360 indexed EncounterModules, actual={loader.IndexedEncounterCount}.");
        Assert.Null(loader.LoadedPackId);
    }

    // ─────────────────────────── 测试 2：5 大代表性副本真实 Pack Flow 三职能仿真推进 ───────────────────────────

    [Fact]
    public void CompiledDungeonFlowPacksDriveTankHealerDpsProgressionNonZeroArenasSastashaCoralAndZeroSetPos()
    {
        var packsDir = ResolveCompiledDebugPacksDir();
        using var loader = new TrustPackLoader(packsDir);

        // 1. ARR 溶洞（D01SastashaFlow，Territory 1036）：三职能矩阵 + 血字备忘录红珊瑚动态选点 + 隐藏开关 + 老一非 (0,0) 场地 + 零 SetPos
        Assert.True(loader.TryCreateFlow(1036u, out var sastashaFlow, out var sastashaKey));
        Assert.NotNull(sastashaFlow);
        Assert.Equal("d01sastasha", sastashaKey);
        VerifyFlowGraphInvariants(sastashaFlow!, expectTankWallToWall: false, minNonZeroBossArenas: 4);
        RunSastashaCoralAndThreeRolesSimulation(sastashaFlow!);

        // 2. ARR 静语庄园（D06HaukkeFlow，Territory 1040）：三职能矩阵 + 钥匙 + 老二后 Return 回大厅分支门 + 全 3 Boss 非 (0,0) 场地
        Assert.True(loader.TryCreateFlow(1040u, out var haukkeFlow, out var haukkeKey));
        Assert.NotNull(haukkeFlow);
        Assert.Equal("d06haukke", haukkeKey);
        VerifyFlowGraphInvariants(haukkeFlow!, expectTankWallToWall: false, minNonZeroBossArenas: 3);
        RunHaukkeReturnBranchSimulation(haukkeFlow!);

        // 3. DT 登顶山岭（D02WorqorZormorFlow，Territory 1193）：满级亲信主力本 WallToWall + 非 T 严守 NpcTankLead + 3 Boss 精确非 (0,0) 场地
        Assert.True(loader.TryCreateFlow(1193u, out var worqorFlow, out var worqorKey));
        Assert.NotNull(worqorFlow);
        Assert.Equal("d02worqor_zormor", worqorKey);
        VerifyFlowGraphInvariants(worqorFlow!, expectTankWallToWall: true, minNonZeroBossArenas: 3);
        RunThreeRoleProgressionSimulation(worqorFlow!, expectedFirstBossKey: "d021ryoqor_terteh", expectedFirstBossCenter: new Vector2(-108f, 119f));

        // 4. DT 亚历山大（D06AlexandriaFlow，Territory 1199）：3 Boss 精确非 (0,0) 场地 + 三职能矩阵
        Assert.True(loader.TryCreateFlow(1199u, out var alexFlow, out var alexKey));
        Assert.NotNull(alexFlow);
        Assert.Equal("d06alexandria", alexKey);
        VerifyFlowGraphInvariants(alexFlow!, expectTankWallToWall: true, minNonZeroBossArenas: 3);
        RunThreeRoleProgressionSimulation(alexFlow!, expectedFirstBossKey: "d061antivirus_x", expectedFirstBossCenter: new Vector2(852f, 823f));

        // 5. DT 终端（D11MesoTerminalFlow，Territory 1292）：Boss 1 (270,12) & Boss 2 (60,-258) 精确非 (0,0) + 三职能矩阵
        Assert.True(loader.TryCreateFlow(1292u, out var mesoFlow, out var mesoKey));
        Assert.NotNull(mesoFlow);
        Assert.Equal("d11meso_terminal", mesoKey);
        VerifyFlowGraphInvariants(mesoFlow!, expectTankWallToWall: true, minNonZeroBossArenas: 2);
        RunThreeRoleProgressionSimulation(mesoFlow!, expectedFirstBossKey: "d111chirurgeon_general", expectedFirstBossCenter: new Vector2(270f, 12f));
    }

    // ─────────────────────────── 测试 3：真实 Boss 模块触发机制原语 + 0 B 稳态分配 + ALC 干净回收 ───────────────────────────

    [Fact]
    public void CompiledBossEncounterPacksTriggerRealHazardsWithZeroSteadyStateAllocAndCleanAlcUnload()
    {
        var packsDir = ResolveCompiledDebugPacksDir();

        // 3a. ARR 溶洞老一 D011ChopperModule（Territory 1036, PrimaryDataId 411, ChargedWhisker 351u Circle 6.15y）
        var arrWeakRef = RunEncounterPackHazardZeroAllocAndUnload(
            packsDir,
            territoryId: 1036u,
            primaryDataId: 411u,
            expectedModuleKey: "d011chopper",
            expectedArenaCenter: new Vector2(79.2f, -48.3f),
            castActionId: 351u,
            bossPos: new Vector3(79.2f, 0f, -48.3f),
            playerPos: new Vector3(81.0f, 0f, -48.3f));
        AssertCollectibleAlcReclaimed(arrWeakRef, "TrustPack.ARR.Dungeons");

        // 3b. DT 登顶山岭老一 D021RyoqorTertehModule（Territory 1193, PrimaryDataId 16729, SnowBoulder 36278u Rect 50x3y）
        var dtDungeonWeakRef = RunEncounterPackHazardZeroAllocAndUnload(
            packsDir,
            territoryId: 1193u,
            primaryDataId: 16729u,
            expectedModuleKey: "d021ryoqor_terteh",
            expectedArenaCenter: new Vector2(-108f, 119f),
            castActionId: 36278u,
            bossPos: new Vector3(-108f, 0f, 114f),
            playerPos: new Vector3(-108f, 0f, 120f));
        AssertCollectibleAlcReclaimed(dtDungeonWeakRef, "TrustPack.DT.Dungeons");

        // 3c. DT 零式 M01SBlackCatModule（Territory 986, PrimaryDataId 17193, QuadrupleCrossingProtean 37951u Cone 100y）
        var dtRaidWeakRef = RunEncounterPackHazardZeroAllocAndUnload(
            packsDir,
            territoryId: 986u,
            primaryDataId: 17193u,
            expectedModuleKey: "m01sblack_cat",
            expectedArenaCenter: new Vector2(100f, 100f),
            castActionId: 37951u,
            bossPos: new Vector3(100f, 0f, 95f),
            playerPos: new Vector3(100f, 0f, 102f));
        AssertCollectibleAlcReclaimed(dtRaidWeakRef, "TrustPack.Raids.DT");
    }

    // ─────────────────────────── 辅助验证实现 ───────────────────────────

    private static void VerifyFlowGraphInvariants(
        DungeonFlowModule flowModule,
        bool expectTankWallToWall,
        int minNonZeroBossArenas)
    {
        var graph = flowModule.GetGraph();
        Assert.True(graph.NodeCount >= 2, $"Flow '{flowModule.GetType().Name}' must have >= 2 nodes.");

        // 1. 职能行为矩阵校验
        var tank = graph.GetRoleProfile(NpcRoleCategory.Tank);
        Assert.Equal(expectTankWallToWall ? PullPolicy.WallToWall : PullPolicy.SinglePack, tank.PreferredPullPolicy);
        Assert.False(tank.DragAggroToNpcTank);

        foreach (var nonTankRole in new[] { NpcRoleCategory.Healer, NpcRoleCategory.Melee, NpcRoleCategory.Ranged, NpcRoleCategory.Caster })
        {
            var profile = graph.GetRoleProfile(nonTankRole);
            Assert.Equal(PullPolicy.NpcTankLead, profile.PreferredPullPolicy);
            Assert.True(profile.DragAggroToNpcTank, $"Non-tank role {nonTankRole} must drag aggro back to NPC tank.");
        }

        // 2. 零 DataId==0 空交互点 + 非 (0,0) Boss 场地数统计
        var nonZeroBossArenas = 0;
        var nodes = graph.Nodes;
        for (var i = 0; i < nodes.Length; i++)
        {
            if (nodes[i] is InteractNode interact)
            {
                Assert.True(
                    interact.DataId != 0u || !string.IsNullOrEmpty(interact.BlackboardKey),
                    $"Flow '{flowModule.GetType().Name}' node '{interact.NodeId}' has DataId == 0 without dynamic BlackboardKey.");
            }
            else if (nodes[i] is BossNode boss)
            {
                if (boss.ArenaBounds.CenterXZ.LengthSquared() > 1e-4f)
                    nonZeroBossArenas++;
            }
        }

        Assert.True(
            nonZeroBossArenas >= minNonZeroBossArenas,
            $"Flow '{flowModule.GetType().Name}' expected >= {minNonZeroBossArenas} non-(0,0) Boss arenas, actual={nonZeroBossArenas}.");
    }

    private static void RunSastashaCoralAndThreeRolesSimulation(DungeonFlowModule sastashaFlow)
    {
        const uint bloodyMemoRedOid = 0x1E8A8Cu;
        const uint coralBlueOid = 0x1E8555u;
        const uint coralRedOid = 0x1E8556u;
        const uint coralGreenOid = 0x1E8557u;
        const uint hiddenSwitchOid = 0x1E8558u;

        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = Vector3.Zero });
        world.AddEventObject(objectId: 9201UL, dataId: coralBlueOid, new Vector3(75.8f, 32.5f, -33.7f), "Blue Coral");
        world.AddEventObject(objectId: 9202UL, dataId: coralRedOid, new Vector3(86.8f, 29.0f, -41.8f), "Red Coral");
        world.AddEventObject(objectId: 9203UL, dataId: coralGreenOid, new Vector3(66.0f, 31.5f, -55.9f), "Green Coral");
        world.AddEventObject(objectId: 9204UL, dataId: hiddenSwitchOid, new Vector3(64.485f, 32.716f, -32.406f), "Hidden Switch");

        var clock = new StepClock();
        var interaction = new MockMemApiWorldInteraction(world) { MaxInteractDistanceYalms = 4.0f };
        var yesNoCount = 0;
        var engine = CreateFlowEngine(world, clock, interaction, () =>
        {
            yesNoCount++;
            return true;
        });

        var plan = TrustSettings.CreateDefaultRunPlan();
        plan.OpenChests = false;

        // 1. Tank / Healer / DPS 三职能启动与配置检查
        engine.StartDungeonFlow(sastashaFlow, plan, Vector3.Zero, JobRole.Tank);
        Assert.Equal(NpcRoleCategory.Tank, engine.ActiveRoleProfile.Role);
        Assert.Equal(PullPolicy.SinglePack, engine.ActiveRoleProfile.PreferredPullPolicy);

        engine.StartDungeonFlow(sastashaFlow, plan, Vector3.Zero, JobRole.Healer);
        Assert.Equal(NpcRoleCategory.Healer, engine.ActiveRoleProfile.Role);
        Assert.Equal(PullPolicy.NpcTankLead, engine.ActiveRoleProfile.PreferredPullPolicy);
        Assert.True(engine.ActiveRoleProfile.DragAggroToNpcTank);

        engine.StartDungeonFlow(sastashaFlow, plan, Vector3.Zero, JobRole.MeleeDps);
        Assert.Equal(NpcRoleCategory.Melee, engine.ActiveRoleProfile.Role);
        Assert.True(engine.ActiveRoleProfile.DragAggroToNpcTank);

        var memoRed = new EncounterActor
        {
            EntityId = 9199UL,
            DataId = bloodyMemoRedOid,
            IsTargetable = true,
            PositionYalms = new Vector3(-20f, 22f, 50f)
        };
        var nearbyWithCorals = new[]
        {
            memoRed,
            new EncounterActor { EntityId = 9201UL, DataId = coralBlueOid, IsTargetable = true, PositionYalms = new Vector3(75.8f, 32.5f, -33.7f) },
            new EncounterActor { EntityId = 9202UL, DataId = coralRedOid, IsTargetable = true, PositionYalms = new Vector3(86.8f, 29.0f, -41.8f) },
            new EncounterActor { EntityId = 9203UL, DataId = coralGreenOid, IsTargetable = true, PositionYalms = new Vector3(66.0f, 31.5f, -55.9f) }
        };
        var partyAtPull1 = new[]
        {
            new EncounterActor { EntityId = 3001UL, Role = JobRole.Tank, IsNpcBuddy = true, PositionYalms = new Vector3(-24f, 22.5f, 55f) },
            new EncounterActor { EntityId = 3002UL, Role = JobRole.Healer, IsNpcBuddy = true, PositionYalms = new Vector3(-28f, 22.5f, 55f) }
        };

        // 2. 到达 pull_1 聚怪点：OnFrame 识别红色血字备忘录 -> 写入黑板 CoralRedOid，节点推进到 sastasha_touch_coral
        var pull1Pos = ((PullNode)sastashaFlow.GetGraph().EntryNode!).GatherPos;
        var outPull = engine.Update(new DungeonFlowFrameContext
        {
            TerritoryId = 1036u,
            PlayerPosition = pull1Pos,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            PartyActors = partyAtPull1,
            NearbyActors = nearbyWithCorals
        });
        Assert.Equal(coralRedOid, (uint)engine.FlowBlackboard.GetInt64("sastasha_coral_data_id"));
        Assert.Equal("sastasha_touch_coral", engine.CurrentNodeId);
        Assert.Equal(Vector3.Zero, world.Player.PositionYalms); // 零 SetPos：引擎绝不瞬移玩家坐标

        // 3. 动态珊瑚交互节点：地面导航指向红珊瑚 (86.8, 29.0, -41.8)，走近后仅交互红珊瑚 (9202UL) 并确认 YesNo
        var outMoveCoral = engine.Update(new DungeonFlowFrameContext
        {
            TerritoryId = 1036u,
            PlayerPosition = pull1Pos,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            PartyActors = partyAtPull1,
            NearbyActors = nearbyWithCorals
        });
        Assert.True(outMoveCoral.MacroMovement.IsActive);
        Assert.True(Vector3.Distance(outMoveCoral.MacroMovement.Destination3D, new Vector3(86.8f, 29.0f, -41.8f)) < 0.5f);

        var nearRedCoral = new Vector3(85.8f, 29.0f, -41.8f);
        world.SetPlayer(world.Player with { PositionYalms = nearRedCoral });
        clock.AdvanceMs(400);
        var outInteractCoral = engine.Update(new DungeonFlowFrameContext
        {
            TerritoryId = 1036u,
            PlayerPosition = nearRedCoral,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            NearbyActors = nearbyWithCorals
        });
        Assert.Equal(DungeonFlowState.WaitingConfirmYesNo, outInteractCoral.State);
        Assert.Contains(9202UL, interaction.InteractedEntityIds);
        Assert.DoesNotContain(9201UL, interaction.InteractedEntityIds);
        Assert.DoesNotContain(9203UL, interaction.InteractedEntityIds);

        clock.AdvanceMs(400);
        engine.Update(new DungeonFlowFrameContext
        {
            TerritoryId = 1036u,
            PlayerPosition = nearRedCoral,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            NearbyActors = nearbyWithCorals
        });
        Assert.Equal(1, yesNoCount);
        Assert.Equal("sastasha_hidden_switch", engine.CurrentNodeId);

        // 4. 交互隐藏开关后推进至 Boss 1 (D011Chopper)，验证非 (0,0) Rect 场地绑定 (79.2, -48.3)
        var nearSwitch = new Vector3(64.5f, 32.7f, -32.4f);
        world.SetPlayer(world.Player with { PositionYalms = nearSwitch });
        clock.AdvanceMs(400);
        engine.Update(new DungeonFlowFrameContext
        {
            TerritoryId = 1036u,
            PlayerPosition = nearSwitch,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            NearbyActors = nearbyWithCorals
        });
        Assert.Contains(9204UL, interaction.InteractedEntityIds);
        Assert.Equal("boss_1_d011chopper", engine.CurrentNodeId);
        Assert.Equal("d011chopper", engine.ActiveBossModuleKey);
        Assert.Equal(411u, engine.ActiveBossPrimaryDataId);
        Assert.Equal(ArenaBoundsKind.Rect, engine.ActiveArenaBounds.Kind);
        Assert.True(Vector2.Distance(engine.ActiveArenaBounds.Center, new Vector2(79.2f, -48.3f)) < 0.2f);
    }

    private static void RunHaukkeReturnBranchSimulation(DungeonFlowModule haukkeFlow)
    {
        var graph = haukkeFlow.GetGraph();
        var branchNode = Assert.IsType<BranchGateNode>(graph.FindNode("haukke_return_gate"));
        var returnNode = Assert.IsType<TransitionNode>(graph.FindNode("haukke_return_lobby"));
        Assert.Equal(TransitionKind.ReturnSpell, returnNode.TransitionKind);

        var blackboard = new DungeonFlowBlackboard();
        var view = new DungeonFlowWorldView
        {
            TerritoryId = 1040u,
            CurrentNodeId = "haukke_return_gate",
            Player = new EncounterActor { EntityId = PlayerId, PositionYalms = new Vector3(16f, -18.8f, 0f) }
        };

        // 尚未 Return 回大厅时：路由至 haukke_return_lobby
        Assert.Equal("haukke_return_lobby", branchNode.EvaluateNextNodeId(in view, blackboard));

        // 已 Return 回大厅（黑板标志置位）时：跳过 Return 直接推进至二楼小怪
        blackboard.SetFlag("haukke_returned_lobby", true);
        Assert.NotEqual("haukke_return_lobby", branchNode.EvaluateNextNodeId(in view, blackboard));
    }

    private static void RunThreeRoleProgressionSimulation(
        DungeonFlowModule flowModule,
        string expectedFirstBossKey,
        Vector2 expectedFirstBossCenter)
    {
        var world = new SimulatedCombatWorld();
        var clock = new StepClock();
        var interaction = new MockMemApiWorldInteraction(world);
        var engine = CreateFlowEngine(world, clock, interaction, static () => true);
        var plan = TrustSettings.CreateDefaultRunPlan();
        plan.OpenChests = false;

        // 1. Tank 职能：WallToWall 领跑
        engine.StartDungeonFlow(flowModule, plan, Vector3.Zero, JobRole.Tank);
        Assert.Equal(NpcRoleCategory.Tank, engine.ActiveRoleProfile.Role);
        Assert.Equal(PullPolicy.WallToWall, engine.ActiveRoleProfile.PreferredPullPolicy);

        // 2. Healer 职能：NpcTankLead + DragAggroToNpcTank
        engine.StartDungeonFlow(flowModule, plan, Vector3.Zero, JobRole.Healer);
        Assert.Equal(NpcRoleCategory.Healer, engine.ActiveRoleProfile.Role);
        Assert.Equal(PullPolicy.NpcTankLead, engine.ActiveRoleProfile.PreferredPullPolicy);
        Assert.True(engine.ActiveRoleProfile.DragAggroToNpcTank);

        // 3. DPS 职能：验证引怪拖回给 NPC 坦克 + 推进至首个 BossNode 并绑定精确非 (0,0) 场地
        engine.StartDungeonFlow(flowModule, plan, Vector3.Zero, JobRole.MeleeDps);
        var graph = flowModule.GetGraph();
        var firstPull = Assert.IsType<PullNode>(graph.EntryNode);

        var npcTankPos = firstPull.GatherPos + new Vector3(8f, 0f, 0f);
        var aggroOut = engine.Update(new DungeonFlowFrameContext
        {
            PlayerPosition = firstPull.GatherPos,
            PlayerEntityId = PlayerId,
            PlayerRole = JobRole.MeleeDps,
            IsDutyStarted = true,
            InCombat = true,
            PartyActors = new[]
            {
                new EncounterActor { EntityId = 3001UL, Role = JobRole.Tank, IsNpcBuddy = true, PositionYalms = npcTankPos },
                new EncounterActor { EntityId = 3002UL, Role = JobRole.Healer, IsNpcBuddy = true, PositionYalms = firstPull.GatherPos }
            },
            NearbyActors = new[]
            {
                new EncounterActor
                {
                    EntityId = 4001UL,
                    DataId = 500u,
                    IsHostile = true,
                    IsTargetable = true,
                    TargetId = PlayerId,
                    PositionYalms = firstPull.GatherPos + new Vector3(1f, 0f, 1f)
                }
            }
        });
        Assert.Equal(DungeonFlowState.EngagingCombat, aggroOut.State);
        Assert.True(aggroOut.MacroMovement.IsActive);
        Assert.Equal(npcTankPos, aggroOut.MacroMovement.Destination3D);

        // 逐个清完首个 Boss 前的 PullNode，推进至 BossNode
        var safetyGuard = 0;
        while (engine.CurrentNodeId is not null &&
               graph.FindNode(engine.CurrentNodeId) is PullNode curPull &&
               safetyGuard++ < 10)
        {
            engine.Update(new DungeonFlowFrameContext
            {
                PlayerPosition = curPull.GatherPos,
                PlayerEntityId = PlayerId,
                PlayerRole = JobRole.MeleeDps,
                IsDutyStarted = true,
                InCombat = false,
                PartyActors = new[]
                {
                    new EncounterActor { EntityId = 3001UL, Role = JobRole.Tank, IsNpcBuddy = true, PositionYalms = curPull.GatherPos },
                    new EncounterActor { EntityId = 3002UL, Role = JobRole.Healer, IsNpcBuddy = true, PositionYalms = curPull.GatherPos }
                }
            });
        }

        Assert.Equal(expectedFirstBossKey, engine.ActiveBossModuleKey);
        Assert.True(
            Vector2.Distance(engine.ActiveArenaBounds.Center, expectedFirstBossCenter) < 0.5f,
            $"Expected first boss arena center {expectedFirstBossCenter}, actual={engine.ActiveArenaBounds.Center}.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? RunEncounterPackHazardZeroAllocAndUnload(
        string packsDir,
        uint territoryId,
        uint primaryDataId,
        string expectedModuleKey,
        Vector2 expectedArenaCenter,
        uint castActionId,
        Vector3 bossPos,
        Vector3 playerPos)
    {
        using var packLoader = new TrustPackLoader(packsDir);
        using var encounterHost = new TrustEncounterHost(packLoader);

        var config = new Configuration();
        config.Trust.Enabled = true;
        config.Trust.AsyncSolverEnabled = false;
        config.Trust.Coop.ForceHumanPartyMode = true;

        var coordinator = new TrustCombatCoordinator(
            config,
            new TrustWorldHintsChannel(),
            new AutoHazardSensor(new EmptyActionGeometryData()),
            new AllyKinematicsTracker(),
            new CooperativeHazardResolver(),
            new HybridAvoidanceSolver(),
            new BuiltInDungeonCatalog(),
            new RollingWalkablePatch(),
            new RadarSnapshotDoubleBuffer(),
            encounterHost: encounterHost);

        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with
        {
            ObjectId = PlayerId,
            PositionYalms = playerPos
        });

        var idleBoss = CreateBossEntity(
            BossEntityId,
            primaryDataId,
            bossPos,
            facingRad: 0f,
            isCasting: false,
            castActionId: 0u,
            castLoc: bossPos);

        // 1. 首帧入战自动从真实编译 Pack DLL 按需加载并激活对应 Boss EncounterModule
        var frame1 = BuildCombatFrame(1000L, territoryId, playerPos, [idleBoss]);
        coordinator.OnCombatFrame(in frame1, isCombatPaused: false, isCombatStopped: false);

        Assert.True(encounterHost.IsModuleActive, $"Failed to activate module '{expectedModuleKey}' for territory {territoryId}.");
        Assert.Equal(expectedModuleKey, encounterHost.ActiveModuleKey);
        Assert.NotNull(encounterHost.ActiveModule);
        Assert.True(
            Vector2.Distance(encounterHost.ActiveModule!.DefaultBounds.CenterXZ, expectedArenaCenter) < 0.5f,
            $"Module '{expectedModuleKey}' expected center {expectedArenaCenter}, actual={encounterHost.ActiveModule.DefaultBounds.CenterXZ}.");

        // 2. Boss 开始读条真实机制技能（Facing = 朝向玩家方向）-> 触发真实 SDK 危险原语并驱动求解器避险！
        var dirToPlayer = new Vector2(playerPos.X - bossPos.X, playerPos.Z - bossPos.Z);
        var facingRad = dirToPlayer.LengthSquared() > 1e-4f ? MathF.Atan2(dirToPlayer.X, dirToPlayer.Y) : 0f;
        var castingBoss = CreateBossEntity(
            BossEntityId,
            primaryDataId,
            bossPos,
            facingRad: facingRad,
            isCasting: true,
            castActionId: castActionId,
            castLoc: playerPos);

        var castStartEvents = new[]
        {
            new CombatEvent(
                CombatEventKind.CastStarted,
                BossEntityId,
                castActionId,
                ObservedAtMs: 1200L,
                SourceOrdinal: 1,
                SourceSequence: 1UL,
                TargetObjectId: PlayerId)
            {
                EffectPositionYalms = playerPos
            }
        };

        var castFrame = BuildCombatFrame(1200L, territoryId, playerPos, [castingBoss], castStartEvents);
        coordinator.OnCombatFrame(in castFrame, isCombatPaused: false, isCombatStopped: false);

        Assert.True(
            encounterHost.Sink.HazardCount >= 1,
            $"Expected real Pack module '{expectedModuleKey}' cast {castActionId} to emit >= 1 hazard primitive.");
        Assert.True(
            coordinator.LastSolverResult.NeedsMove,
            $"Expected solver to evade real Pack module '{expectedModuleKey}' hazard.");

        // 3. JIT 预热后测量稳态单帧 OnCombatFrame：严格 0 B 堆分配！
        var warmFrame = BuildCombatFrame(1250L, territoryId, playerPos, [castingBoss]);
        coordinator.OnCombatFrame(in warmFrame, isCombatPaused: false, isCombatStopped: false);

        var steadyFrame = BuildCombatFrame(1300L, territoryId, playerPos, [castingBoss]);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        coordinator.OnCombatFrame(in steadyFrame, isCombatPaused: false, isCombatStopped: false);
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);

        // 4. 卸载模块并释放 Pack ALC，返回弱引用交由外层验证 GC 干净回收
        var weakRef = packLoader.CreateActivePackWeakReference();
        Assert.NotNull(weakRef);
        encounterHost.UnloadCurrent(unloadPack: true);
        Assert.Null(packLoader.LoadedPackId);
        return weakRef;
    }

    private static void AssertCollectibleAlcReclaimed(WeakReference? weakRef, string packLabel)
    {
        Assert.NotNull(weakRef);
        for (var i = 0; i < 16 && weakRef!.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(weakRef!.IsAlive, $"Collectible ALC for '{packLabel}' was not reclaimed after UnloadActivePack().");
    }

    private static DungeonFlowEngine CreateFlowEngine(
        SimulatedCombatWorld world,
        StepClock clock,
        MockMemApiWorldInteraction interaction,
        Func<bool> confirmSelectYesNo)
    {
        var dutyControl = new MockMemApiDutyControl(world);
        var movement = new MockMemApiMovement(world);
        var navigation = new MockMemApiNavigation(world) { IsAvailable = false };
        var action = new StubMemApiAction();
        var prep = new PrepAndRecoveryService(dutyControl, interaction, action, clock);
        var macroNav = new MacroNavexController(navigation);
        var watchdog = new StuckWatchdog();
        return new DungeonFlowEngine(
            macroNav,
            interaction,
            dutyControl,
            movement,
            prep,
            watchdog,
            clock,
            confirmSelectYesNo: confirmSelectYesNo);
    }

    private static EntitySnapshot CreateBossEntity(
        ulong objectId,
        uint dataId,
        Vector3 pos,
        float facingRad,
        bool isCasting,
        uint castActionId,
        Vector3 castLoc) =>
        new(
            ObjectId: objectId,
            DataId: dataId,
            Category: CombatEntityCategory.Hostile,
            PositionYalms: pos,
            HitboxRadiusYalms: 2.0f,
            FacingRadians: facingRad,
            IsMoving: false,
            IsCasting: isCasting,
            CastActionId: isCasting ? castActionId : null,
            CastRemainingMs: isCasting ? 2500L : null,
            IsTargetable: true,
            IsHostile: true,
            IsDead: false,
            InCombat: true,
            CurrentHp: 500_000u,
            MaxHp: 500_000u,
            CurrentMp: 10_000u,
            MaxMp: 10_000u,
            CurrentTargetObjectId: PlayerId)
        {
            IsBoss = true,
            ObjectKind = EntityObjectKind.BattleNpc,
            CastLocation = castLoc,
            CastTotalMs = isCasting ? 3500L : null
        };

    private static CombatFrame BuildCombatFrame(
        long sampledAtMs,
        uint territoryId,
        Vector3 playerPos,
        EntitySnapshot[] entities,
        CombatEvent[]? events = null)
    {
        var party = new[]
        {
            new PartyMemberSnapshot(
                Slot: 1,
                ObjectId: PlayerId,
                JobId: JobId.Paladin,
                Level: 100,
                CurrentHp: 50_000u,
                MaxHp: 50_000u,
                CurrentMp: 10_000u,
                MaxMp: 10_000u,
                IsDead: false)
            {
                Role = JobRole.Tank,
                PositionYalms = playerPos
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
                IsHighEndDuty = false,
                IsPvp = false,
                TerritoryId = territoryId
            },
            Player = new PlayerSnapshot(
                ObjectId: PlayerId,
                JobId: JobId.Paladin,
                Level: 100,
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
                CurrentTargetObjectId: BossEntityId)
            {
                Role = JobRole.Tank,
                PartyPosition = PartyPosition.MT
            },
            CurrentTarget = new CurrentTargetSnapshot(BossEntityId),
            Entities = entities,
            Party = party,
            Events = events is { Length: > 0 }
                ? new CombatEventBatch(sampledAtMs - 50L, sampledAtMs, new EventLoss(EventLossKind.Complete, null), events)
                : default
        };
    }

    private static string ResolveCompiledDebugPacksDir()
    {
        var cur = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(cur))
        {
            if (File.Exists(Path.Combine(cur, "AEAssist4.sln")))
            {
                var debugDir = Path.Combine(cur, "Output", "Debug", "TrustPacks");
                if (Directory.Exists(debugDir))
                    return debugDir;
                var releaseDir = Path.Combine(cur, "Output", "Release", "TrustPacks");
                if (Directory.Exists(releaseDir))
                    return releaseDir;
            }
            cur = Path.GetDirectoryName(cur);
        }

        throw new DirectoryNotFoundException("Could not locate compiled Output/<Config>/TrustPacks directory from repository root.");
    }

    private sealed class StepClock : IClock
    {
        private long _ms = 1_000L;
        public long ElapsedMs => _ms;
        public long ElapsedMicroseconds => _ms * 1000L;
        public void AdvanceMs(long deltaMs) => _ms += deltaMs;
    }

    private sealed class EmptyActionGeometryData : IMemApiData
    {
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
        public bool TryGetActionGeometry(uint actionId, out ActionGeometryInfo info)
        {
            info = default;
            return false;
        }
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
}
