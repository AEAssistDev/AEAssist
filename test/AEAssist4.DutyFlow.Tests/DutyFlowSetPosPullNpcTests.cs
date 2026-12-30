using System.Numerics;
using AEAssist4.DutyFlow;
using Xunit;

namespace AEAssist4.DutyFlow.Tests;

/// <summary>SetPos 直接传送模式下自动高空拉取滞后亲信 NPC 的状态机单元测试。</summary>
public sealed class DutyFlowSetPosPullNpcTests
{
    private sealed class StubFlowPort : IDutyFlowPort
    {
        public DutyFlowCapabilities Capabilities =>
            DutyFlowCapabilities.ConfirmYesNo | DutyFlowCapabilities.UseReturn | DutyFlowCapabilities.DirectTeleport;
        public bool LastCombatActive { get; private set; }
        public bool LastSuspendAutoTarget { get; private set; }

        public DutyFlowPortResult TryInteract(ulong gameObjectId, uint dataId, DutyInteractableKind kind) =>
            DutyFlowPortResult.Succeeded;

        public DutyFlowPortResult TryConfirmSelectYesNo(bool accept) => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryUseReturn() => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryConfirmRevive() => DutyFlowPortResult.Succeeded;
        public DutyFlowPortResult TryLeaveDuty(bool forced) => DutyFlowPortResult.Succeeded;

        public void SetCombatActive(bool active, bool suspendAutoTarget)
        {
            LastCombatActive = active;
            LastSuspendAutoTarget = suspendAutoTarget;
        }
    }

    private static DutyFlowContext CreateContext(
        float nowSec,
        Vector3 playerPos,
        bool enableSetPosPullNpc = true,
        bool inCombat = false,
        bool isCutscene = false,
        bool isBetweenAreas = false,
        DutyFlowRoleCategory playerRole = DutyFlowRoleCategory.Melee,
        DutyFlowActor[]? party = null,
        DutyFlowActor[]? nearby = null) => new()
    {
        NowSec = nowSec,
        TerritoryId = 1040u,
        InDuty = true,
        InCombat = inCombat,
        IsCutscene = isCutscene,
        IsBetweenAreas = isBetweenAreas,
        IsDutyStarted = true,
        PlayerRole = playerRole,
        PlayerGameObjectId = 1UL,
        PlayerPosition = playerPos,
        EnableSetPosPullNpc = enableSetPosPullNpc,
        PartyActors = party ?? [],
        NearbyActors = nearby ?? []
    };

    private static DutyFlowActor NpcMember(
        ulong id,
        Vector3 pos,
        DutyFlowRoleCategory role = DutyFlowRoleCategory.Tank,
        bool isDead = false,
        bool inCombat = false) => new()
    {
        GameObjectId = id,
        Kind = DutyFlowActorKind.PartyMember,
        Role = role,
        IsNpcBuddy = true,
        IsDead = isDead,
        InCombat = inCombat,
        HpRatio = isDead ? 0f : 1f,
        MpRatio = 1f,
        Position = pos
    };

    private static DutyFlowActor HumanMember(ulong id, Vector3 pos, DutyFlowRoleCategory role = DutyFlowRoleCategory.Tank) => new()
    {
        GameObjectId = id,
        Kind = DutyFlowActorKind.PartyMember,
        Role = role,
        IsNpcBuddy = false,
        HpRatio = 1f,
        MpRatio = 1f,
        Position = pos
    };

    private static DutyFlowDocument CreateDoc(params DutyFlowNode[] nodes) => new()
    {
        TerritoryId = 1040u,
        ContentFinderConditionId = 6u,
        DutyKey = "setpos_pull_npc_test",
        DisplayName = "SetPos Pull NPC Test",
        MinLevel = 28,
        PartySize = 4,
        Nodes = [.. nodes]
    };

    [Fact]
    public void PullAnchorTriggersHoverPullWhenNpcLagsAndDropsOnceGatheredIn3DWithoutLooping()
    {
        var port = new StubFlowPort();
        var engine = new DutyFlowEngine(port);
        var target = new Vector3(40f, 10f, 0f);
        var expectedHover = new Vector3(target.X, target.Y + DutyFlowEngine.SetPosPullNpcHeightOffsetYalms, target.Z);
        var doc = CreateDoc(new DutyFlowNode
        {
            Id = "pull_1",
            Kind = DutyFlowNodeKind.PullAnchor,
            Position = DutyFlowVector3.FromVector3(target),
            ClearRadiusYalms = 15f
        });

        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);

