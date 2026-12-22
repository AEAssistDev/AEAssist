using System.Numerics;

namespace AEAssist4.DutyFlow;

/// <summary>
/// 单一纯 JSON 数据驱动副本流程状态机：
/// <c>Idle -> RunningNode -> CombatHold -> Interacting -> WaitingTransition -> Completed / Failed</c>。
/// 通过 <see cref="IDutyFlowPort"/> 与宿主完全解耦，零后台线程、零全局静态状态、零假成功回退。
/// </summary>
public sealed class DutyFlowEngine
{
    private const float SprintRequestDistanceYalms = 18f;
    private const float DeathReturnArrivalYalms = 2.5f;
    private const float DefaultInteractRetryIntervalSec = 0.5f;

    private readonly IDutyFlowPort _port;
    private readonly StuckWatchdog _watchdog;

    private DutyFlowDocument? _document;
    private Dictionary<string, int>? _nodeIndexById;
    private DutyFlowRoleProfile? _roleProfile;
    private DutyFlowState _state = DutyFlowState.Idle;
    private DutyFlowFailureReason _failureReason;
    private string _failureDetail = string.Empty;

    private int _nodeIndex;
    private int _waypointIndex;
    private bool _arrivedAtNode;
    private bool _bossEngaged;
    private bool _recoveringFromDeath;
    private Vector3? _lastReachedAnchorPos;

    private ulong _activeInteractGameObjectId;
    private bool _interactSubmitted;
    private bool _awaitingYesNoConfirm;
    private float _interactStartSec = float.NegativeInfinity;
    private float _lastInteractAttemptSec = float.NegativeInfinity;

    private bool _transitionSubmitted;
    private float _transitionStartSec = float.NegativeInfinity;
    private uint _transitionStartTerritoryId;
    private Vector3 _transitionStartPos;

    private float _waitStartSec = float.NegativeInfinity;
    private uint _waitStartTerritoryId;

    private bool _lastCombatActive;
    private bool _lastSuspendAutoTarget;

    /// <summary>构造副本流程状态机。</summary>
    public DutyFlowEngine(IDutyFlowPort port, StuckWatchdog? watchdog = null)
    {
        _port = port ?? throw new ArgumentNullException(nameof(port));
        _watchdog = watchdog ?? new StuckWatchdog();
    }

    /// <summary>当前装载的流程文档（停止或重置后必为 <c>null</c>）。</summary>
    public DutyFlowDocument? ActiveDocument => _document;

    /// <summary>当前生效的职能行为配置（停止或重置后必为 <c>null</c>）。</summary>
    public DutyFlowRoleProfile? ActiveRoleProfile => _roleProfile;

    /// <summary>当前状态。</summary>
    public DutyFlowState State => _state;

    /// <summary>当前节点下标（0 基）。</summary>
    public int CurrentNodeIndex => _nodeIndex;

    /// <summary>节点总数。</summary>
    public int TotalNodes => _document?.Nodes.Count ?? 0;

    /// <summary>当前失败原因。</summary>
    public DutyFlowFailureReason FailureReason => _failureReason;

    /// <summary>当前失败详情文本。</summary>
    public string FailureDetail => _failureDetail;

    /// <summary>当前节点 ID（无活跃文档时为空串）。</summary>
    public string CurrentNodeId =>
        _document is not null && (uint)_nodeIndex < (uint)_document.Nodes.Count
            ? _document.Nodes[_nodeIndex].Id
            : string.Empty;

    /// <summary>当前生效的 Boss 场地边界（非 Boss 节点为无边界）。</summary>
    public DutyFlowArenaBounds ActiveArenaBounds
    {
        get
        {
            if (_document is null || (uint)_nodeIndex >= (uint)_document.Nodes.Count)
                return DutyFlowArenaBounds.Unbounded;

            var node = _document.Nodes[_nodeIndex];
            return node.Kind == DutyFlowNodeKind.BossArena && node.ArenaBounds is not null
                ? node.ArenaBounds
                : DutyFlowArenaBounds.Unbounded;
        }
    }

