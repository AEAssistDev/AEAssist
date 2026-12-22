using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.Trust.EncounterSdk;
using AEAssist4.Trust.EncounterSdk.Flow;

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

    /// <summary>当前区域 TerritoryId（供 v3 流式流程视图使用）。</summary>
    public uint TerritoryId { get; init; }

    /// <summary>玩家当前职业职能（供 v3 职能矩阵自适应）。</summary>
    public JobRole PlayerRole { get; init; }

    /// <summary>本地玩家 EntityId（用于引仇交接判定）。</summary>
    public ulong PlayerEntityId { get; init; }

    /// <summary>本地玩家朝向弧度。</summary>
    public float PlayerFacingRad { get; init; }

    /// <summary>当前帧小队成员快照（含亲信 NPC，供 v3 流程视图与治疗距离/NPC 坦克领跑使用）。</summary>
    public ReadOnlyMemory<EncounterActor> PartyActors { get; init; }

    /// <summary>当前帧附近实体快照（小怪、机关、解谜线索等，供 v3 流程脚本与动态交互使用）。</summary>
    public ReadOnlyMemory<EncounterActor> NearbyActors { get; init; }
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
    private const long FlowScriptSlowBudgetUs = 1000L;
    private const int FlowScriptMaxSlowFrames = 5;
    private const int MaxBranchHopsPerFrame = 8;

    private sealed class FlowCommandSinkBuffer : IDungeonFlowCommandSink
    {
        public const int MaxCommands = 16;
        public readonly DungeonFlowCommand[] Commands = new DungeonFlowCommand[MaxCommands];
        public int Count;

        public void Clear() => Count = 0;

        public void SubmitCommand(in DungeonFlowCommand command)
        {
            if (Count < MaxCommands)
                Commands[Count++] = command;
        }

        public void MoveTo(Vector3 targetPos, float toleranceYalms = 1.5f) =>
            SubmitCommand(new DungeonFlowCommand
            {
                Kind = DungeonFlowCommandKind.MoveTo,
                TargetPos = targetPos,
                ParamFloat = toleranceYalms
            });

        public void InteractByDataId(uint dataId, bool requiresYesNo = false) =>
            SubmitCommand(new DungeonFlowCommand
            {
                Kind = DungeonFlowCommandKind.InteractDataId,
                TargetDataId = dataId,
                Flag = requiresYesNo
            });

        public void InteractByEntityId(ulong entityId, bool requiresYesNo = false) =>
            SubmitCommand(new DungeonFlowCommand
            {
                Kind = DungeonFlowCommandKind.InteractEntity,
                TargetEntityId = entityId,
                Flag = requiresYesNo
            });

        public void JumpToNode(string nodeId) =>
            SubmitCommand(new DungeonFlowCommand
            {
                Kind = DungeonFlowCommandKind.JumpToNode,
                TargetKey = nodeId ?? string.Empty
            });

        public void RequestSprint(float durationSec = 5f) =>
            SubmitCommand(new DungeonFlowCommand
            {
                Kind = DungeonFlowCommandKind.RequestSprint,
                ParamFloat = durationSec
            });

        public void SelectYesNo(bool accept = true) =>
            SubmitCommand(new DungeonFlowCommand
            {
                Kind = DungeonFlowCommandKind.SelectYesNo,
                Flag = accept
            });
    }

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
    private readonly IComputeClock? _computeClock;

    private readonly WorldInteractableSnapshot[] _interactableScratch = new WorldInteractableSnapshot[32];
    private readonly HashSet<ulong> _completedChestEntityIds = [];
    private readonly Dictionary<ulong, int> _interactAttemptCounts = [];
    private readonly DungeonFlowBlackboard _flowBlackboard = new();
    private readonly FlowCommandSinkBuffer _flowCommandSink = new();

    private DungeonManifest? _manifest;
    private DungeonFlowModule? _flowModule;
    private DungeonFlowGraph? _flowGraph;
    private NpcRoleBehaviorProfile _activeRoleProfile = NpcRoleBehaviorProfile.ForRole(NpcRoleCategory.Melee);
    private JobRole _activePlayerRole = JobRole.None;
    private DutyRunPlan _plan = TrustSettings.CreateDefaultRunPlan();
    private DungeonFlowState _state = DungeonFlowState.Inactive;
    private int _currentStepIndex;
    private int _currentPullWaypointIndex;
    private ulong _activeChestEntityId;
    private Vector3 _activeChestPos;
    private bool _awaitingYesNoConfirm;
    private int _currentInteractAttempts;
    private float _partyWaitStartSec = float.NegativeInfinity;
    private float _transitionStartSec = float.NegativeInfinity;
    private bool _arrivedAtCurrentCheckpoint;
    private Vector3? _lastReachedAnchorPos;
    private string? _overrideBossModuleKey;
    private int _flowScriptSlowFrames;
    private bool _flowScriptTripped;
    private string? _flowScriptTripReason;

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
        Func<bool>? confirmSelectYesNo = null,
        IComputeClock? computeClock = null)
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
        _computeClock = computeClock;
    }

    /// <summary>当前装载的副本拓扑清单（JSON 模式；流式 C# 模式为 null）。</summary>
    public DungeonManifest? ActiveManifest => _manifest;

    /// <summary>当前装载的流式 C# 副本流程模块（JSON 模式为 null）。</summary>
    public DungeonFlowModule? ActiveFlowModule => _flowModule;

    /// <summary>当前装载的流式 C# 副本流程图。</summary>
    public DungeonFlowGraph? ActiveFlowGraph => _flowGraph;

    /// <summary>流式 C# 副本流程黑板。</summary>
    public DungeonFlowBlackboard FlowBlackboard => _flowBlackboard;

    /// <summary>当前按玩家职能生效的 NPC 副本行为矩阵。</summary>
    public NpcRoleBehaviorProfile ActiveRoleProfile => _activeRoleProfile;

    /// <summary>当前流程状态。</summary>
    public DungeonFlowState State => _state;

    /// <summary>当前检查点或流式节点游标下标（0 基）。</summary>
    public int CurrentStepIndex => _currentStepIndex;

    /// <summary>当前副本检查点或流式节点总数。</summary>
    public int TotalSteps => _flowGraph?.NodeCount ?? _manifest?.Checkpoints.Count ?? 0;

    /// <summary>当前活跃流式节点 ID（JSON 模式下返回对应检查点 ID，未激活返回空串）。</summary>
    public string CurrentNodeId
    {
        get
        {
            if (_flowGraph is not null && (uint)_currentStepIndex < (uint)_flowGraph.NodeCount)
                return _flowGraph.Nodes[_currentStepIndex].NodeId;
            if (_manifest is not null && (uint)_currentStepIndex < (uint)_manifest.Checkpoints.Count)
                return _manifest.Checkpoints[_currentStepIndex].Id;
            return string.Empty;
        }
    }

    /// <summary>当前活跃 Boss 节点绑定的机制模块键（含脚本命令覆盖，无则为 null）。</summary>
    public string? ActiveBossModuleKey
    {
        get
        {
            if (!string.IsNullOrEmpty(_overrideBossModuleKey))
                return _overrideBossModuleKey;
            if (_flowGraph is not null && (uint)_currentStepIndex < (uint)_flowGraph.NodeCount
                && _flowGraph.Nodes[_currentStepIndex] is BossNode boss)
                return boss.BossModuleKey;
            return null;
        }
    }

    /// <summary>当前活跃 Boss 节点的主 Boss DataId（非 Boss 节点为 0）。</summary>
    public uint ActiveBossPrimaryDataId =>
        _flowGraph is not null && (uint)_currentStepIndex < (uint)_flowGraph.NodeCount
        && _flowGraph.Nodes[_currentStepIndex] is BossNode boss
            ? boss.PrimaryDataId
            : 0u;

    /// <summary>当前活跃 Boss 节点配置的亲信 NPC 软势场权重（未配置时取职能矩阵默认值）。</summary>
    public float ActiveFollowNpcOracleWeight =>
        _flowGraph is not null && (uint)_currentStepIndex < (uint)_flowGraph.NodeCount
        && _flowGraph.Nodes[_currentStepIndex] is BossNode boss
            ? boss.FollowNpcOracleWeight
            : _activeRoleProfile.FollowNpcOracleWeight;

    /// <summary>流式 <c>OnFrame</c> 脚本是否已触发 1.0ms 超时或异常熔断。</summary>
    public bool IsFlowScriptTripped => _flowScriptTripped;

    /// <summary>流式 <c>OnFrame</c> 脚本熔断原因说明。</summary>
    public string? FlowScriptTripReason => _flowScriptTripReason;

    /// <summary>当前已记录开启完成的宝箱实体数。</summary>
    public int OpenedChestCount => _completedChestEntityIds.Count;

    /// <summary>当前生效的 Boss 场地边界（非 Boss 节点返回 <see cref="ArenaBounds.CreateUnbounded"/>）。</summary>
    public ArenaBounds ActiveArenaBounds
    {
        get
        {
            if (_flowGraph is not null && (uint)_currentStepIndex < (uint)_flowGraph.NodeCount)
            {
                return _flowGraph.Nodes[_currentStepIndex] is BossNode boss
                    ? TrustMechanicSinkAdapter.ConvertArenaBounds(boss.ArenaBounds)
                    : ArenaBounds.CreateUnbounded();
            }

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
        _flowModule = null;
        _flowGraph = null;
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));

        ResetInternalRunState(initialPlayerPos, plan);

        _state = manifest.Checkpoints.Count == 0
            ? DungeonFlowState.Completed
            : DungeonFlowState.WaitingForDutyStart;

        if (manifest.Checkpoints.Count > 0)
        {
            var first = manifest.Checkpoints[0];
            CombatLog.TrustFlowNode(first.Id, first.Kind.ToString(), "started", src: nameof(DungeonFlowEngine));
        }
    }

    /// <summary>装载一份强类型流式 C# <see cref="DungeonFlowModule"/> 与用户刷本方案，启动 v3 单局副本流程。</summary>
    public void StartDungeonFlow(
        DungeonFlowModule flowModule,
        DutyRunPlan plan,
        Vector3 initialPlayerPos,
        JobRole playerRole = JobRole.None)
    {
        ArgumentNullException.ThrowIfNull(flowModule);
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _manifest = null;
        _flowModule = flowModule;
        _flowGraph = flowModule.GetGraph();
        _activePlayerRole = playerRole;
        _activeRoleProfile = _flowGraph.GetRoleProfile(NpcRoleBehaviorProfile.FromJobRole(playerRole));

        flowModule.OnReset();
        _flowBlackboard.Reset();
        _flowCommandSink.Clear();
        ResetInternalRunState(initialPlayerPos, plan);

        _state = _flowGraph.NodeCount == 0
            ? DungeonFlowState.Completed
            : DungeonFlowState.WaitingForDutyStart;

        if (_flowGraph.NodeCount > 0)
        {
            var first = _flowGraph.Nodes[0];
            CombatLog.TrustFlowNode(first.NodeId, first.Kind.ToString(), "started", src: nameof(DungeonFlowEngine));
        }
    }

    private void ResetInternalRunState(Vector3 initialPlayerPos, DutyRunPlan plan)
    {
        _currentStepIndex = 0;
        _currentPullWaypointIndex = 0;
        _activeChestEntityId = 0;
        _awaitingYesNoConfirm = false;
        _currentInteractAttempts = 0;
        _partyWaitStartSec = float.NegativeInfinity;
        _transitionStartSec = float.NegativeInfinity;
        _arrivedAtCurrentCheckpoint = false;
        _lastReachedAnchorPos = initialPlayerPos;
        _overrideBossModuleKey = null;
        _flowScriptSlowFrames = 0;
        _flowScriptTripped = false;
        _flowScriptTripReason = null;
        _completedChestEntityIds.Clear();
        _interactAttemptCounts.Clear();
        _prepAndRecovery.ResetSession();
        _macroNav.Stop();

        var nowSec = _clock.ElapsedMs / 1000f;
        _watchdog.Config = _watchdog.Config with { AbortAfterSec = plan.StuckAbortTimeoutSec };
        _watchdog.Reset(initialPlayerPos, nowSec);
    }

    /// <summary>停止当前副本流程并清理宏观寻路与选敌覆盖。</summary>
    public void Stop()
    {
        _macroNav.Stop();
        _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
        _state = DungeonFlowState.Inactive;
        _activeChestEntityId = 0;
        _awaitingYesNoConfirm = false;
        _overrideBossModuleKey = null;
        _flowCommandSink.Clear();
    }

    /// <summary>
    /// 运行时游标热跳：将步骤机立即切换至指定检查点或流式节点下标 <paramref name="stepIndex"/>，
    /// 取消当前未完成的宏路径并重置本步交互/等待状态（供调试器与面板直跳）。
    /// </summary>
    public bool NavigateToStep(int stepIndex)
    {
        var total = TotalSteps;
        if (total <= 0 || stepIndex < 0 || stepIndex >= total)
            return false;

        _macroNav.Stop();
        _currentStepIndex = stepIndex;
        _currentPullWaypointIndex = 0;
        _activeChestEntityId = 0;
        _awaitingYesNoConfirm = false;
        _currentInteractAttempts = 0;
        _partyWaitStartSec = float.NegativeInfinity;
        _transitionStartSec = float.NegativeInfinity;
        _arrivedAtCurrentCheckpoint = false;
        _state = DungeonFlowState.AdvancingCheckpoint;
        CombatLog.TrustFlowNode(CurrentNodeId, ResolveCurrentNodeKindName(), "jumped", reason: "navigate_to_step", src: nameof(DungeonFlowEngine));
        return true;
    }

    /// <summary>按节点 ID 跳转至流式流程图中的指定节点。</summary>
    public bool NavigateToNode(string nodeId)
    {
        if (_flowGraph is null || string.IsNullOrEmpty(nodeId))
            return false;

        var idx = _flowGraph.FindNodeIndex(nodeId);
        return idx >= 0 && NavigateToStep(idx);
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

        if ((_manifest is null && _flowGraph is null)
            || _state is DungeonFlowState.Inactive or DungeonFlowState.Completed or DungeonFlowState.Aborted)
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

        if (_flowModule is not null && _flowGraph is not null)
            return UpdateFluentFlow(in ctx, nowSec);

        if (_manifest is null)
            return BuildOutput(MacroMovementRequest.None, default);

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
        var prevNodeId = CurrentNodeId;
        var prevNodeKind = ResolveCurrentNodeKindName();
        _currentStepIndex++;
        _arrivedAtCurrentCheckpoint = false;
        _awaitingYesNoConfirm = false;
        _currentInteractAttempts = 0;
        _partyWaitStartSec = float.NegativeInfinity;
        _macroNav.Stop();
        _watchdog.Reset(playerPos, nowSec);

        if (_manifest is null || _currentStepIndex >= _manifest.Checkpoints.Count)
        {
            _state = DungeonFlowState.Completed;
            if (!string.IsNullOrEmpty(prevNodeId))
                CombatLog.TrustFlowNode(prevNodeId, prevNodeKind, "completed", src: nameof(DungeonFlowEngine));
        }
        else
        {
            _state = DungeonFlowState.AdvancingCheckpoint;
            var nextCp = _manifest.Checkpoints[_currentStepIndex];
            if (!string.IsNullOrEmpty(prevNodeId))
                CombatLog.TrustFlowNode(prevNodeId, prevNodeKind, "completed", nextNodeId: nextCp.Id, src: nameof(DungeonFlowEngine));
            CombatLog.TrustFlowNode(nextCp.Id, nextCp.Kind.ToString(), "entered", src: nameof(DungeonFlowEngine));
        }
    }

    // ─────────────────────────── v3 强类型流式 C# 副本流程执行 ───────────────────────────

    private DungeonFlowStepOutput UpdateFluentFlow(in DungeonFlowFrameContext ctx, float nowSec)
    {
        var graph = _flowGraph!;
        var module = _flowModule!;

        // 0. 动态同步玩家职能矩阵。
        if (ctx.PlayerRole != JobRole.None && ctx.PlayerRole != _activePlayerRole)
        {
            _activePlayerRole = ctx.PlayerRole;
            _activeRoleProfile = graph.GetRoleProfile(NpcRoleBehaviorProfile.FromJobRole(ctx.PlayerRole));
        }

        // 1. 副本已结束标记。
        if (ctx.IsDutyOver)
        {
            _macroNav.Stop();
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            _state = DungeonFlowState.Completed;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 2. 切图读图或过场动画。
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

        // 3. 等待副本正式开始。
        if (!ctx.IsDutyStarted)
        {
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.WaitingForDutyStart;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 4. 死亡 / 团灭地面恢复。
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

        // 5. 全部节点已完成。
        if ((uint)_currentStepIndex >= (uint)graph.NodeCount)
        {
            _macroNav.Stop();
            _state = DungeonFlowState.Completed;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 6. 构造零分配 DungeonFlowWorldView 并执行 flowModule.OnFrame（带 1.0ms × 5 帧与异常熔断保护）。
        var playerActor = new EncounterActor
        {
            EntityId = ctx.PlayerEntityId,
            PositionYalms = ctx.PlayerPosition,
            FacingRad = ctx.PlayerFacingRad,
            IsDead = ctx.IsDead,
            InCombat = ctx.InCombat,
            IsPlayer = true,
            Role = _activePlayerRole != JobRole.None ? _activePlayerRole : ctx.PlayerRole
        };

        var worldView = new DungeonFlowWorldView
        {
            NowSec = nowSec,
            TerritoryId = ctx.TerritoryId,
            CurrentNodeId = graph.Nodes[_currentStepIndex].NodeId,
            Player = playerActor,
            PlayerRole = _activeRoleProfile.Role,
            Party = ctx.PartyActors.Span,
            NearbyActors = ctx.NearbyActors.Span,
            InCombat = ctx.InCombat,
            IsDutyComplete = ctx.IsDutyOver,
            IsCutsceneOrTransition = ctx.IsBetweenAreas
        };

        _flowCommandSink.Clear();
        if (!_flowScriptTripped)
            InvokeFlowModuleOnFrameGuarded(module, in worldView);

        // 7. 消费脚本命令槽（支持动态跳转、暂停拉怪、疾跑、YesNo 与动态交互覆盖）。
        var waitForPartyCommanded = false;
        var hasMoveToCommand = false;
        Vector3 moveToCommandPos = default;
        float moveToCommandTol = 1.5f;
        var hasDynamicInteractCommand = false;
        uint dynamicInteractDataId = 0u;
        ulong dynamicInteractEntityId = 0UL;
        bool dynamicInteractYesNo = false;

        for (var i = 0; i < _flowCommandSink.Count; i++)
        {
            ref readonly var cmd = ref _flowCommandSink.Commands[i];
            switch (cmd.Kind)
            {
                case DungeonFlowCommandKind.JumpToNode:
                    NavigateToNode(cmd.TargetKey);
                    break;
                case DungeonFlowCommandKind.ActivateBossModule:
                    if (!string.IsNullOrEmpty(cmd.TargetKey))
                        _overrideBossModuleKey = cmd.TargetKey;
                    break;
                case DungeonFlowCommandKind.WaitForParty:
                    waitForPartyCommanded = true;
                    break;
                case DungeonFlowCommandKind.RequestSprint:
                    _combatRoutine?.RequestSprint("trust-flow");
                    break;
                case DungeonFlowCommandKind.SelectYesNo:
                    if (cmd.Flag && _confirmSelectYesNo is not null)
                        _confirmSelectYesNo();
                    break;
                case DungeonFlowCommandKind.MoveTo:
                    hasMoveToCommand = true;
                    moveToCommandPos = cmd.TargetPos;
                    moveToCommandTol = cmd.ParamFloat > 0.2f ? cmd.ParamFloat : 1.5f;
                    break;
                case DungeonFlowCommandKind.InteractDataId:
                    hasDynamicInteractCommand = true;
                    dynamicInteractDataId = cmd.TargetDataId;
                    dynamicInteractYesNo = cmd.Flag;
                    break;
                case DungeonFlowCommandKind.InteractEntity:
                    hasDynamicInteractCommand = true;
                    dynamicInteractEntityId = cmd.TargetEntityId;
                    dynamicInteractYesNo = cmd.Flag;
                    break;
            }
        }

        if (waitForPartyCommanded)
        {
            _macroNav.Stop();
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.WaitingForParty;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        if (hasDynamicInteractCommand)
            return ExecuteDynamicInteractCommand(in ctx, in worldView, dynamicInteractDataId, dynamicInteractEntityId, dynamicInteractYesNo, nowSec);

        if (hasMoveToCommand)
        {
            var macroReq = EnsureMacroNavigationTo(ctx.PlayerPosition, moveToCommandPos, moveToCommandTol);
            _state = DungeonFlowState.AdvancingCheckpoint;
            var stuck = EvaluateWatchdog(ctx.PlayerPosition, moveToCommandPos - ctx.PlayerPosition, isSupposedToMove: macroReq.IsActive, nowSec);
            return BuildOutput(macroReq, stuck);
        }

        // 8. 评估条件分支门（单帧最多连跳 8 次防止死循环）。
        for (var hop = 0; hop < MaxBranchHopsPerFrame && (uint)_currentStepIndex < (uint)graph.NodeCount; hop++)
        {
            if (graph.Nodes[_currentStepIndex] is not BranchGateNode gate)
                break;

            var nextId = gate.EvaluateNextNodeId(in worldView, _flowBlackboard);
            AdvanceFlowToNodeId(nextId, ctx.PlayerPosition, nowSec);
        }

        if ((uint)_currentStepIndex >= (uint)graph.NodeCount)
        {
            _macroNav.Stop();
            _state = DungeonFlowState.Completed;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        var currentNode = graph.Nodes[_currentStepIndex];

        // 9. 战前 / Boss 前消耗品补给与脱战地面开箱。
        if (!ctx.InCombat || currentNode.Kind == DungeonFlowNodeKind.Boss)
        {
            var consumables = ctx.Consumables;
            _prepAndRecovery.TryMaintainConsumables(_plan, in consumables, canUseItemsNow: !ctx.IsDead);
        }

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

        // 10. 按强类型节点分派执行。
        return currentNode switch
        {
            PullNode pull => ExecutePullNode(in ctx, in worldView, pull, nowSec),
            InteractNode interact => ExecuteInteractNode(in ctx, in worldView, interact, nowSec),
            BossNode boss => ExecuteBossNode(in ctx, in worldView, boss, nowSec),
            TransitionNode transition => ExecuteTransitionNode(in ctx, in worldView, transition, nowSec),
            _ => BuildOutput(MacroMovementRequest.None, default)
        };
    }

    private void InvokeFlowModuleOnFrameGuarded(DungeonFlowModule module, in DungeonFlowWorldView worldView)
    {
        var startUs = _computeClock?.ElapsedMicroseconds ?? 0L;
        try
        {
            module.OnFrame(in worldView, _flowBlackboard, _flowCommandSink);
        }
        catch (Exception ex)
        {
            _flowScriptTripped = true;
            _flowScriptTripReason = $"DungeonFlowModule.OnFrame threw {ex.GetType().Name}: {ex.Message}";
            _flowCommandSink.Clear();
            CombatLog.TrustGuardFallback(
                _flowScriptTripReason,
                elapsedMs: 0.0,
                budgetMs: FlowScriptSlowBudgetUs * 0.001,
                consecutiveBreaches: 1,
                fallbackLevel: "FlowGraphDefault",
                src: nameof(DungeonFlowEngine));
            return;
        }

        if (_computeClock is not null)
        {
            var elapsedUs = Math.Max(0L, _computeClock.ElapsedMicroseconds - startUs);
            if (elapsedUs > FlowScriptSlowBudgetUs)
            {
                _flowScriptSlowFrames++;
                if (_flowScriptSlowFrames >= FlowScriptMaxSlowFrames)
                {
                    _flowScriptTripped = true;
                    _flowScriptTripReason = $"DungeonFlowModule.OnFrame exceeded 1.0ms budget for {_flowScriptSlowFrames} consecutive frames ({elapsedUs}us).";
                    _flowCommandSink.Clear();
                    CombatLog.TrustGuardFallback(
                        _flowScriptTripReason,
                        elapsedMs: elapsedUs * 0.001,
                        budgetMs: FlowScriptSlowBudgetUs * 0.001,
                        consecutiveBreaches: _flowScriptSlowFrames,
                        fallbackLevel: "FlowGraphDefault",
                        src: nameof(DungeonFlowEngine));
                }
            }
            else
            {
                _flowScriptSlowFrames = 0;
            }
        }
    }

    private DungeonFlowStepOutput ExecutePullNode(
        in DungeonFlowFrameContext ctx,
        in DungeonFlowWorldView worldView,
        PullNode pull,
        float nowSec)
    {
        var effectivePolicy = _activeRoleProfile.Role == NpcRoleCategory.Tank
            ? (pull.PullPolicy == PullPolicy.NpcTankLead ? _activeRoleProfile.PreferredPullPolicy : pull.PullPolicy)
            : pull.PullPolicy;

        var maxHealerDist = MathF.Min(pull.MaxNpcHealerDistanceYalms, _activeRoleProfile.MaxNpcHealerDistanceYalms);
        var dragAggro = (pull.DragAggroToNpcTank || _activeRoleProfile.DragAggroToNpcTank)
            && _activeRoleProfile.Role != NpcRoleCategory.Tank;

        // 1. 战斗中仇恨交接：非坦克引到小怪仇恨时自动拖回给 NPC 坦克。
        if (ctx.InCombat && dragAggro && HasHostileTargetingPlayer(in worldView) && worldView.TryGetNpcTank(out var npcTankForAggro))
        {
            var distToTank = HorizontalDistance(ctx.PlayerPosition, npcTankForAggro.PositionYalms);
            if (distToTank > 4.0f)
            {
                _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
                if (_combatRoutine is not null)
                    _combatRoutine.IsProactiveAttackEnabled = true;

                _state = DungeonFlowState.EngagingCombat;
                var dragMacro = EnsureMacroNavigationTo(ctx.PlayerPosition, npcTankForAggro.PositionYalms, arrivalRadiusYalms: 2.5f);
                return BuildOutput(dragMacro, default);
            }
        }

        // 2. NPC 治疗安全距离守卫：与亲信治疗距离超限时暂停前推并等待靠拢。
        if (!ctx.InCombat && worldView.TryGetNpcHealer(out var npcHealer))
        {
            var healerDist = HorizontalDistance(ctx.PlayerPosition, npcHealer.PositionYalms);
            if (healerDist > maxHealerDist)
            {
                _macroNav.Stop();
                _watchdog.Reset(ctx.PlayerPosition, nowSec);
                _state = DungeonFlowState.WaitingForParty;
                return BuildOutput(MacroMovementRequest.None, default);
            }
        }

        // 3. 确定本步当前推进目标点（沿途路点 → 聚怪锚点）。
        var waypoints = pull.Waypoints;
        Vector3 dest;
        if (_currentPullWaypointIndex < waypoints.Length)
        {
            dest = waypoints[_currentPullWaypointIndex];
            if (HorizontalDistance(ctx.PlayerPosition, dest) <= 2.5f)
            {
                _currentPullWaypointIndex++;
                dest = _currentPullWaypointIndex < waypoints.Length ? waypoints[_currentPullWaypointIndex] : pull.GatherPos;
            }
        }
        else
        {
            dest = pull.GatherPos;
        }

        // 4. NpcTankLead 策略下非坦克跟随 NPC 坦克，不抢跑开怪。
        if (effectivePolicy == PullPolicy.NpcTankLead
            && _activeRoleProfile.Role != NpcRoleCategory.Tank
            && !ctx.InCombat
            && worldView.TryGetNpcTank(out var npcTank))
        {
            var tankDistToDest = HorizontalDistance(npcTank.PositionYalms, dest);
            var playerDistToDest = HorizontalDistance(ctx.PlayerPosition, dest);
            var followOffset = MathF.Abs(_activeRoleProfile.FollowOffsetFromNpcTankYalms);
            if (playerDistToDest + followOffset < tankDistToDest)
            {
                _macroNav.Stop();
                _watchdog.Reset(ctx.PlayerPosition, nowSec);
                _state = DungeonFlowState.WaitingForParty;
                return BuildOutput(MacroMovementRequest.None, default);
            }
        }

        // 5. 战斗中逻辑：WallToWall 未到聚怪点继续推进；SinglePack/已到位停步清怪。
        if (ctx.InCombat)
        {
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = true;

            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.EngagingCombat;

            if (effectivePolicy == PullPolicy.WallToWall && !_arrivedAtCurrentCheckpoint)
            {
                if (HorizontalDistance(ctx.PlayerPosition, dest) <= 2.5f)
                {
                    _arrivedAtCurrentCheckpoint = true;
                    _lastReachedAnchorPos = dest;
                    _macroNav.Stop();
                    return BuildOutput(MacroMovementRequest.None, default);
                }

                var pullMacro = EnsureMacroNavigationTo(ctx.PlayerPosition, dest, arrivalRadiusYalms: 2.0f);
                return BuildOutput(pullMacro, default);
            }

            _macroNav.Stop();
            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 6. 脱战推进至 GatherPos。
        var distToGather = HorizontalDistance(ctx.PlayerPosition, dest);
        if (!_arrivedAtCurrentCheckpoint && distToGather > 2.5f)
        {
            _state = DungeonFlowState.AdvancingCheckpoint;
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = false;

            if (_activeRoleProfile.UseSprintBetweenPulls && distToGather >= SprintRequestDistanceYalms)
                _combatRoutine?.RequestSprint("trust-corridor");

            var macroReq = EnsureMacroNavigationTo(ctx.PlayerPosition, dest, arrivalRadiusYalms: 2.0f);
            var stuck = EvaluateWatchdog(ctx.PlayerPosition, dest - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
            return BuildOutput(macroReq, stuck);
        }

        if (!_arrivedAtCurrentCheckpoint)
        {
            _arrivedAtCurrentCheckpoint = true;
            _lastReachedAnchorPos = pull.GatherPos;
            _macroNav.Stop();
        }

        // 7. 检查聚怪半径内是否仍有存活敌对小怪。
        var hasWaveHostiles = worldView.NearbyActors.Length > 0
            ? HasHostilesWithinRadius(in worldView, pull.GatherPos, pull.ClearRadiusYalms)
            : ctx.HasNearbyHostiles;
        if (hasWaveHostiles)
        {
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = true;
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.EngagingCombat;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        AdvanceFlowToNodeId(pull.NextNodeId, ctx.PlayerPosition, nowSec);
        return BuildOutput(MacroMovementRequest.None, default);
    }

    private DungeonFlowStepOutput ExecuteInteractNode(
        in DungeonFlowFrameContext ctx,
        in DungeonFlowWorldView worldView,
        InteractNode interact,
        float nowSec)
    {
        if (!interact.InCombatAllowed && ctx.InCombat)
        {
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = true;
            _macroNav.Stop();
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.EngagingCombat;
            return BuildOutput(MacroMovementRequest.None, default);
        }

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
                    AdvanceFlowToNodeId(interact.NextNodeId, ctx.PlayerPosition, nowSec);
                }
            }

            return BuildOutput(MacroMovementRequest.None, default);
        }

        // 解析静态 DataId 或黑板动态目标 DataId。
        var targetDataId = interact.ResolveDataId(_flowBlackboard);
        var hasTarget = TryFindInteractTarget(targetDataId, targetEntityId: 0UL, ctx.PlayerPosition, in worldView, out var entityId, out var targetPos);
        if (!hasTarget && interact.HasStaticPos)
        {
            var distStatic = HorizontalDistance(ctx.PlayerPosition, interact.InteractPos);
            if (distStatic > interact.MaxInteractDistanceYalms)
            {
                _state = DungeonFlowState.AdvancingCheckpoint;
                var approach = EnsureMacroNavigationTo(ctx.PlayerPosition, interact.InteractPos, interact.MaxInteractDistanceYalms * 0.7f);
                var stuck = EvaluateWatchdog(ctx.PlayerPosition, interact.InteractPos - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
                return BuildOutput(approach, stuck);
            }
        }

        if (!hasTarget)
        {
            AdvanceFlowToNodeId(interact.NextNodeId, ctx.PlayerPosition, nowSec);
            return BuildOutput(MacroMovementRequest.None, default);
        }

        var dist = HorizontalDistance(ctx.PlayerPosition, targetPos);
        if (dist > interact.MaxInteractDistanceYalms)
        {
            _state = DungeonFlowState.AdvancingCheckpoint;
            var approach = EnsureMacroNavigationTo(ctx.PlayerPosition, targetPos, MathF.Min(interact.MaxInteractDistanceYalms * 0.75f, 2.5f));
            var stuck = EvaluateWatchdog(ctx.PlayerPosition, targetPos - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
            return BuildOutput(approach, stuck);
        }

        _macroNav.Stop();
        _state = DungeonFlowState.Interacting;
        if (_prepAndRecovery.TryConsumeHumanJitterSlot())
        {
            _currentInteractAttempts++;
            if (_worldInteraction.TryInteract(entityId))
            {
                if (interact.RequiresYesNo)
                {
                    _awaitingYesNoConfirm = true;
                    _state = DungeonFlowState.WaitingConfirmYesNo;
                }
                else
                {
                    AdvanceFlowToNodeId(interact.NextNodeId, ctx.PlayerPosition, nowSec);
                }
            }
            else if (_currentInteractAttempts >= MaxInteractAttemptsPerTarget)
            {
                AdvanceFlowToNodeId(interact.NextNodeId, ctx.PlayerPosition, nowSec);
            }
        }

        return BuildOutput(MacroMovementRequest.None, default);
    }

    private DungeonFlowStepOutput ExecuteDynamicInteractCommand(
        in DungeonFlowFrameContext ctx,
        in DungeonFlowWorldView worldView,
        uint dataId,
        ulong entityId,
        bool requiresYesNo,
        float nowSec)
    {
        if (!TryFindInteractTarget(dataId, entityId, ctx.PlayerPosition, in worldView, out var resolvedEntityId, out var targetPos))
            return BuildOutput(MacroMovementRequest.None, default);

        if (HorizontalDistance(ctx.PlayerPosition, targetPos) > InteractApproachDistanceYalms)
        {
            _state = DungeonFlowState.AdvancingCheckpoint;
            var approach = EnsureMacroNavigationTo(ctx.PlayerPosition, targetPos, InteractApproachDistanceYalms * 0.75f);
            return BuildOutput(approach, default);
        }

        _macroNav.Stop();
        _state = DungeonFlowState.Interacting;
        if (_prepAndRecovery.TryConsumeHumanJitterSlot() && _worldInteraction.TryInteract(resolvedEntityId) && requiresYesNo)
        {
            _awaitingYesNoConfirm = true;
            _state = DungeonFlowState.WaitingConfirmYesNo;
        }

        return BuildOutput(MacroMovementRequest.None, default);
    }

    private DungeonFlowStepOutput ExecuteBossNode(
        in DungeonFlowFrameContext ctx,
        in DungeonFlowWorldView worldView,
        BossNode boss,
        float nowSec)
    {
        if (ctx.InCombat || ctx.InBossBattle)
        {
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = true;

            _macroNav.Stop();
            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.InBossFight;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        var dist = HorizontalDistance(ctx.PlayerPosition, boss.EngagePos);
        if (!_arrivedAtCurrentCheckpoint && dist > 2.5f)
        {
            _state = DungeonFlowState.AdvancingCheckpoint;
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = false;

            var approach = EnsureMacroNavigationTo(ctx.PlayerPosition, boss.EngagePos, arrivalRadiusYalms: 2.0f);
            var stuck = EvaluateWatchdog(ctx.PlayerPosition, boss.EngagePos - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
            return BuildOutput(approach, stuck);
        }

        if (!_arrivedAtCurrentCheckpoint)
        {
            _arrivedAtCurrentCheckpoint = true;
            _lastReachedAnchorPos = boss.EngagePos;
            _macroNav.Stop();
        }

        if (boss.WaitForNpcParty && ctx.MaxPartySpreadYalms > PartyGatherThresholdYalms)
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

        var bossAlive = HasBossAlive(in worldView, boss.PrimaryDataId, ctx.HasNearbyHostiles);
        if (bossAlive)
        {
            _targetSelector?.SetTimelineAutoTargetSuspended(false, phaseBound: false);
            if (_combatRoutine is not null)
                _combatRoutine.IsProactiveAttackEnabled = true;

            _watchdog.Reset(ctx.PlayerPosition, nowSec);
            _state = DungeonFlowState.InBossFight;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        AdvanceFlowToNodeId(boss.NextNodeId, ctx.PlayerPosition, nowSec);
        return BuildOutput(MacroMovementRequest.None, default);
    }

    private DungeonFlowStepOutput ExecuteTransitionNode(
        in DungeonFlowFrameContext ctx,
        in DungeonFlowWorldView worldView,
        TransitionNode transition,
        float nowSec)
    {
        if (float.IsNegativeInfinity(_transitionStartSec))
            _transitionStartSec = nowSec;

        if (transition.ExpectedTargetPos != default
            && HorizontalDistance(ctx.PlayerPosition, transition.ExpectedTargetPos) <= 4.0f)
        {
            AdvanceFlowToNodeId(transition.NextNodeId, ctx.PlayerPosition, nowSec);
            return BuildOutput(MacroMovementRequest.None, default);
        }

        if ((nowSec - _transitionStartSec) >= transition.TimeoutSec)
        {
            AdvanceFlowToNodeId(transition.NextNodeId, ctx.PlayerPosition, nowSec);
            return BuildOutput(MacroMovementRequest.None, default);
        }

        if (transition.TransitionKind == TransitionKind.ReturnSpell)
        {
            _macroNav.Stop();
            _state = DungeonFlowState.Interacting;
            return BuildOutput(MacroMovementRequest.None, default);
        }

        if (HorizontalDistance(ctx.PlayerPosition, transition.TargetPos) > InteractApproachDistanceYalms)
        {
            _state = DungeonFlowState.AdvancingCheckpoint;
            var approach = EnsureMacroNavigationTo(ctx.PlayerPosition, transition.TargetPos, InteractApproachDistanceYalms * 0.75f);
            var stuck = EvaluateWatchdog(ctx.PlayerPosition, transition.TargetPos - ctx.PlayerPosition, isSupposedToMove: true, nowSec);
            return BuildOutput(approach, stuck);
        }

        _macroNav.Stop();
        if (transition.InteractDataId != 0u
            && TryFindInteractTarget(transition.InteractDataId, 0UL, ctx.PlayerPosition, in worldView, out var entityId, out _))
        {
            _state = DungeonFlowState.Interacting;
            if (_prepAndRecovery.TryConsumeHumanJitterSlot() && _worldInteraction.TryInteract(entityId))
            {
                if (transition.ExpectedTargetPos == default)
                    AdvanceFlowToNodeId(transition.NextNodeId, ctx.PlayerPosition, nowSec);
            }

            return BuildOutput(MacroMovementRequest.None, default);
        }

        if (transition.ExpectedTargetPos == default)
            AdvanceFlowToNodeId(transition.NextNodeId, ctx.PlayerPosition, nowSec);

        return BuildOutput(MacroMovementRequest.None, default);
    }

    private void AdvanceFlowToNodeId(string nextNodeId, Vector3 playerPos, float nowSec)
    {
        var prevNodeId = CurrentNodeId;
        var prevNodeKind = ResolveCurrentNodeKindName();
        _arrivedAtCurrentCheckpoint = false;
        _currentPullWaypointIndex = 0;
        _awaitingYesNoConfirm = false;
        _currentInteractAttempts = 0;
        _partyWaitStartSec = float.NegativeInfinity;
        _transitionStartSec = float.NegativeInfinity;
        _overrideBossModuleKey = null;
        _macroNav.Stop();
        _watchdog.Reset(playerPos, nowSec);

        if (_flowGraph is null || string.IsNullOrEmpty(nextNodeId))
        {
            _currentStepIndex = _flowGraph?.NodeCount ?? 0;
            _state = DungeonFlowState.Completed;
            if (!string.IsNullOrEmpty(prevNodeId))
                CombatLog.TrustFlowNode(prevNodeId, prevNodeKind, "completed", src: nameof(DungeonFlowEngine));
            return;
        }

        var nextIdx = _flowGraph.FindNodeIndex(nextNodeId);
        if (nextIdx < 0)
        {
            _currentStepIndex = _flowGraph.NodeCount;
            _state = DungeonFlowState.Completed;
            if (!string.IsNullOrEmpty(prevNodeId))
                CombatLog.TrustFlowNode(prevNodeId, prevNodeKind, "completed", src: nameof(DungeonFlowEngine));
            return;
        }

        _currentStepIndex = nextIdx;
        _state = DungeonFlowState.AdvancingCheckpoint;
        var nextNode = _flowGraph.Nodes[nextIdx];
        if (!string.IsNullOrEmpty(prevNodeId))
            CombatLog.TrustFlowNode(prevNodeId, prevNodeKind, "completed", nextNodeId: nextNode.NodeId, src: nameof(DungeonFlowEngine));
        CombatLog.TrustFlowNode(nextNode.NodeId, nextNode.Kind.ToString(), "entered", src: nameof(DungeonFlowEngine));
    }

    private string ResolveCurrentNodeKindName()
    {
        if (_flowGraph is not null && (uint)_currentStepIndex < (uint)_flowGraph.NodeCount)
            return _flowGraph.Nodes[_currentStepIndex].Kind.ToString();
        if (_manifest is not null && (uint)_currentStepIndex < (uint)_manifest.Checkpoints.Count)
            return _manifest.Checkpoints[_currentStepIndex].Kind.ToString();
        return "Unknown";
    }

    private bool TryFindInteractTarget(
        uint targetDataId,
        ulong targetEntityId,
        Vector3 playerPos,
        in DungeonFlowWorldView worldView,
        out ulong entityId,
        out Vector3 pos)
    {
        // 1. 优先查底层世界交互接口（带精确 IsInteractable 标志）。
        var count = _worldInteraction.CopyInteractables(_interactableScratch, maxDistanceYalms: 40f);
        var bestIdx = -1;
        var bestDistSq = float.PositiveInfinity;

        for (var i = 0; i < count; i++)
        {
            ref readonly var item = ref _interactableScratch[i];
            if (!item.IsInteractable || item.Kind == WorldInteractableKind.Treasure)
                continue;
            if (targetEntityId != 0UL && item.EntityId != targetEntityId)
                continue;
            if (targetDataId != 0u && item.DataId != targetDataId)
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
            entityId = _interactableScratch[bestIdx].EntityId;
            pos = _interactableScratch[bestIdx].PositionYalms;
            return true;
        }

        // 2. 回退查 NearbyActors（用于远距离 EventObj 定位，靠近后再由 worldInteraction 交互）。
        if (targetDataId != 0u && worldView.TryFindNearestActorByDataId(targetDataId, out var actor))
        {
            entityId = actor.EntityId;
            pos = actor.PositionYalms;
            return true;
        }

        if (targetEntityId != 0UL)
        {
            for (var i = 0; i < worldView.NearbyActors.Length; i++)
            {
                if (worldView.NearbyActors[i].EntityId == targetEntityId)
                {
                    entityId = worldView.NearbyActors[i].EntityId;
                    pos = worldView.NearbyActors[i].PositionYalms;
                    return true;
                }
            }
        }

        entityId = 0UL;
        pos = default;
        return false;
    }

    private static bool HasHostileTargetingPlayer(in DungeonFlowWorldView worldView)
    {
        var selfId = worldView.Player.EntityId;
        if (selfId == 0UL)
            return false;

        for (var i = 0; i < worldView.NearbyActors.Length; i++)
        {
            var a = worldView.NearbyActors[i];
            if (a.IsHostile && !a.IsDead && a.TargetId == selfId)
                return true;
        }
        return false;
    }

    private static bool HasHostilesWithinRadius(in DungeonFlowWorldView worldView, Vector3 center, float radiusYalms)
    {
        var rSq = radiusYalms * radiusYalms;
        for (var i = 0; i < worldView.NearbyActors.Length; i++)
        {
            var a = worldView.NearbyActors[i];
            if (!a.IsHostile || a.IsDead || !a.IsTargetable)
                continue;
            if (HorizontalDistanceSquared(a.PositionYalms, center) <= rSq)
                return true;
        }
        return false;
    }

    private static bool HasBossAlive(in DungeonFlowWorldView worldView, uint primaryDataId, bool fallbackNearbyHostiles)
    {
        if (worldView.NearbyActors.Length == 0)
            return fallbackNearbyHostiles;

        for (var i = 0; i < worldView.NearbyActors.Length; i++)
        {
            var a = worldView.NearbyActors[i];
            if (a.IsDead)
                continue;
            if (primaryDataId != 0u)
            {
                if (a.DataId == primaryDataId)
                    return true;
            }
            else if (a.IsHostile && a.IsTargetable)
            {
                return true;
            }
        }
        return false;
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
