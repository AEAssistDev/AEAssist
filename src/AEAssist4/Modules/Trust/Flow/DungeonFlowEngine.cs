using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;

namespace AEAssist4.Trust;

/// <summary>单局副本流程步骤机所处状态。</summary>
public enum DungeonFlowState : byte
{
    /// <summary>未装载副本或已停止。</summary>
    Inactive = 0,

    /// <summary>等待副本正式开始（屏障解除/切图稳定）。</summary>
    WaitingForDutyStart = 1,

    /// <summary>处于过场动画中。</summary>
    WaitingCutscene = 2,

    /// <summary>正沿地面推进至当前语义检查点。</summary>
    AdvancingCheckpoint = 3,

    /// <summary>脱战沿地面前往并开启宝箱。</summary>
    OpeningChest = 4,

    /// <summary>与机关/捷径/事件 NPC 交互中。</summary>
    Interacting = 5,

    /// <summary>等待 SelectYesno 弹窗确认。</summary>
    WaitingConfirmYesNo = 6,

    /// <summary>等待小队成员靠拢汇合。</summary>
    WaitingForParty = 7,

    /// <summary>走廊小怪战斗中（协同 ACR 开怪与选敌）。</summary>
    EngagingCombat = 8,

    /// <summary>Boss 战中（启用 Boss 场地边界与微观避险）。</summary>
    InBossFight = 9,

    /// <summary>团灭/死亡后沿地面回跑恢复中。</summary>
    RecoveringFromDeath = 10,

    /// <summary>当前副本全部检查点已通关完成。</summary>
    Completed = 11,

    /// <summary>因防卡死超时或其他不可恢复原因中止，等待优雅退本。</summary>
    Aborted = 12
}

/// <summary>单局副本流程单帧输入快照（值类型，零分配）。</summary>
public readonly struct DungeonFlowFrameContext
{
    /// <summary>玩家当前世界坐标。</summary>
    public Vector3 PlayerPosition { get; init; }

    /// <summary>玩家是否处于战斗状态。</summary>
    public bool InCombat { get; init; }

    /// <summary>玩家是否死亡。</summary>
    public bool IsDead { get; init; }

    /// <summary>是否处于切图读条中。</summary>
    public bool IsBetweenAreas { get; init; }

    /// <summary>副本是否已正式开始。</summary>
    public bool IsDutyStarted { get; init; }

    /// <summary>副本是否已通关结束。</summary>
    public bool IsDutyOver { get; init; }

    /// <summary>是否处于 Boss 战。</summary>
    public bool InBossBattle { get; init; }

    /// <summary>附近是否存在尚未击杀的存活敌对目标。</summary>
    public bool HasNearbyHostiles { get; init; }

    /// <summary>小队成员距玩家的最大水平距离（用于等待队友汇合判定）。</summary>
    public float MaxPartySpreadYalms { get; init; }

    /// <summary>当前消耗品状态快照。</summary>
    public ConsumableBuffSnapshot Consumables { get; init; }
}

/// <summary>单局副本流程单帧决策输出。</summary>
public readonly record struct DungeonFlowStepOutput(
    DungeonFlowState State,
    int CurrentStepIndex,
    int TotalSteps,
    MacroMovementRequest MacroMovement,
    ArenaBounds ActiveArenaBounds,
    StuckRecoveryDecision StuckDecision,
    bool ShouldAbortDuty);

/// <summary>
/// 单局副本语义步骤机：
/// 推进 <c>PullAnchor</c> / <c>Interactable</c> / <c>BossArena</c> / <c>Shortcut</c> 检查点；
/// 处理过场跳过、等待队友/清怪、脱战地面开箱（严禁瞬移）、机关交互与 <c>SelectYesno</c> 确认、
/// 运行时游标热跳 <see cref="NavigateToStep"/>、防卡死三段自救与死亡地面恢复；
/// 并与 <see cref="ICombatRoutineService"/> 及 <see cref="ICombatFrameTargetSelector"/> 协同开怪与选敌。
/// </summary>
public sealed class DungeonFlowEngine
{
    private const float InteractApproachDistanceYalms = 3.2f;
    private const float PartyGatherThresholdYalms = 18.0f;
    private const float PartyWaitTimeoutSec = 12.0f;
    private const float SprintRequestDistanceYalms = 18.0f;
    private const int MaxInteractAttemptsPerTarget = 5;