    /// <summary>校验并启动指定流程文档。</summary>
    public DutyFlowValidationResult Start(
        DutyFlowDocument document,
        DutyFlowRoleCategory playerRole,
        Vector3 initialPlayerPos,
        float nowSec)
    {
        ArgumentNullException.ThrowIfNull(document);

        var validation = DutyFlowValidator.Validate(document);
        if (!validation.IsValid)
        {
            ClearAllState();
            _state = DutyFlowState.Failed;
            _failureReason = DutyFlowFailureReason.ValidationFailed;
            _failureDetail = validation.Issues.Count > 0 ? validation.Issues[0].Message : "Validation failed.";
            return validation;
        }

        ClearAllState();
        _document = document;
        _nodeIndexById = new Dictionary<string, int>(document.Nodes.Count, StringComparer.Ordinal);
        for (var i = 0; i < document.Nodes.Count; i++)
            _nodeIndexById[document.Nodes[i].Id] = i;

        _roleProfile = document.ResolveRoleProfile(playerRole);
        _lastReachedAnchorPos = initialPlayerPos;
        _nodeIndex = 0;
        _watchdog.Reset(initialPlayerPos, nowSec);
        SetState(DutyFlowState.RunningNode);
        return validation;
    }

    /// <summary>停止流程并彻底清空全部活跃文档、节点、交互与回调状态引用（零滞留）。</summary>
    public void Stop()
    {
        ClearAllState();
        _port.StopMove();
        ApplyCombatState(active: false, suspendAutoTarget: false);
    }

    /// <summary>重置流程引擎至 <see cref="DutyFlowState.Idle"/> 并释放全部引用。</summary>
    public void Reset() => Stop();

    /// <summary>跳转至指定节点下标并重置本节点执行状态。</summary>
    public bool JumpToNode(int nodeIndex, Vector3 currentPlayerPos, float nowSec)
    {
        if (_document is null || (uint)nodeIndex >= (uint)_document.Nodes.Count)
        {
            _failureReason = DutyFlowFailureReason.InvalidNodeIndex;
            _failureDetail = $"Node index {nodeIndex} is out of range.";
            return false;
        }

        _port.StopMove();
        ResetPerNodeState();
        _nodeIndex = nodeIndex;
        _failureReason = DutyFlowFailureReason.None;
        _failureDetail = string.Empty;
        _watchdog.Reset(currentPlayerPos, nowSec);
        SetState(DutyFlowState.RunningNode);
        return true;
    }

    /// <summary>按帧被动推进单一状态机。</summary>
    public DutyFlowStepResult Tick(in DutyFlowContext ctx)
    {
        if (_state is DutyFlowState.Idle or DutyFlowState.Completed or DutyFlowState.Failed)
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: _state == DutyFlowState.Failed && _failureReason is DutyFlowFailureReason.StuckAbort or DutyFlowFailureReason.ForcedAbort);

        if (_document is null)
            return Fail(DutyFlowFailureReason.NoActiveDocument, "No active DutyFlowDocument loaded.", abortDuty: false);

        if (ctx.ForceAbort)
            return Fail(DutyFlowFailureReason.ForcedAbort, "Flow aborted by caller.", abortDuty: true);

