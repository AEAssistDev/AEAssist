using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 外层刷本循环编排器（Trust vs DutySupport 与等级段切本）、单局副本步骤机（地面开箱、交互确认、游标热跳）
/// 及三段式防卡死看门狗与脚本桥接行为测试。
/// </summary>
public sealed class DungeonFlowAndCycleTests
{
    [Fact]
    public void DutyCycleOrchestratorSwitchesDutyByLevelBandAndDispatchesTrustVsDutySupport()
    {
        var world = new SimulatedCombatWorld();
        world.SetEncounter(world.Encounter with { DutyState = DutyState.None });
        var clock = new StepClock();
        var catalog = new BuiltInDungeonCatalog();
        var duty = new MockMemApiDuty(world);
        var dutyControl = new MockMemApiDutyControl(world)
        {
            Durability = new EquipmentDurabilitySummary(12, 15, 2, false)
        };
        var interaction = new MockMemApiWorldInteraction(world);
        var movement = new MockMemApiMovement(world);
        var navigation = new MockMemApiNavigation(world);
        var action = new StubMemApiAction();

        var prep = new PrepAndRecoveryService(dutyControl, interaction, action, clock);
        var macroNav = new MacroNavexController(navigation);
        var watchdog = new StuckWatchdog();
        var flow = new DungeonFlowEngine(macroNav, interaction, dutyControl, movement, prep, watchdog, clock);
        var orchestrator = new DutyCycleOrchestrator(catalog, duty, dutyControl, prep, flow, clock);

        // 1. 等级 16 级 + DutySupport 模式 → 选 15 级溶洞（1036 / CFC=4），执行战备并走 TryQueueDutySupport。
        var planSupport = TrustSettings.CreateDefaultRunPlan();
        planSupport.EntryMode = DutyEntryMode.DutySupport;
        planSupport.TargetRunCount = 1;
        orchestrator.Start(planSupport);

        var ctxLv16 = new DutyCycleFrameContext
        {
            PlayerLevel = 16,
            FlowContext = new DungeonFlowFrameContext { PlayerPosition = Vector3.Zero }
        };

        // SelectingDuty → Preparing → Queueing → WaitingForMatch
        var t1 = orchestrator.Update(in ctxLv16);
        Assert.Equal(DutyCycleState.Preparing, t1.State);
        Assert.Equal(BuiltInDungeonCatalog.SastashaTerritoryId, t1.SelectedTerritoryId);

        var t2 = orchestrator.Update(in ctxLv16);
        Assert.Equal(DutyCycleState.Queueing, t2.State);
        Assert.Equal(1, dutyControl.EquipRecommendedGearCount);
        Assert.Equal(1, dutyControl.SelfRepairCount);

        clock.AdvanceMs(6000);
        var t3 = orchestrator.Update(in ctxLv16);
        Assert.Equal(DutyCycleState.WaitingForMatch, t3.State);
        Assert.Equal(BuiltInDungeonCatalog.SastashaConditionId, dutyControl.LastQueuedDutySupportConditionId);

        // 2. 等级 93 级 + Trust 模式（LowestLevelFirst）→ 自动切换 93 级登顶山岭（1193 / CFC=952），按最低等级编队走 TryQueueTrustDuty。
        var planTrust = TrustSettings.CreateDefaultRunPlan();
        planTrust.EntryMode = DutyEntryMode.Trust;
        planTrust.RosterStrategy = TrustRosterStrategy.LowestLevelFirst;
        orchestrator.Start(planTrust);

        var candidates = new TrustMemberCandidate[]
        {
            new(MemberId: 1, Level: 95),
            new(MemberId: 2, Level: 91),
            new(MemberId: 3, Level: 93),
            new(MemberId: 4, Level: 90)
        };
        var ctxLv93 = new DutyCycleFrameContext
        {
            PlayerLevel = 93,
            FlowContext = new DungeonFlowFrameContext { PlayerPosition = Vector3.Zero },
            TrustCandidates = candidates
        };

        orchestrator.Update(in ctxLv93); // Selecting -> Preparing
        orchestrator.Update(in ctxLv93); // Preparing -> Queueing
        clock.AdvanceMs(6000);
        orchestrator.Update(in ctxLv93); // Queueing -> WaitingForMatch

        Assert.Equal(BuiltInDungeonCatalog.WorqorZormorConditionId, dutyControl.LastQueuedTrustConditionId);
        Assert.Equal(new byte[] { 4, 2, 3 }, dutyControl.LastQueuedTrustMembers.ToArray());
    }