        var laggingNpcs = new[]
        {
            NpcMember(2UL, new Vector3(0f, 10f, 0f), DutyFlowRoleCategory.Tank),
            NpcMember(3UL, new Vector3(-2f, 10f, 0f), DutyFlowRoleCategory.Healer)
        };

        // 1. 首次准备落向 PullAnchor 时，NPC 距目标 40y > 15y：先切高空悬停拉取点并挂起自动战斗。
        var r0 = engine.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), party: laggingNpcs));
        Assert.Equal(DutyFlowState.WaitingTransition, r0.State);
        Assert.True(r0.MoveRequest.IsActive);
        Assert.Equal(expectedHover, r0.MoveRequest.TargetPosition);
        Assert.True(r0.MoveRequest.BypassNavmesh);
        Assert.False(port.LastCombatActive);
        Assert.True(port.LastSuspendAutoTarget);
        Assert.Equal(DutyFlowWaitPhase.SetPosPullNpc, engine.GetDebugSnapshot(new Vector3(0f, 10f, 0f), 0.5f).WaitPhase);

        // 2. 玩家已升空，但 NPC 仍在地面同 XZ（高度差 60y）：不得误判为已集合，继续维持高空悬停。
        var npcsDirectlyBelow = new[]
        {
            NpcMember(2UL, new Vector3(40f, 10f, 0f), DutyFlowRoleCategory.Tank),
            NpcMember(3UL, new Vector3(40f, 10f, 0f), DutyFlowRoleCategory.Healer)
        };
        var r1 = engine.Tick(CreateContext(1.0f, expectedHover, party: npcsDirectlyBelow));
        Assert.Equal(DutyFlowState.WaitingTransition, r1.State);
        Assert.True(r1.MoveRequest.IsActive);
        Assert.Equal(expectedHover, r1.MoveRequest.TargetPosition);

        // 3. 全部存活亲信 NPC 瞬移到高空点位附近：同一帧立即结束悬停并输出地面目标点。
        var npcsGatheredAtHover = new[]
        {
            NpcMember(2UL, expectedHover + new Vector3(1.5f, -1f, 0f), DutyFlowRoleCategory.Tank),
            NpcMember(3UL, expectedHover + new Vector3(-2f, 0.5f, 1f), DutyFlowRoleCategory.Healer)
        };
        var r2 = engine.Tick(CreateContext(2.0f, expectedHover, party: npcsGatheredAtHover));
        Assert.Equal(DutyFlowState.RunningNode, r2.State);
        Assert.True(r2.MoveRequest.IsActive);
        Assert.Equal(target, r2.MoveRequest.TargetPosition);
        Assert.True(port.LastCombatActive);
        Assert.False(port.LastSuspendAutoTarget);

        // 4. 玩家刚落回地面而 NPC 还在半空尚未落下时，不得重复拉回高空造成死循环。
        var r3 = engine.Tick(CreateContext(2.25f, target + new Vector3(5f, 0f, 0f), party: npcsGatheredAtHover));
        Assert.Equal(DutyFlowState.RunningNode, r3.State);
        Assert.True(r3.MoveRequest.IsActive);
        Assert.Equal(target, r3.MoveRequest.TargetPosition);
    }

    [Fact]
    public void HoverPullPausesTimerDuringCutsceneAndFallsBackCleanlyOnTimeout()
    {
        var port = new StubFlowPort();
        var engine = new DutyFlowEngine(port);
        var target = new Vector3(45f, 5f, 0f);
        var expectedHover = new Vector3(target.X, target.Y + DutyFlowEngine.SetPosPullNpcHeightOffsetYalms, target.Z);
        var doc = CreateDoc(new DutyFlowNode
        {
            Id = "pull_timeout",
            Kind = DutyFlowNodeKind.PullAnchor,
            Position = DutyFlowVector3.FromVector3(target)
        });

        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Ranged, new Vector3(0f, 5f, 0f), nowSec: 0f).IsValid);
        var farNpc = new[] { NpcMember(2UL, new Vector3(0f, 5f, 0f)) };

        var r0 = engine.Tick(CreateContext(0f, new Vector3(0f, 5f, 0f), party: farNpc));
        Assert.Equal(expectedHover, r0.MoveRequest.TargetPosition);

        // 过场期间暂停计时且不输出移动请求。
        var rCut1 = engine.Tick(CreateContext(2f, expectedHover, isCutscene: true, party: farNpc));
        Assert.Equal(DutyFlowState.WaitingTransition, rCut1.State);
        Assert.False(rCut1.MoveRequest.IsActive);

        var rCut2 = engine.Tick(CreateContext(7f, expectedHover, isCutscene: true, party: farNpc));
        Assert.Equal(DutyFlowState.WaitingTransition, rCut2.State);
        Assert.False(rCut2.MoveRequest.IsActive);

        // 过场持续 5s 被扣除后，t=12s 仅流逝 7s < 10s 超时，仍维持高空悬停。
        var rStillHover = engine.Tick(CreateContext(12f, expectedHover, party: farNpc));
        Assert.Equal(DutyFlowState.WaitingTransition, rStillHover.State);
        Assert.Equal(expectedHover, rStillHover.MoveRequest.TargetPosition);

        // 累计等待满 10s 后，超时放行至地面目标点而不进入 Failed。
        var rTimeout = engine.Tick(CreateContext(15.1f, expectedHover, party: farNpc));
        Assert.Equal(DutyFlowState.RunningNode, rTimeout.State);
        Assert.Equal(DutyFlowFailureReason.None, rTimeout.FailureReason);
        Assert.True(rTimeout.MoveRequest.IsActive);
        Assert.Equal(target, rTimeout.MoveRequest.TargetPosition);
    }

    [Fact]
    public void HoverPullAbortsImmediatelyWhenPartyEntersCombat()
    {
        var port = new StubFlowPort();
        var engine = new DutyFlowEngine(port);
        var target = new Vector3(40f, 10f, 0f);
        var expectedHover = new Vector3(target.X, target.Y + DutyFlowEngine.SetPosPullNpcHeightOffsetYalms, target.Z);
        var doc = CreateDoc(new DutyFlowNode
        {
            Id = "pull_combat_abort",
            Kind = DutyFlowNodeKind.PullAnchor,
            Position = DutyFlowVector3.FromVector3(target)
        });

        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var farNpc = new[] { NpcMember(2UL, new Vector3(0f, 10f, 0f)) };

        var r0 = engine.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), party: farNpc));
        Assert.Equal(expectedHover, r0.MoveRequest.TargetPosition);

        // 悬停期间若进入战斗，必须立刻退出高空悬停并交还战斗保持。
        var rCombat = engine.Tick(CreateContext(1f, expectedHover, inCombat: true, party: farNpc));
        Assert.Equal(DutyFlowState.CombatHold, rCombat.State);
        Assert.False(rCombat.MoveRequest.IsActive);
        Assert.True(port.LastCombatActive);
        Assert.False(port.LastSuspendAutoTarget);
    }

    [Fact]
    public void HoverPullDoesNotTriggerWhenDisabledOrWithoutNpcBuddies()
    {
        var target = new Vector3(40f, 10f, 0f);
        var doc = CreateDoc(new DutyFlowNode
        {
            Id = "pull_disabled",
            Kind = DutyFlowNodeKind.PullAnchor,
            Position = DutyFlowVector3.FromVector3(target)
        });

        // 1. EnableSetPosPullNpc = false（含 Navex 模式或手动关闭）时直奔地面目标点。
        var portDisabled = new StubFlowPort();
        var engineDisabled = new DutyFlowEngine(portDisabled);
        Assert.True(engineDisabled.Start(doc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var farNpc = new[] { NpcMember(2UL, new Vector3(0f, 10f, 0f)) };
        var rDisabled = engineDisabled.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), enableSetPosPullNpc: false, party: farNpc));
        Assert.Equal(DutyFlowState.RunningNode, rDisabled.State);
        Assert.Equal(target, rDisabled.MoveRequest.TargetPosition);

        // 2. 全队均为真人队友（IsNpcBuddy = false）时绝不触发高空拉取。
        var portHuman = new StubFlowPort();
        var engineHuman = new DutyFlowEngine(portHuman);
        Assert.True(engineHuman.Start(doc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var farHumans = new[]
        {
            HumanMember(2UL, new Vector3(0f, 10f, 0f), DutyFlowRoleCategory.Tank),
            HumanMember(3UL, new Vector3(0f, 10f, 0f), DutyFlowRoleCategory.Healer)
        };
        var rHuman = engineHuman.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), enableSetPosPullNpc: true, party: farHumans));
        Assert.Equal(DutyFlowState.RunningNode, rHuman.State);
        Assert.Equal(target, rHuman.MoveRequest.TargetPosition);
    }

    [Fact]
    public void HoverPullIgnoresDeadNpcBuddyForGatherCompletion()
    {
        var port = new StubFlowPort();
        var engine = new DutyFlowEngine(port);
        var target = new Vector3(40f, 10f, 0f);
        var expectedHover = new Vector3(target.X, target.Y + DutyFlowEngine.SetPosPullNpcHeightOffsetYalms, target.Z);
        var doc = CreateDoc(new DutyFlowNode
        {
            Id = "pull_dead_npc",
            Kind = DutyFlowNodeKind.PullAnchor,
            Position = DutyFlowVector3.FromVector3(target)
        });

        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);

        var party = new[]
        {
            NpcMember(2UL, new Vector3(0f, 10f, 0f), DutyFlowRoleCategory.Tank, isDead: false),
            NpcMember(3UL, new Vector3(-50f, 10f, 0f), DutyFlowRoleCategory.Healer, isDead: true)
        };
        var r0 = engine.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), party: party));
        Assert.Equal(expectedHover, r0.MoveRequest.TargetPosition);

        // 存活的亲信坦克到达高空点后，倒地的亲信治疗不得阻塞集合完成。
        var gatheredAliveOnly = new[]
        {
            NpcMember(2UL, expectedHover + new Vector3(1f, 0f, 0f), DutyFlowRoleCategory.Tank, isDead: false),
            NpcMember(3UL, new Vector3(-50f, 10f, 0f), DutyFlowRoleCategory.Healer, isDead: true)
        };
        var r1 = engine.Tick(CreateContext(1.5f, expectedHover, party: gatheredAliveOnly));
        Assert.Equal(DutyFlowState.RunningNode, r1.State);
        Assert.Equal(target, r1.MoveRequest.TargetPosition);
    }

    [Fact]
    public void BossArenaPullsLaggingNpcBeforeLandingAtStagingAndEngagePositions()
    {
        var port = new StubFlowPort();
        var engine = new DutyFlowEngine(port);
        var bossPos = new Vector3(60f, 10f, 0f);
        var doc = CreateDoc(new DutyFlowNode
        {
            Id = "boss_1",
            Kind = DutyFlowNodeKind.BossArena,
            Position = DutyFlowVector3.FromVector3(bossPos),
            PrimaryBossDataId = 9001u,
            ArenaBounds = new DutyFlowArenaBounds
            {
                Shape = DutyArenaShape.Circle,
                Center = DutyFlowVector3.FromVector3(bossPos),
                Radius = 15f
            }
        });

        Assert.True(engine.Start(doc, DutyFlowRoleCategory.Tank, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var farHealer = new[] { NpcMember(3UL, new Vector3(0f, 10f, 0f), DutyFlowRoleCategory.Healer) };
        var expectedHover = new Vector3(bossPos.X, bossPos.Y + DutyFlowEngine.SetPosPullNpcHeightOffsetYalms, bossPos.Z);

        // 玩家为坦克进 Boss 房且亲信治疗滞后：先在 Boss 点位上方高空拉取，集齐后再落地开怪。
        var r0 = engine.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), playerRole: DutyFlowRoleCategory.Tank, party: farHealer));
        Assert.Equal(DutyFlowState.WaitingTransition, r0.State);
        Assert.Equal(expectedHover, r0.MoveRequest.TargetPosition);

        var gatheredHealer = new[] { NpcMember(3UL, expectedHover + new Vector3(0f, -1f, 2f), DutyFlowRoleCategory.Healer) };
        var r1 = engine.Tick(CreateContext(2f, expectedHover, playerRole: DutyFlowRoleCategory.Tank, party: gatheredHealer));
        Assert.Equal(DutyFlowState.RunningNode, r1.State);
        Assert.Equal(bossPos, r1.MoveRequest.TargetPosition);
    }

    [Fact]
    public void IntermediateWaypointUsesTransitThresholdUnlessHostilesAreNearby()
    {
        var wp = new Vector3(20f, 10f, 0f);
        var anchor = new Vector3(50f, 10f, 0f);
        var doc = CreateDoc(new DutyFlowNode
        {
            Id = "pull_wp",
            Kind = DutyFlowNodeKind.PullAnchor,
            Position = DutyFlowVector3.FromVector3(anchor),
            Waypoints = [DutyFlowVector3.FromVector3(wp)],
            ClearRadiusYalms = 15f
        });
        var npc20yBehind = new[] { NpcMember(2UL, new Vector3(0f, 10f, 0f), DutyFlowRoleCategory.Tank) };

        // 1. 中途路点附近无敌人且 NPC 距路点 20y (< 30y 过渡阈值)：不频繁升空，直接推进。
        var engineClear = new DutyFlowEngine(new StubFlowPort());
        Assert.True(engineClear.Start(doc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var rClear = engineClear.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), party: npc20yBehind));
        Assert.Equal(DutyFlowState.RunningNode, rClear.State);
        Assert.Equal(wp, rClear.MoveRequest.TargetPosition);

        // 2. 中途路点附近存在敌对小怪且 NPC 距路点 20y (> 15y 战斗阈值)：先高空拉取 NPC 再落地。
        var engineHostile = new DutyFlowEngine(new StubFlowPort());
        Assert.True(engineHostile.Start(doc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var nearbyMob = new[]
        {
            new DutyFlowActor
            {
                GameObjectId = 100UL,
                Kind = DutyFlowActorKind.Enemy,
                IsHostile = true,
                Position = wp + new Vector3(3f, 0f, 0f)
            }
        };
        var rHostile = engineHostile.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), party: npc20yBehind, nearby: nearbyMob));
        Assert.Equal(DutyFlowState.WaitingTransition, rHostile.State);
        Assert.Equal(new Vector3(wp.X, wp.Y + DutyFlowEngine.SetPosPullNpcHeightOffsetYalms, wp.Z), rHostile.MoveRequest.TargetPosition);
    }

    [Fact]
    public void SkipsAutoHoverPullWhenFlowRequiresDirectTeleportOrNodeIgnoresCombat()
    {
        var target = new Vector3(60f, 10f, 0f);
        var laggingNpc = new[] { NpcMember(2UL, new Vector3(0f, 10f, 0f), DutyFlowRoleCategory.Tank) };

        // 1. 流程显式声明 RequiresDirectTeleport（自定义 TP 轴已自行编排高空等待点）时，不重复自动升空。
        var directTpDoc = new DutyFlowDocument
        {
            TerritoryId = 1040u,
            ContentFinderConditionId = 6u,
            DutyKey = "direct_tp_flow",
            DisplayName = "Direct TP Flow",
            MinLevel = 28,
            PartySize = 4,
            RequiresDirectTeleport = true,
            Nodes =
            [
                new DutyFlowNode
                {
                    Id = "pull_tp",
                    Kind = DutyFlowNodeKind.PullAnchor,
                    Position = DutyFlowVector3.FromVector3(target),
                    ClearRadiusYalms = 15f
                }
            ]
        };
        var engineTp = new DutyFlowEngine(new StubFlowPort());
        Assert.True(engineTp.Start(directTpDoc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var rTp = engineTp.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), party: laggingNpc));
        Assert.Equal(DutyFlowState.RunningNode, rTp.State);
        Assert.Equal(target, rTp.MoveRequest.TargetPosition);

        // 2. 普通流程中显式标注 IgnoreCombat 的过路节点也不触发自动高空拉取。
        var ignoreCombatDoc = CreateDoc(new DutyFlowNode
        {
            Id = "pull_ignore_combat",
            Kind = DutyFlowNodeKind.PullAnchor,
            Position = DutyFlowVector3.FromVector3(target),
            ClearRadiusYalms = 15f,
            IgnoreCombat = true
        });
        var engineIgnore = new DutyFlowEngine(new StubFlowPort());
        Assert.True(engineIgnore.Start(ignoreCombatDoc, DutyFlowRoleCategory.Melee, new Vector3(0f, 10f, 0f), nowSec: 0f).IsValid);
        var rIgnore = engineIgnore.Tick(CreateContext(0f, new Vector3(0f, 10f, 0f), party: laggingNpc));
        Assert.Equal(DutyFlowState.RunningNode, rIgnore.State);
        Assert.Equal(target, rIgnore.MoveRequest.TargetPosition);
    }
}