        if (ctx.IsDutyOver)
        {
            _port.StopMove();
            ApplyCombatState(active: false, suspendAutoTarget: false);
            ResetPerNodeState();
            SetState(DutyFlowState.Completed);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        // 处理死亡复活与纯地面回跑（严禁瞬移）。
        if (TryHandleDeathRecovery(in ctx, out var recoveryResult))
            return recoveryResult;

        // 过场或切图读条期间暂停看门狗与移动请求（转场节点自身在 WaitingTransition 中继续检测）。
        if ((ctx.IsCutscene || ctx.IsBetweenAreas) && _state != DutyFlowState.WaitingTransition)
        {
            _port.StopMove();
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        var node = _document.Nodes[_nodeIndex];

        return node.Kind switch
        {
            DutyFlowNodeKind.PullAnchor => ExecutePullAnchor(in ctx, node),
            DutyFlowNodeKind.Interactable => ExecuteInteractable(in ctx, node),
            DutyFlowNodeKind.BossArena => ExecuteBossArena(in ctx, node),
            DutyFlowNodeKind.Shortcut => ExecuteShortcut(in ctx, node),
            DutyFlowNodeKind.Transition => ExecuteTransition(in ctx, node),
            DutyFlowNodeKind.Wait => ExecuteWait(in ctx, node),
            _ => Fail(DutyFlowFailureReason.ValidationFailed, $"Unsupported node kind '{node.Kind}'.", abortDuty: false)
        };
    }

    private DutyFlowStepResult ExecutePullAnchor(in DutyFlowContext ctx, DutyFlowNode node)
    {
        var profile = _roleProfile ?? DutyFlowRoleProfile.CreateDefault(ctx.PlayerRole);

        // 若有敌对存活或已在战斗中，保持 CombatHold 协同 ACR 输出清怪。
        if (ctx.InCombat || HasHostileWithin(in ctx, node.Position.ToVector3(), node.ClearRadiusYalms))
        {
            _port.StopMove();
            ApplyCombatState(active: true, suspendAutoTarget: false);
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
            SetState(DutyFlowState.CombatHold);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        // 若需等待治疗回蓝或远离治疗超过牵引距离，暂缓推进。
        if (TryGetHealer(in ctx, out var healer))
        {
            var healerDistSq = HorizontalDistanceSquared(ctx.PlayerPosition, healer.Position);
            if (healer.MpRatio < profile.WaitForHealerMpRatio
                || healerDistSq > profile.MaxHealerDistanceYalms * profile.MaxHealerDistanceYalms)
            {
                _port.StopMove();
                ApplyCombatState(active: false, suspendAutoTarget: false);
                _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
                SetState(DutyFlowState.RunningNode);
                return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
            }
        }

        // 依次走完 Waypoints 后再走 node.Position。
        var target = _waypointIndex < node.Waypoints.Count
            ? node.Waypoints[_waypointIndex].ToVector3()
            : node.Position.ToVector3();

        var distSq = HorizontalDistanceSquared(ctx.PlayerPosition, target);
        if (distSq <= node.ToleranceYalms * node.ToleranceYalms)
        {
            if (_waypointIndex < node.Waypoints.Count)
            {
                _waypointIndex++;
                _lastReachedAnchorPos = target;
                _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
                return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
            }

            _lastReachedAnchorPos = node.Position.ToVector3();
            _port.StopMove();
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
            AdvanceToNextNode(node, ctx.PlayerPosition, ctx.NowSec);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        ApplyCombatState(active: true, suspendAutoTarget: false);
        SetState(DutyFlowState.RunningNode);
        return IssueMoveWithWatchdog(in ctx, target, node.ToleranceYalms, requestSprint: profile.UseSprintBetweenPulls && distSq >= SprintRequestDistanceYalms * SprintRequestDistanceYalms);
    }

    private DutyFlowStepResult ExecuteInteractable(in DutyFlowContext ctx, DutyFlowNode node)
    {
        if (!node.AllowInCombat && ctx.InCombat)
        {
            _port.StopMove();
            ApplyCombatState(active: true, suspendAutoTarget: false);
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
            SetState(DutyFlowState.CombatHold);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        ApplyCombatState(active: false, suspendAutoTarget: true);

        // 若正在等待 SelectYesno 弹窗确认，严格依赖端口三态结果，绝不假成功跳过。
        if (_awaitingYesNoConfirm)
            return PollYesNoConfirmation(in ctx, node);

        // 查找真实 64 位 GameObjectId 目标。
        var anchorPos = node.Position.ToVector3();
        var hasActor = TryFindInteractTarget(in ctx, node.DataId, node.InteractableKind, anchorPos, node.SearchRadiusYalms, out var targetActor);

        var targetPos = hasActor ? targetActor.Position : anchorPos;
        var distSq = HorizontalDistanceSquared(ctx.PlayerPosition, targetPos);
        var interactDist = MathF.Max(1.0f, node.MaxInteractDistanceYalms);

        if (distSq > interactDist * interactDist)
        {
            SetState(DutyFlowState.RunningNode);
            return IssueMoveWithWatchdog(in ctx, targetPos, interactDist * 0.75f, requestSprint: distSq >= SprintRequestDistanceYalms * SprintRequestDistanceYalms);
        }

        _port.StopMove();
        _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);

        if (!hasActor || targetActor.GameObjectId == 0UL)
        {
            if (float.IsNegativeInfinity(_interactStartSec))
                _interactStartSec = ctx.NowSec;

            SetState(DutyFlowState.Interacting);
            if ((ctx.NowSec - _interactStartSec) >= node.InteractTimeoutSec)
                return Fail(DutyFlowFailureReason.InteractTargetMissing, $"Interact target DataId={node.DataId} not found before timeout.", abortDuty: false);

            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        _activeInteractGameObjectId = targetActor.GameObjectId;
        if (float.IsNegativeInfinity(_interactStartSec))
            _interactStartSec = ctx.NowSec;

        SetState(DutyFlowState.Interacting);

        if (!_interactSubmitted || (ctx.NowSec - _lastInteractAttemptSec) >= DefaultInteractRetryIntervalSec)
        {
            _lastInteractAttemptSec = ctx.NowSec;
            var res = _port.TryInteract(targetActor.GameObjectId, targetActor.DataId, node.InteractableKind);
            if (res.IsFailed)
                return Fail(DutyFlowFailureReason.InteractTimeout, res.Reason, abortDuty: false);

            if (res.IsSucceeded)
            {
                _interactSubmitted = true;
                if (node.RequiresYesNo || ctx.IsYesNoOpen)
                {
                    _awaitingYesNoConfirm = true;
                    return PollYesNoConfirmation(in ctx, node);
                }

                _lastReachedAnchorPos = targetPos;
                AdvanceToNextNode(node, ctx.PlayerPosition, ctx.NowSec);
                return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
            }
        }

        if ((ctx.NowSec - _interactStartSec) >= node.InteractTimeoutSec)
            return Fail(DutyFlowFailureReason.InteractTimeout, $"Interaction with GameObjectId={targetActor.GameObjectId} timed out.", abortDuty: false);

        return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
    }

    private DutyFlowStepResult PollYesNoConfirmation(in DutyFlowContext ctx, DutyFlowNode node, bool beginTransitionOnConfirm = false)
    {
        if (float.IsNegativeInfinity(_interactStartSec))
            _interactStartSec = ctx.NowSec;

        SetState(DutyFlowState.Interacting);
        var confirmRes = _port.TryConfirmSelectYesNo(accept: true);
        if (confirmRes.IsSucceeded)
        {
            _awaitingYesNoConfirm = false;
            if (beginTransitionOnConfirm)
            {
                BeginTransitionWait(in ctx);
                return PollTransitionCompletion(in ctx, node);
            }

            _lastReachedAnchorPos = ctx.PlayerPosition;
            AdvanceToNextNode(node, ctx.PlayerPosition, ctx.NowSec);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        if (confirmRes.IsFailed)
        {
            var reason = confirmRes.Reason.Contains("unavailable", StringComparison.OrdinalIgnoreCase)
                ? DutyFlowFailureReason.YesNoHandlerUnavailable
                : DutyFlowFailureReason.YesNoConfirmFailed;
            return Fail(reason, confirmRes.Reason, abortDuty: false);
        }

        if ((ctx.NowSec - _interactStartSec) >= node.InteractTimeoutSec)
            return Fail(DutyFlowFailureReason.InteractTimeout, "Timed out waiting for SelectYesno confirmation.", abortDuty: false);

        return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
    }

    private DutyFlowStepResult ExecuteBossArena(in DutyFlowContext ctx, DutyFlowNode node)
    {
        var engagePos = node.Position.ToVector3();

        if (!_arrivedAtNode)
        {
            var distSq = HorizontalDistanceSquared(ctx.PlayerPosition, engagePos);
            if (distSq > node.ToleranceYalms * node.ToleranceYalms)
            {
                SetState(DutyFlowState.RunningNode);
                return IssueMoveWithWatchdog(in ctx, engagePos, node.ToleranceYalms, requestSprint: distSq >= SprintRequestDistanceYalms * SprintRequestDistanceYalms);
            }

            _arrivedAtNode = true;
            _lastReachedAnchorPos = engagePos;
            _port.StopMove();
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
        }

        if (ctx.InCombat || IsBossAlive(in ctx, node.PrimaryBossDataId))
        {
            _bossEngaged = true;
            ApplyCombatState(active: true, suspendAutoTarget: false);
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
            SetState(DutyFlowState.CombatHold);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        if (_bossEngaged && !ctx.InCombat && !IsBossAlive(in ctx, node.PrimaryBossDataId))
        {
            ApplyCombatState(active: false, suspendAutoTarget: false);
            AdvanceToNextNode(node, ctx.PlayerPosition, ctx.NowSec);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        if (node.WaitForParty && !ArePartyMembersWithin(in ctx, node.PartyGatherDistanceYalms))
        {
            if (float.IsNegativeInfinity(_waitStartSec))
                _waitStartSec = ctx.NowSec;

            SetState(DutyFlowState.WaitingTransition);
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);

            if ((ctx.NowSec - _waitStartSec) >= node.WaitTimeoutSec)
                return Fail(DutyFlowFailureReason.WaitTimeout, "Timed out waiting for party at BossArena.", abortDuty: false);

            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        // 已到达且队友已就绪，保持主动开怪并进入 CombatHold 等待进入战斗。
        ApplyCombatState(active: true, suspendAutoTarget: false);
        SetState(DutyFlowState.CombatHold);
        return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
    }

    private DutyFlowStepResult ExecuteShortcut(in DutyFlowContext ctx, DutyFlowNode node)
    {
        if (_transitionSubmitted)
            return PollTransitionCompletion(in ctx, node);

        if (_awaitingYesNoConfirm)
            return PollYesNoConfirmation(in ctx, node, beginTransitionOnConfirm: true);

        var pos = node.Position.ToVector3();
        var hasActor = TryFindInteractTarget(in ctx, node.DataId, DutyInteractableKind.Shortcut, pos, node.SearchRadiusYalms, out var shortcutActor);
        var targetPos = hasActor ? shortcutActor.Position : pos;
        var distSq = HorizontalDistanceSquared(ctx.PlayerPosition, targetPos);
        var interactDist = MathF.Max(1.0f, node.MaxInteractDistanceYalms);

        if (distSq > interactDist * interactDist)
        {
            ApplyCombatState(active: false, suspendAutoTarget: true);
            SetState(DutyFlowState.RunningNode);
            return IssueMoveWithWatchdog(in ctx, targetPos, interactDist * 0.75f, requestSprint: distSq >= SprintRequestDistanceYalms * SprintRequestDistanceYalms);
        }

        _port.StopMove();
        _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);

        if (hasActor && shortcutActor.GameObjectId != 0UL)
        {
            _activeInteractGameObjectId = shortcutActor.GameObjectId;
            if (float.IsNegativeInfinity(_interactStartSec))
                _interactStartSec = ctx.NowSec;
            SetState(DutyFlowState.Interacting);
            var res = _port.TryInteract(shortcutActor.GameObjectId, shortcutActor.DataId, DutyInteractableKind.Shortcut);
            if (res.IsWaiting)
                return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
            if (res.IsFailed)
                return Fail(DutyFlowFailureReason.TransitionTimeout, res.Reason, abortDuty: false);

            if (node.RequiresYesNo || ctx.IsYesNoOpen)
            {
                _awaitingYesNoConfirm = true;
                return PollYesNoConfirmation(in ctx, node, beginTransitionOnConfirm: true);
            }
        }

        BeginTransitionWait(in ctx);
        return PollTransitionCompletion(in ctx, node);
    }

    private DutyFlowStepResult ExecuteTransition(in DutyFlowContext ctx, DutyFlowNode node)
    {
        if (_transitionSubmitted)
            return PollTransitionCompletion(in ctx, node);

        if (node.UseReturnSpell)
        {
            _port.StopMove();
            ApplyCombatState(active: false, suspendAutoTarget: true);
            var res = _port.TryUseReturn();
            if (res.IsWaiting)
            {
                SetState(DutyFlowState.WaitingTransition);
                return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
            }
            if (res.IsFailed)
                return Fail(DutyFlowFailureReason.TransitionTimeout, res.Reason, abortDuty: false);

            BeginTransitionWait(in ctx);
            return PollTransitionCompletion(in ctx, node);
        }

        var pos = node.Position.ToVector3();
        var distSq = HorizontalDistanceSquared(ctx.PlayerPosition, pos);
        if (distSq > node.ToleranceYalms * node.ToleranceYalms)
        {
            ApplyCombatState(active: false, suspendAutoTarget: true);
            SetState(DutyFlowState.RunningNode);
            return IssueMoveWithWatchdog(in ctx, pos, node.ToleranceYalms, requestSprint: distSq >= SprintRequestDistanceYalms * SprintRequestDistanceYalms);
        }

        _port.StopMove();
        if (node.DataId != 0u && TryFindInteractTarget(in ctx, node.DataId, node.InteractableKind, pos, node.SearchRadiusYalms, out var actor))
        {
            _activeInteractGameObjectId = actor.GameObjectId;
            SetState(DutyFlowState.Interacting);
            var res = _port.TryInteract(actor.GameObjectId, actor.DataId, node.InteractableKind);
            if (res.IsWaiting)
                return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
            if (res.IsFailed)
                return Fail(DutyFlowFailureReason.TransitionTimeout, res.Reason, abortDuty: false);
        }

        BeginTransitionWait(in ctx);
        return PollTransitionCompletion(in ctx, node);
    }

    private DutyFlowStepResult PollTransitionCompletion(in DutyFlowContext ctx, DutyFlowNode node)
    {
        SetState(DutyFlowState.WaitingTransition);
        _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);

        var territoryChanged = ctx.TerritoryId != 0u && _transitionStartTerritoryId != 0u && ctx.TerritoryId != _transitionStartTerritoryId;
        var reachedDest = node.ExpectedDestination is { } dest
            && HorizontalDistanceSquared(ctx.PlayerPosition, dest.ToVector3()) <= MathF.Max(node.ToleranceYalms, 4f) * MathF.Max(node.ToleranceYalms, 4f);
        var displaced = Vector3.DistanceSquared(ctx.PlayerPosition, _transitionStartPos)
            >= node.TransitionMinDisplacementYalms * node.TransitionMinDisplacementYalms;

        if (!ctx.IsBetweenAreas && (territoryChanged || reachedDest || displaced))
        {
            _lastReachedAnchorPos = ctx.PlayerPosition;
            AdvanceToNextNode(node, ctx.PlayerPosition, ctx.NowSec);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        if ((ctx.NowSec - _transitionStartSec) >= node.TransitionTimeoutSec)
            return Fail(DutyFlowFailureReason.TransitionTimeout, $"Transition node '{node.Id}' timed out.", abortDuty: false);

        return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
    }

    private DutyFlowStepResult ExecuteWait(in DutyFlowContext ctx, DutyFlowNode node)
    {
        var pos = node.Position.ToVector3();
        if (!_arrivedAtNode && HorizontalDistanceSquared(ctx.PlayerPosition, pos) > node.ToleranceYalms * node.ToleranceYalms)
        {
            SetState(DutyFlowState.RunningNode);
            return IssueMoveWithWatchdog(in ctx, pos, node.ToleranceYalms, requestSprint: false);
        }

        if (!_arrivedAtNode)
        {
            _arrivedAtNode = true;
            _lastReachedAnchorPos = pos;
            _waitStartSec = ctx.NowSec;
            _waitStartTerritoryId = ctx.TerritoryId;
            _port.StopMove();
        }

        SetState(DutyFlowState.WaitingTransition);
        _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);

        var elapsed = ctx.NowSec - _waitStartSec;
        var satisfied = node.WaitCondition switch
        {
            DutyFlowWaitCondition.None => elapsed >= node.WaitTimeoutSec,
            DutyFlowWaitCondition.PartyGathered => ArePartyMembersWithin(in ctx, node.WaitThreshold > 0f ? node.WaitThreshold : node.PartyGatherDistanceYalms),
            DutyFlowWaitCondition.OutOfCombat => !ctx.InCombat,
            DutyFlowWaitCondition.AreaChanged => ctx.TerritoryId != _waitStartTerritoryId && !ctx.IsBetweenAreas,
            DutyFlowWaitCondition.HealerMp => !TryGetHealer(in ctx, out var h) || h.MpRatio >= node.WaitThreshold,
            DutyFlowWaitCondition.DutyStarted => ctx.IsDutyStarted,
            DutyFlowWaitCondition.ManualSignal => ctx.ManualWaitSignal,
            _ => false
        };

        if (satisfied)
        {
            AdvanceToNextNode(node, ctx.PlayerPosition, ctx.NowSec);
            return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
        }

        if (node.WaitCondition != DutyFlowWaitCondition.None && elapsed >= node.WaitTimeoutSec)
            return Fail(DutyFlowFailureReason.WaitTimeout, $"Wait node '{node.Id}' timed out waiting for {node.WaitCondition}.", abortDuty: false);

        return BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
    }

    private bool TryHandleDeathRecovery(in DutyFlowContext ctx, out DutyFlowStepResult result)
    {
        if (ctx.IsDead)
        {
            _recoveringFromDeath = true;
            _port.StopMove();
            ApplyCombatState(active: false, suspendAutoTarget: true);
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);

            if (ctx.IsRevivePromptOpen)
                _port.TryConfirmRevive();

            SetState(DutyFlowState.WaitingTransition);
            result = BuildResult(DutyFlowMoveRequest.None, default, shouldAbort: false);
            return true;
        }

        if (!_recoveringFromDeath)
        {
            result = default;
            return false;
        }

        if (_lastReachedAnchorPos is not { } returnPos)
        {
            _recoveringFromDeath = false;
            result = default;
            return false;
        }

        if (HorizontalDistanceSquared(ctx.PlayerPosition, returnPos) <= DeathReturnArrivalYalms * DeathReturnArrivalYalms)
        {
            _recoveringFromDeath = false;
            _port.StopMove();
            _watchdog.Reset(ctx.PlayerPosition, ctx.NowSec);
            result = default;
            return false;
        }

        SetState(DutyFlowState.RunningNode);
        result = IssueMoveWithWatchdog(in ctx, returnPos, DeathReturnArrivalYalms * 0.8f, requestSprint: true);
        return true;
    }

    private DutyFlowStepResult IssueMoveWithWatchdog(in DutyFlowContext ctx, Vector3 target, float stopDist, bool requestSprint)
    {
        var stuck = _watchdog.Evaluate(ctx.PlayerPosition, target - ctx.PlayerPosition, isSupposedToMove: true, ctx.NowSec);
        if (stuck.ShouldAbortDuty)
            return Fail(DutyFlowFailureReason.StuckAbort, $"Watchdog aborted after {stuck.StuckDurationSec:F1}s stuck.", abortDuty: true, stuck: stuck);

        var move = new DutyFlowMoveRequest(
            IsActive: true,
            TargetPosition: target,
            StopDistanceYalms: stopDist,
            RequestSprint: requestSprint,
            ShouldJump: stuck.ShouldJump,
            DeflectDirectionXZ: stuck.ShouldDeflect ? stuck.DeflectDirectionXZ : Vector2.Zero,
            ShouldReplan: stuck.ShouldReplan);

        _port.RequestMove(in move);
        return BuildResult(move, stuck, shouldAbort: false);
    }

    private void BeginTransitionWait(in DutyFlowContext ctx)
    {
        _transitionSubmitted = true;
        _transitionStartSec = ctx.NowSec;
        _transitionStartTerritoryId = ctx.TerritoryId;
        _transitionStartPos = ctx.PlayerPosition;
        SetState(DutyFlowState.WaitingTransition);
    }

    private void AdvanceToNextNode(DutyFlowNode currentNode, Vector3 currentPos, float nowSec)
    {
        ResetPerNodeState();
        _watchdog.Reset(currentPos, nowSec);

        if (_document is null)
        {
            SetState(DutyFlowState.Completed);
            return;
        }

        int nextIndex;
        if (!string.IsNullOrWhiteSpace(currentNode.NextNodeId)
            && _nodeIndexById is not null
            && _nodeIndexById.TryGetValue(currentNode.NextNodeId, out var explicitIdx))
        {
            nextIndex = explicitIdx;
        }
        else
        {
            nextIndex = _nodeIndex + 1;
        }

        if (nextIndex >= _document.Nodes.Count)
        {
            _port.StopMove();
            ApplyCombatState(active: false, suspendAutoTarget: false);
            SetState(DutyFlowState.Completed);
            return;
        }

        _nodeIndex = nextIndex;
        SetState(DutyFlowState.RunningNode);
    }

    private DutyFlowStepResult Fail(
        DutyFlowFailureReason reason,
        string detail,
        bool abortDuty,
        StuckRecoveryDecision stuck = default)
    {
        _port.StopMove();
        ApplyCombatState(active: false, suspendAutoTarget: false);
        _failureReason = reason;
        _failureDetail = detail;
        SetState(DutyFlowState.Failed);
        return BuildResult(DutyFlowMoveRequest.None, stuck, shouldAbort: abortDuty);
    }

    private void ClearAllState()
    {
        _document = null;
        _nodeIndexById = null;
        _roleProfile = null;
        _state = DutyFlowState.Idle;
        _failureReason = DutyFlowFailureReason.None;
        _failureDetail = string.Empty;
        _nodeIndex = 0;
        _recoveringFromDeath = false;
        _lastReachedAnchorPos = null;
        ResetPerNodeState();
        _watchdog.Clear();
    }

    private void ResetPerNodeState()
    {
        _waypointIndex = 0;
        _arrivedAtNode = false;
        _bossEngaged = false;
        _activeInteractGameObjectId = 0UL;
        _interactSubmitted = false;
        _awaitingYesNoConfirm = false;
        _interactStartSec = float.NegativeInfinity;
        _lastInteractAttemptSec = float.NegativeInfinity;
        _transitionSubmitted = false;
        _transitionStartSec = float.NegativeInfinity;
        _transitionStartTerritoryId = 0u;
        _transitionStartPos = Vector3.Zero;
        _waitStartSec = float.NegativeInfinity;
        _waitStartTerritoryId = 0u;
    }

    private void SetState(DutyFlowState next)
    {
        var changed = _state != next;
        _state = next;
        if (changed && _document is not null && (uint)_nodeIndex < (uint)_document.Nodes.Count)
        {
            var node = _document.Nodes[_nodeIndex];
            _port.OnNodeChanged(_nodeIndex, node.Id, node.Kind, next);
        }
    }

    private void ApplyCombatState(bool active, bool suspendAutoTarget)
    {
        if (_lastCombatActive == active && _lastSuspendAutoTarget == suspendAutoTarget)
            return;

        _lastCombatActive = active;
        _lastSuspendAutoTarget = suspendAutoTarget;
        _port.SetCombatActive(active, suspendAutoTarget);
    }

    private DutyFlowStepResult BuildResult(in DutyFlowMoveRequest move, in StuckRecoveryDecision stuck, bool shouldAbort)
    {
        var nodeId = string.Empty;
        var kind = DutyFlowNodeKind.PullAnchor;
        var total = 0;
        if (_document is not null)
        {
            total = _document.Nodes.Count;
            if ((uint)_nodeIndex < (uint)total)
            {
                nodeId = _document.Nodes[_nodeIndex].Id;
                kind = _document.Nodes[_nodeIndex].Kind;
            }
        }

        return new DutyFlowStepResult(
            _state,
            _nodeIndex,
            total,
            nodeId,
            kind,
            _failureReason,
            _failureDetail,
            move,
            ActiveArenaBounds,
            stuck,
            shouldAbort,
            _awaitingYesNoConfirm,
            _activeInteractGameObjectId);
    }

    private static bool TryFindInteractTarget(
        in DutyFlowContext ctx,
        uint dataId,
        DutyInteractableKind preferredKind,
        Vector3 anchorPos,
        float searchRadiusYalms,
        out DutyFlowActor found)
    {
        var span = ctx.NearbyActors.Span;
        var maxDistSq = MathF.Max(1f, searchRadiusYalms);
        maxDistSq *= maxDistSq;
        var bestDistSq = float.MaxValue;
        var hasFound = false;
        found = default;

        for (var i = 0; i < span.Length; i++)
        {
            ref readonly var actor = ref span[i];
            if (!actor.IsInteractable || actor.GameObjectId == 0UL)
                continue;

            var matches = dataId != 0u
                ? actor.DataId == dataId
                : MatchesInteractableKind(actor.Kind, preferredKind);
            if (!matches)
                continue;

            var dSq = HorizontalDistanceSquared(anchorPos, actor.Position);
            if (dSq <= maxDistSq && dSq < bestDistSq)
            {
                bestDistSq = dSq;
                found = actor;
                hasFound = true;
            }
        }

        return hasFound;
    }

    private static bool MatchesInteractableKind(DutyFlowActorKind actorKind, DutyInteractableKind kind) => kind switch
    {
        DutyInteractableKind.Npc => actorKind == DutyFlowActorKind.Npc,
        DutyInteractableKind.Chest => actorKind == DutyFlowActorKind.Chest,
        DutyInteractableKind.Shortcut => actorKind is DutyFlowActorKind.Shortcut or DutyFlowActorKind.Interactable,
        _ => actorKind is DutyFlowActorKind.Interactable or DutyFlowActorKind.Npc or DutyFlowActorKind.Chest or DutyFlowActorKind.Shortcut
    };

    private static bool HasHostileWithin(in DutyFlowContext ctx, Vector3 center, float radiusYalms)
    {
        var span = ctx.NearbyActors.Span;
        var rSq = MathF.Max(1f, radiusYalms);
        rSq *= rSq;
        for (var i = 0; i < span.Length; i++)
        {
            ref readonly var actor = ref span[i];
            if (!actor.IsHostile || actor.IsDead)
                continue;
            if (HorizontalDistanceSquared(center, actor.Position) <= rSq)
                return true;
        }

        return false;
    }

    private static bool IsBossAlive(in DutyFlowContext ctx, uint primaryBossDataId)
    {
        if (primaryBossDataId == 0u)
            return false;

        var span = ctx.NearbyActors.Span;
        for (var i = 0; i < span.Length; i++)
        {
            ref readonly var actor = ref span[i];
            if (actor.DataId == primaryBossDataId && !actor.IsDead && actor.IsHostile)
                return true;
        }

        return false;
    }

    private static bool TryGetHealer(in DutyFlowContext ctx, out DutyFlowActor healer)
    {
        var span = ctx.PartyActors.Span;
        for (var i = 0; i < span.Length; i++)
        {
            ref readonly var m = ref span[i];
            if (m.Role == DutyFlowRoleCategory.Healer && !m.IsDead)
            {
                healer = m;
                return true;
            }
        }

        healer = default;
        return false;
    }

    private static bool ArePartyMembersWithin(in DutyFlowContext ctx, float maxDistYalms)
    {
        var span = ctx.PartyActors.Span;
        var rSq = MathF.Max(1f, maxDistYalms);
        rSq *= rSq;
        for (var i = 0; i < span.Length; i++)
        {
            ref readonly var m = ref span[i];
            if (m.IsDead || m.GameObjectId == ctx.PlayerGameObjectId)
                continue;

            if (HorizontalDistanceSquared(ctx.PlayerPosition, m.Position) > rSq)
                return false;
        }

        return true;
    }

    private static float HorizontalDistanceSquared(Vector3 a, Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return (dx * dx) + (dz * dz);
    }
}