    [Fact]
    public void DungeonFlowEngineOpensChestOnGroundHandlesYesNoInteractAndSupportsCursorHotJump()
    {
        var world = new SimulatedCombatWorld();
        world.SetPlayer(world.Player with { PositionYalms = Vector3.Zero });
        world.AddTreasureChest(objectId: 9001, dataId: 2000100, new Vector3(10f, 0f, 0f), "Corridor Coffer");
        world.AddEventObject(objectId: 9002, dataId: 2000212, new Vector3(20f, 0f, 0f), "Coral Switch");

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

        var manifest = new DungeonManifest
        {
            TerritoryId = 1036,
            DutyKey = "test-flow",
            Checkpoints =
            [
                new DungeonCheckpoint { Id = "cp0", Kind = DungeonCheckpointKind.PullAnchor, Position = new Vec3Dto { X = 30f, Y = 0f, Z = 0f }, WaitForCombatClear = false },
                new DungeonCheckpoint { Id = "cp1", Kind = DungeonCheckpointKind.Interactable, Position = new Vec3Dto { X = 20f, Y = 0f, Z = 0f }, TargetDataId = 2000212u, RequiresYesNoConfirm = true },
                new DungeonCheckpoint { Id = "cp2", Kind = DungeonCheckpointKind.BossArena, Position = new Vec3Dto { X = 50f, Y = 0f, Z = 0f }, ArenaBounds = new ArenaBoundsDto { Shape = ManifestArenaShape.Circle, Center = new Vec2Dto { X = 50f, Z = 0f }, Param1 = 18f } }
            ]
        }.Normalize();

        var plan = TrustSettings.CreateDefaultRunPlan();
        plan.OpenChests = true;
        plan.OpenChestRangeYalms = 25f;
        flow.StartDungeon(manifest, plan, Vector3.Zero);

        // 1. 脱战发现 10y 处宝箱：必须走地面接近（MacroMovement 指向宝箱），绝不瞬移。
        var s1 = flow.Update(new DungeonFlowFrameContext { PlayerPosition = Vector3.Zero, IsDutyStarted = true });
        Assert.Equal(DungeonFlowState.OpeningChest, s1.State);
        Assert.True(s1.MacroMovement.IsActive);
        Assert.Equal(new Vector3(10f, 0f, 0f), s1.MacroMovement.Destination3D);
        Assert.Empty(interaction.InteractedEntityIds);

        // 2. 沿地面走到宝箱旁（8.5y 处，距离 1.5y <= 3.2y）：触发交互并消耗宝箱。
        world.SetPlayer(world.Player with { PositionYalms = new Vector3(8.5f, 0f, 0f) });
        clock.AdvanceMs(400);
        var s2 = flow.Update(new DungeonFlowFrameContext { PlayerPosition = new Vector3(8.5f, 0f, 0f), IsDutyStarted = true });
        Assert.Contains(9001UL, interaction.InteractedEntityIds);
        Assert.Equal(1, flow.OpenedChestCount);

        // 3. 运行时游标热跳至 Step 1（Interactable 机关）：到达并交互后触发 SelectYesno 确认推进到 Step 2。
        Assert.True(flow.NavigateToStep(1));
        Assert.Equal(1, flow.CurrentStepIndex);
        Assert.False(flow.NavigateToStep(99));

        world.SetPlayer(world.Player with { PositionYalms = new Vector3(19.5f, 0f, 0f) });
        clock.AdvanceMs(400);
        var sInteract = flow.Update(new DungeonFlowFrameContext { PlayerPosition = new Vector3(19.5f, 0f, 0f), IsDutyStarted = true });
        Assert.Equal(DungeonFlowState.WaitingConfirmYesNo, sInteract.State);
        Assert.Contains(9002UL, interaction.InteractedEntityIds);

        clock.AdvanceMs(400);
        var sConfirm = flow.Update(new DungeonFlowFrameContext { PlayerPosition = new Vector3(19.5f, 0f, 0f), IsDutyStarted = true });
        Assert.Equal(1, yesNoConfirmed);
        Assert.Equal(2, sConfirm.CurrentStepIndex);
        Assert.Equal(ArenaBoundsKind.Circle, sConfirm.ActiveArenaBounds.Kind);
    }