    private readonly MacroNavexController _macroNav;
    private readonly IMemApiWorldInteraction _worldInteraction;
    private readonly IMemApiDutyControl _dutyControl;
    private readonly IMemApiMovement _movement;
    private readonly PrepAndRecoveryService _prepAndRecovery;
    private readonly StuckWatchdog _watchdog;
    private readonly IClock _clock;
    private readonly ICombatRoutineService? _combatRoutine;
    private readonly ICombatFrameTargetSelector? _targetSelector;
    private readonly Func<bool>? _confirmSelectYesNo;

    private readonly WorldInteractableSnapshot[] _interactableScratch = new WorldInteractableSnapshot[32];
    private readonly HashSet<ulong> _completedChestEntityIds = [];
    private readonly Dictionary<ulong, int> _interactAttemptCounts = [];

    private DungeonManifest? _manifest;
    private DutyRunPlan _plan = TrustSettings.CreateDefaultRunPlan();
    private DungeonFlowState _state = DungeonFlowState.Inactive;
    private int _currentStepIndex;
    private ulong _activeChestEntityId;
    private Vector3 _activeChestPos;
    private bool _awaitingYesNoConfirm;
    private int _currentInteractAttempts;
    private float _partyWaitStartSec = float.NegativeInfinity;
    private bool _arrivedAtCurrentCheckpoint;
    private Vector3? _lastReachedAnchorPos;

    /// <summary>构造单局副本流程步骤机。</summary>
    public DungeonFlowEngine(
        MacroNavexController macroNav,
        IMemApiWorldInteraction worldInteraction,
        IMemApiDutyControl dutyControl,
        IMemApiMovement movement,
        PrepAndRecoveryService prepAndRecovery,
        StuckWatchdog watchdog,
        IClock clock,
        ICombatRoutineService? combatRoutine = null,
        ICombatFrameTargetSelector? targetSelector = null,
        Func<bool>? confirmSelectYesNo = null)
    {
        _macroNav = macroNav ?? throw new ArgumentNullException(nameof(macroNav));
        _worldInteraction = worldInteraction ?? throw new ArgumentNullException(nameof(worldInteraction));
        _dutyControl = dutyControl ?? throw new ArgumentNullException(nameof(dutyControl));
        _movement = movement ?? throw new ArgumentNullException(nameof(movement));
        _prepAndRecovery = prepAndRecovery ?? throw new ArgumentNullException(nameof(prepAndRecovery));
        _watchdog = watchdog ?? throw new ArgumentNullException(nameof(watchdog));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _combatRoutine = combatRoutine;
        _targetSelector = targetSelector;
        _confirmSelectYesNo = confirmSelectYesNo;
    }

    /// <summary>当前装载的副本拓扑清单。</summary>
    public DungeonManifest? ActiveManifest => _manifest;

    /// <summary>当前流程状态。</summary>
    public DungeonFlowState State => _state;

    /// <summary>当前检查点游标下标（0 基）。</summary>
    public int CurrentStepIndex => _currentStepIndex;

    /// <summary>当前副本检查点总数。</summary>
    public int TotalSteps => _manifest?.Checkpoints.Count ?? 0;

    /// <summary>当前已记录开启完成的宝箱实体数。</summary>
    public int OpenedChestCount => _completedChestEntityIds.Count;