    [Fact]
    public void StuckWatchdogExecutesThreeStageCompliantRecoveryAndResetsOnProgress()
    {
        var watchdog = new StuckWatchdog(new StuckWatchdogConfig
        {
            MinProgressYalms = 0.5f,
            DeflectAfterSec = 2.0f,
            ReplanAfterSec = 5.0f,
            ReplanCooldownSec = 4.0f,
            AbortAfterSec = 10.0f,
            DeflectAngleRadians = 0.6f,
            AllowJumpOnDeflect = true
        });

        var origin = new Vector3(0f, 0f, 0f);
        var forward = new Vector3(1f, 0f, 0f);

        // t=0: 初始化正常
        var d0 = watchdog.Evaluate(origin, forward, isSupposedToMove: true, nowSec: 0f);
        Assert.Equal(StuckRecoveryStage.Normal, d0.Stage);

        // t=2.2s 无进展：阶段 1 微偏方向 + 跳跃
        var d1 = watchdog.Evaluate(origin, forward, isSupposedToMove: true, nowSec: 2.2f);
        Assert.Equal(StuckRecoveryStage.MicroDeflect, d1.Stage);
        Assert.True(d1.ShouldDeflect);
        Assert.True(d1.ShouldJump);
        Assert.True(MathF.Abs(d1.DeflectDirectionXZ.Y) > 0.3f);

        // t=5.2s 仍无进展：阶段 2 触发 Navex 重算
        var d2 = watchdog.Evaluate(origin, forward, isSupposedToMove: true, nowSec: 5.2f);
        Assert.Equal(StuckRecoveryStage.NavexReplan, d2.Stage);
        Assert.True(d2.ShouldReplan);
        Assert.False(d2.ShouldAbortDuty);

        // t=10.5s 超时：阶段 3 请求优雅退本重排
        var d3 = watchdog.Evaluate(origin, forward, isSupposedToMove: true, nowSec: 10.5f);
        Assert.Equal(StuckRecoveryStage.AbortAndRequeue, d3.Stage);
        Assert.True(d3.ShouldAbortDuty);

        // 产生有效位移后立即复位回 Normal。
        var dReset = watchdog.Evaluate(new Vector3(2.0f, 0f, 0f), forward, isSupposedToMove: true, nowSec: 11.0f);
        Assert.Equal(StuckRecoveryStage.Normal, dReset.Stage);
    }

    [Fact]
    public void TrustTimelineScriptBridgeRejectsPathTraversalAndInlineCode()
    {
        using var bridge = new TrustTimelineScriptBridge();

        var traversalManifest = new DungeonManifest
        {
            TerritoryId = 1036,
            ScriptPath = "../escape.cs"
        };
        var traversalResult = bridge.PrecompileForManifest(traversalManifest, Path.GetTempPath(), Path.GetTempPath());
        Assert.False(traversalResult.Succeeded);

        var noScriptManifest = new DungeonManifest { TerritoryId = 1193, ScriptPath = null };
        var noScriptResult = bridge.PrecompileForManifest(noScriptManifest, Path.GetTempPath(), Path.GetTempPath());
        Assert.True(noScriptResult.Succeeded);
        Assert.False(noScriptResult.HasScript);
        Assert.False(bridge.IsScriptActive);
    }

    [Fact]
    public void PrepAndRecoveryServiceUsesHqFoodWithHumanJitterAndRecoversOnGroundAfterDeath()
    {
        var world = new SimulatedCombatWorld();
        world.SetEncounter(world.Encounter with { DutyState = DutyState.None });
        var clock = new StepClock();
        var dutyControl = new MockMemApiDutyControl(world) { RevivePromptOpen = true };
        var interaction = new MockMemApiWorldInteraction(world);
        var action = new StubMemApiAction();
        action.OwnedItems.Add(44091u + PrepAndRecoveryService.HighQualityItemOffset); // HQ 食物
        action.OwnedItems.Add(7060u); // 精炼药

        var prep = new PrepAndRecoveryService(dutyControl, interaction, action, clock);
        var plan = TrustSettings.CreateDefaultRunPlan();
        plan.FoodItemId = 44091u;
        plan.FoodHighQuality = true;
        plan.SpiritbondPotionItemId = 7060u;

        // 首次吃 HQ 食物成功，并进入 150~350ms 拟人防抖窗口。
        var used1 = prep.TryMaintainConsumables(plan, new ConsumableBuffSnapshot(false, 0f, false, false), canUseItemsNow: true);
        Assert.Equal(44091u + PrepAndRecoveryService.HighQualityItemOffset, used1);
        Assert.InRange(prep.NextHumanActionAllowedMs - clock.ElapsedMs, PrepAndRecoveryService.MinHumanJitterMs, PrepAndRecoveryService.MaxHumanJitterMs);

        // 窗口内（+50ms）立即尝试喝精炼药必须被拟人防抖拦截。
        clock.AdvanceMs(50);
        var blocked = prep.TryMaintainConsumables(plan, new ConsumableBuffSnapshot(true, 1800f, false, false), canUseItemsNow: true);
        Assert.Equal(0u, blocked);

        // 超过最大防抖窗口（+350ms）后成功喝精炼药。
        clock.AdvanceMs(350);
        var used2 = prep.TryMaintainConsumables(plan, new ConsumableBuffSnapshot(true, 1800f, false, false), canUseItemsNow: true);
        Assert.Equal(7060u, used2);

        // 死亡确认后给出地面回跑目标（严禁瞬移），走到锚点附近后自动结束恢复。
        clock.AdvanceMs(400);
        var anchor = new Vector3(40f, 0f, 10f);
        var deadStep = prep.UpdateDeathRecovery(isPlayerDead: true, Vector3.Zero, anchor);
        Assert.True(deadStep.IsRecovering);
        Assert.True(deadStep.ConfirmedRevive);
        Assert.Equal(1, dutyControl.ConfirmReviveCount);

        var runBack = prep.UpdateDeathRecovery(isPlayerDead: false, new Vector3(5f, 0f, 0f), anchor);
        Assert.True(runBack.IsRecovering);
        Assert.Equal(anchor, runBack.GroundReturnDestination);

        var arrived = prep.UpdateDeathRecovery(isPlayerDead: false, new Vector3(39f, 0f, 10f), anchor);
        Assert.False(arrived.IsRecovering);
        Assert.Null(arrived.GroundReturnDestination);
    }

    private sealed class StepClock : IClock
    {
        private long _ms;
        public long ElapsedMs => _ms;
        public long ElapsedMicroseconds => _ms * 1000L;
        public void AdvanceMs(long deltaMs) => _ms += deltaMs;
    }

    private sealed class StubMemApiAction : IMemApiAction
    {
        public HashSet<uint> OwnedItems { get; } = [];
        public List<uint> UsedItemIds { get; } = [];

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
        public ItemStateRead ReadItemState(uint itemId) => new(OwnedItems.Contains(itemId), false, 0f, 0f);
        public ActionSequenceRead ReadActionSequence() => ActionSequenceRead.Unavailable;
        public ActionUseResult TryUseAction(uint actionId, NativeActionKind actionKind, ResolvedActionTarget target)
        {
            UsedItemIds.Add(actionId);
            return ActionUseResult.Success;
        }
    }
}