    /// <summary>当前生效的 Boss 场地边界（非 Boss 检查点返回 <see cref="ArenaBounds.CreateUnbounded"/>）。</summary>
    public ArenaBounds ActiveArenaBounds
    {
        get
        {
            if (_manifest is null || _currentStepIndex < 0 || _currentStepIndex >= _manifest.Checkpoints.Count)
                return ArenaBounds.CreateUnbounded();

            var cp = _manifest.Checkpoints[_currentStepIndex];
            return cp.Kind == DungeonCheckpointKind.BossArena && cp.ArenaBounds is not null
                ? cp.ArenaBounds.ToArenaBounds()
                : ArenaBounds.CreateUnbounded();
        }
    }

    /// <summary>装载一份副本拓扑清单与用户刷本方案，启动单局副本流程。</summary>
    public void StartDungeon(DungeonManifest manifest, DutyRunPlan plan, Vector3 initialPlayerPos)
    {
        _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));

        _currentStepIndex = 0;
        _activeChestEntityId = 0;
        _awaitingYesNoConfirm = false;
        _currentInteractAttempts = 0;
        _partyWaitStartSec = float.NegativeInfinity;
        _arrivedAtCurrentCheckpoint = false;
        _lastReachedAnchorPos = initialPlayerPos;
        _completedChestEntityIds.Clear();
        _interactAttemptCounts.Clear();
        _prepAndRecovery.ResetSession();
        _macroNav.Stop();

        var nowSec = _clock.ElapsedMs / 1000f;
        _watchdog.Config = _watchdog.Config with { AbortAfterSec = plan.StuckAbortTimeoutSec };
        _watchdog.Reset(initialPlayerPos, nowSec);

        _state = manifest.Checkpoints.Count == 0
            ? DungeonFlowState.Completed
            : DungeonFlowState.WaitingForDutyStart;
    }

    /// <summary>停止当前副本流程并清理宏观寻路与选敌覆盖。</summary>
    public void Stop()
    {
        _macroNav.Stop();
        _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
        _state = DungeonFlowState.Inactive;
        _activeChestEntityId = 0;
        _awaitingYesNoConfirm = false;
    }

    /// <summary>
    /// 运行时游标热跳：将步骤机立即切换至指定检查点 <paramref name="stepIndex"/>，
    /// 取消当前未完成的宏路径并重置本步交互/等待状态（供调试器与面板直跳）。
    /// </summary>
    public bool NavigateToStep(int stepIndex)
    {
        if (_manifest is null || stepIndex < 0 || stepIndex >= _manifest.Checkpoints.Count)
            return false;

        _macroNav.Stop();
        _currentStepIndex = stepIndex;
        _activeChestEntityId = 0;
        _awaitingYesNoConfirm = false;
        _currentInteractAttempts = 0;
        _partyWaitStartSec = float.NegativeInfinity;
        _arrivedAtCurrentCheckpoint = false;
        _state = DungeonFlowState.AdvancingCheckpoint;
        return true;
    }

    /// <summary>
    /// 尝试在通关后脱战期间沿地面扫荡附近剩余未开启宝箱。
    /// 若仍有宝箱待开启返回 true 并写入宏观移动请求，否则返回 false。
    /// </summary>
    public bool TrySweepPostDutyChests(Vector3 playerPos, out MacroMovementRequest macroMovement)
    {
        macroMovement = MacroMovementRequest.None;
        if (!_plan.OpenChests)
            return false;

        return TryProcessGroundChest(playerPos, out macroMovement);
    }

    /// <summary>每帧推进副本流程步骤机并输出宏观移动意图、当前场地边界与防卡死决策。</summary>
    public DungeonFlowStepOutput Update(in DungeonFlowFrameContext ctx)
    {
        var nowSec = _clock.ElapsedMs / 1000f;

        if (_manifest is null || _state is DungeonFlowState.Inactive or DungeonFlowState.Completed or DungeonFlowState.Aborted)
        {
            return new DungeonFlowStepOutput(
                _state,
                _currentStepIndex,
                TotalSteps,
                MacroMovementRequest.None,
                ActiveArenaBounds,
                default,
                _state == DungeonFlowState.Aborted);
        }

        // 1. 副本已结束标记：立即收束至 Completed。
        if (ctx.IsDutyOver)
        {
            _macroNav.Stop();
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            _state = DungeonFlowState.Completed;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 2. 切图读图或过场动画：暂停移动并可选跳过过场。
        if (ctx.IsBetweenAreas || _dutyControl.IsInCutscene())
        {
            _macroNav.Pause();
            _targetSelector?.SetTimelineAutoTargetSuspended(true, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = false;

            if (_dutyControl.IsInCutscene() && _plan.AutoSkipCutscene && _prepAndRecovery.TryConsumeHumanJitterSlot())
                _dutyControl.TrySkipCutscene();

            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.WaitingCutscene;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        if (_macroNav.IsPaused)
            _macroNav.Resume();

        // 3. 等待副本正式开始（屏障未落）。
        if (!ctx.IsDutyStarted)
        {
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.WaitingForDutyStart;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 4. 死亡 / 团灭地面恢复：确认复活后沿地面走回最近已到达锚点。
        var recovery = _prepAndRecovery.UpdateDeathRecovery(ctx.IsDead, ctx.PlayerPosition, _lastReachedAnchorPos);
        if (recovery.IsRecovering)
        {
            _state = DungeonFlowState.RecoveringFromDeath;
            if (recovery.GroundReturnDestination is { } returnDest)
            {
                var macroReq = EnsureMacroNavigationTo(ctx.PlayerPosition, returnDest, arrivalRadiusYalms: 2.0f);
                var stuck = EvaluateWatchdog(ctx.PlayerPosition, returnDest - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
                return BuildOutput(macroReq, stuck);
            }

            _macroNav.Stop();
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 5. 全部检查点已走完。
        if (_currentStepIndex >= _manifest.Checkpoints.Count)
        {
            _macroNav.Stop();
            _state = DungeonFlowState.Completed;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        var checkpoint = _manifest.Checkpoints[_currentStepIndex];

        // 6. 战前 / Boss 前消耗品补给（非读条/脱战或进 Boss 房前）。
        if (!ctx.InCombat || checkpoint.Kind == DungeonCheckpointKind.BossArena)
        {
            var consumables = ctx.Consumables;
            _prepAndRecovery.TryMaintainConsumables(_plan, in consumables, canUseItemsNow: !ctx.IsDead);
        }

        // 7. 脱战地面开箱：严禁战斗中开箱、严禁瞬移。
        if (!ctx.InCombat && !ctx.HasNearbyHostiles && _plan.OpenChests
            && TryProcessGroundChest(ctx.PlayerPosition, out var chestMacro))
        {
            _state = DungeonFlowState.OpeningChest;
            _targetSelector?.SetTimelineAutoTargetSuspended(true, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = false;

            var stuck = EvaluateWatchdog(ctx.PlayerPosition, _activeChestPos - ctx.PlayerPosition, isSupposedToMove: chestMacro.IsActive, nowSec);
            return BuildOutput(chestMacro, stuck);
        }

        // 8. 战斗状态协同（除非当前检查点显式 IgnoreCombatState）。
        if (!checkpoint.IgnoreCombatState && (ctx.InCombat || ctx.InBossBattle))
        {
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = true;

            _watchdog.Reset(ctx.PlayerPosition, nowSec);

            if (ctx.InBossBattle || checkpoint.Kind == DungeonCheckpointKind.BossArena)
            {
                _macroNav.Stop();
                _state = DungeonFlowState.InBossFight;
                return BuildOutput(MacroMovementRequest.None, default);
            }

            // 走廊小怪战斗：如尚未到达 PullAnchor，可继续向前拉怪；已到锚点则停下交由战斗与微观避险。
            _state = DungeonFlowState.EngagingCombat;
            if (checkpoint.Kind == DungeonCheckpointKind.PullAnchor && !_arrivedAtCurrentCheckpoint)
            {
                var pullDest = checkpoint.Position.ToVector3();
                if (HorizontalDistance(ctx.PlayerPosition, pullDest) <= checkpoint.ArrivalRadiusYalms)
                {
                    _arrivedAtCurrentCheckpoint = true;
                    _lastReachedAnchorPos = pullDest;
                    _macroNav.Stop();
                    return BuildOutput(MacroMovementRequest.None, default);
                }

                var macroReq = EnsureMacroNavigationTo(ctx.PlayerPosition, pullDest, checkpoint.ArrivalRadiusYalms);
                return BuildOutput(macroReq, default);
            }

            _macroNav.Stop();
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 9. 脱战推进当前语义检查点。
        var targetPos = checkpoint.Position.ToVector3();
        var distToCheckpoint = HorizontalDistance(ctx.PlayerPosition, targetPos);
        var arrivedNow = distToCheckpoint <= checkpoint.ArrivalRadiusYalms;

        if (!arrivedNow && !_arrivedAtCurrentCheckpoint)
        {
            _state = DungeonFlowState.AdvancingCheckpoint;
            ConfigureCombatForCheckpoint(checkpoint, arriving: false);

            // 长距离跑图请求宿主疾跑。
            if (distToCheckpoint >= SprintRequestDistanceYalms)
                _combatRoutine?.RequestSprint("trust-corridor");

            var macroReq = EnsureMacroNavigationTo(ctx.PlayerPosition, targetPos, checkpoint.ArrivalRadiusYalms);
            var stuck = EvaluateWatchdog(ctx.PlayerPosition, targetPos - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
            return BuildOutput(macroReq, stuck);
        }

        // 已抵达检查点：记录恢复锚点并停止宏观跑图。
        if (!_arrivedAtCurrentCheckpoint)
        {
            _arrivedAtCurrentCheckpoint = true;
            _lastReachedAnchorPos = targetPos;
            _macroNav.Stop();
        }

        // 10. 若要求等待队友靠拢。
        if (checkpoint.WaitForParty && ctx.MaxPartySpreadYalms > PartyGatherThresholdYalms)
        {
            if (float.IsNegativeInfinity(_partyWaitStartSec))
                _partyWaitStartSec = nowSec;

            if ((nowSec - _partyWaitStartSec) < PartyWaitTimeoutSec)
            {
                _watchdog.Reset(ctx.PlayerPosition, nowSec);
                _state = DungeonFlowState.WaitingForParty;
                return BuildOutput(MacroMovementRequest.None, default);
            }
        }

        // 11. 交互类检查点（Interactable / Shortcut）与 SelectYesno 确认。
        if (checkpoint.Kind is DungeonCheckpointKind.Interactable or DungeonCheckpointKind.Shortcut)
            return HandleInteractableCheckpoint(ctx, checkpoint, nowSec);

        // 12. 战斗/Boss 检查点：脱战且周边无敌对目标后推进下一步；若仍有敌对则启用主动开怪。
        if (checkpoint.WaitForCombatClear && ctx.HasNearbyHostiles)
        {
            ConfigureCombatForCheckpoint(checkpoint, arriving: true);
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = checkpoint.Kind == DungeonCheckpointKind.BossArena
                ? DungeonFlowState.InBossFight
                : DungeonFlowState.EngagingCombat;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        AdvanceToNextStep(ctx.PlayerPosition, nowSec);
        return BuildOutput(MacroMovementRequest.None, default);
    }

    private DungeonFlowStepOutput HandleInteractableCheckpoint(
        in DungeonFlowFrameContext ctx,
        DungeonCheckpoint checkpoint,
        float nowSec)
    {
        _targetSelector?.SetTimelineAutoTargetSuspended(true, phaseBound: false);
        if (_combatRoutine is not null)
            _combatRoutine.IsProactiveAttackEnabled = false;

        if (_awaitingYesNoConfirm)
        {
            _state = DungeonFlowState.WaitingConfirmYesNo;
            if (_prepAndRecovery.TryConsumeHumanJitterSlot())
            {
                var confirmed = _confirmSelectYesNo is null || _confirmSelectYesNo();
                if (confirmed)
                {
                    _awaitingYesNoConfirm = false;
                    AdvanceToNextStep(ctx.PlayerPosition, nowSec);
                }
            }

            return BuildOutput(MacroMovementRequest.None, default);
        }

        if (TryFindCheckpointInteractable(checkpoint, ctx.PlayerPosition, out var interactable))
        {
            var dist = HorizontalDistance(ctx.PlayerPosition, interactable.PositionYalms);
            if (dist > InteractApproachDistanceYalms)
            {
                _state = DungeonFlowState.AdvancingCheckpoint;
                var approach = EnsureMacroNavigationTo(ctx.PlayerPosition, interactable.PositionYalms, InteractApproachDistanceYalms * 0.8f);
                var stuck = EvaluateWatchdog(ctx.PlayerPosition, interactable.PositionYalms - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
                return BuildOutput(approach, stuck);
            }

            _macroNav.Stop();
            _state = DungeonFlowState.Interacting;
            if (_prepAndRecovery.TryConsumeHumanJitterSlot())
            {
                _currentInteractAttempts++;
                if (_worldInteraction.TryInteract(interactable.EntityId))
                {
                    if (checkpoint.RequiresYesNoConfirm)
                    {
                        _awaitingYesNoConfirm = true;
                        _state = DungeonFlowState.WaitingConfirmYesNo;
                    }
                    else
                    {
                        AdvanceToNextStep(ctx.PlayerPosition, nowSec);
                    }
                }
                else if (_currentInteractAttempts >= MaxInteractAttemptsPerTarget)
                {
                    AdvanceToNextStep(ctx.PlayerPosition, nowSec);
                }
            }

            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 目标机关已消失或已完成交互：推进下一步。
        AdvanceToNextStep(ctx.PlayerPosition, nowSec);
        return BuildOutput(MacroMovementRequest.None, default);
    }

    private bool TryProcessGroundChest(Vector3 playerPos, out MacroMovementRequest macroMovement)
    {
        macroMovement = MacroMovementRequest.None;

        var count = _worldInteraction.CopyInteractables(_interactableScratch, _plan.OpenChestRangeYalms);
        var bestIdx = -1;
        var bestDistSq = float.PositiveInfinity;

        for (var i = 0; i < count; i++)
        {
            ref readonly var item = ref _interactableScratch[i];
            if (item.Kind != WorldInteractableKind.Treasure || !item.IsInteractable)
                continue;
            if (_completedChestEntityIds.Contains(item.EntityId))
                continue;

            var dSq = HorizontalDistanceSquared(playerPos, item.PositionYalms);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestIdx = i;
            }
        }

        if (bestIdx < 0)
        {
            _activeChestEntityId = 0;
            return false;
        }

        var chest = _interactableScratch[bestIdx];
        _activeChestEntityId = chest.EntityId;
        _activeChestPos = chest.PositionYalms;

        var dist = MathF.Sqrt(bestDistSq);
        if (dist > InteractApproachDistanceYalms)
        {
            macroMovement = EnsureMacroNavigationTo(playerPos, chest.PositionYalms, InteractApproachDistanceYalms * 0.8f);
            return true;
        }

        // 已走到宝箱旁：停步并带 150~350ms 拟人防抖发起交互。
        _macroNav.Stop();
        if (_prepAndRecovery.TryConsumeHumanJitterSlot())
        {
            _interactAttemptCounts.TryGetValue(chest.EntityId, out var attempts);
            attempts++;
            _interactAttemptCounts[chest.EntityId] = attempts;

            if (_worldInteraction.TryInteract(chest.EntityId) || attempts >= MaxInteractAttemptsPerTarget)
            {
                _completedChestEntityIds.Add(chest.EntityId);
                _activeChestEntityId = 0;
            }
        }

        return true;
    }

    private bool TryFindCheckpointInteractable(DungeonCheckpoint checkpoint, Vector3 playerPos, out WorldInteractableSnapshot found)
    {
        var count = _worldInteraction.CopyInteractables(_interactableScratch, maxDistanceYalms: 30f);
        var bestIdx = -1;
        var bestDistSq = float.PositiveInfinity;

        for (var i = 0; i < count; i++)
        {
            ref readonly var item = ref _interactableScratch[i];
            if (!item.IsInteractable || item.Kind == WorldInteractableKind.Treasure)
                continue;

            if (checkpoint.TargetDataId != 0 && item.DataId != checkpoint.TargetDataId)
                continue;

            var dSq = HorizontalDistanceSquared(playerPos, item.PositionYalms);
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestIdx = i;
            }
        }

        if (bestIdx >= 0)
        {
            found = _interactableScratch[bestIdx];
            return true;
        }

        found = default;
        return false;
    }

    private MacroMovementRequest EnsureMacroNavigationTo(Vector3 currentPos, Vector3 destination, float arrivalRadiusYalms)
    {
        if (!_macroNav.HasActiveTarget
            || _macroNav.CurrentDestination is not { } activeDest
            || HorizontalDistanceSquared(activeDest, destination) > 0.25f)
        {
            _macroNav.StartMoveTo(destination, NavigationMoveMode.Ground, Math.Clamp(arrivalRadiusYalms, 0.3f, 2.5f));
        }

        var step = _macroNav.Update(currentPos);
        if (step.Status == MacroNavigationStatus.Arrived)
            return MacroMovementRequest.None;

        return new MacroMovementRequest(
            IsActive: true,
            Destination3D: destination,
            IsDegradedStraightLine: step.IsDegraded);
    }

    private StuckRecoveryDecision EvaluateWatchdog(Vector3 currentPos, Vector3 desiredForward, bool isSupposedToMove, float nowSec)
    {
        var decision = _watchdog.Evaluate(currentPos, desiredForward, isSupposedToMove, nowSec);
        if (decision.ShouldJump)
            _movement.TryJump();

        if (decision.ShouldReplan)
            _macroNav.Replan(currentPos);

        if (decision.ShouldAbortDuty)
        {
            _macroNav.Stop();
            _state = DungeonFlowState.Aborted;
        }

        return decision;
    }

    private void ConfigureCombatForCheckpoint(DungeonCheckpoint checkpoint, bool arriving)
    {
        var isCombatCheckpoint = checkpoint.Kind is DungeonCheckpointKind.PullAnchor or DungeonCheckpointKind.BossArena;
        _targetSelector?.SetTimelineAutoTargetSuspended(!isCombatCheckpoint, phaseBound: false);
        if (_combatRoutine is not null)
            _combatRoutine.IsProactiveAttackEnabled = isCombatCheckpoint && arriving;
    }

    private void AdvanceToNextStep(Vector3 playerPos, float nowSec)
    {
        _currentStepIndex++;
        _arrivedAtCurrentCheckpoint = false;
        _awaitingYesNoConfirm = false;
        _currentInteractAttempts = 0;
        _partyWaitStartSec = float.NegativeInfinity;
        _macroNav.Stop();
        _watchdog.Reset(playerPos, nowSec);

        if (_manifest is null || _currentStepIndex >= _manifest.Checkpoints.Count)
            _state = DungeonFlowState.Completed;
        else
            _state = DungeonFlowState.AdvancingCheckpoint;
    }

    private DungeonFlowStepOutput BuildOutput(in MacroMovementRequest macro, in StuckRecoveryDecision stuck) =>
        new(
            _state,
            _currentStepIndex,
            TotalSteps,
            macro,
            ActiveArenaBounds,
            stuck,
            _state == DungeonFlowState.Aborted);

    private static float HorizontalDistance(Vector3 a, Vector3 b) => MathF.Sqrt(HorizontalDistanceSquared(a, b));

    private static float HorizontalDistanceSquared(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return (dx * dx) + (dz * dz);
    }
}
