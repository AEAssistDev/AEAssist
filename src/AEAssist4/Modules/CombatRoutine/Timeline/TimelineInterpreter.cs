using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using AEAssist4.Timeline.Scripting;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 阶段感知职业时间轴执行引擎：
/// 发布时将 <see cref="TimelineCompiledJobPlan"/> 按阶段分桶预编译为扁平数组，
/// 稳态 <see cref="Tick"/> 零托管堆分配；战斗相关时启动，脱战或切换会话自动复位。
/// </summary>
[Service]
public sealed class TimelineInterpreter(
    int watchCapacity = TimelineLimits.WatchCapacity,
    int actionCapacity = TimelineLimits.ActionCapacity,
    int stateCapacity = TimelineLimits.StateCapacity)
{
    private readonly int _watchCapacity = watchCapacity > 0 ? watchCapacity : TimelineLimits.WatchCapacity;
    private readonly int _actionCapacity = actionCapacity > 0 ? actionCapacity : TimelineLimits.ActionCapacity;
    private readonly int _stateCapacity = stateCapacity > 0 ? stateCapacity : TimelineLimits.StateCapacity;

    // 预编译监听项与阶段分桶（Publish 时一次性构造，稳态 Tick 只读数组下标）。
    private bool _hasPublication;
    private bool _hasPhaseGraph;
    private TimelineCompiledWatch[] _watches = [];
    private TimelineTriggerAction?[] _prebuiltActions = [];
    private Dictionary<string, int[]> _phaseWatchBuckets = new(StringComparer.Ordinal);
    private int[] _wildcardWatchIndices = [];

    private Dictionary<string, TimelineDeclaredBurstWindow[]> _phaseBurstBuckets = new(StringComparer.Ordinal);
    private TimelineDeclaredBurstWindow[] _wildcardBurstWindows = [];

    private TimelineDeclaredFlag[] _flags = [];
    private TimelineDeclaredInt[] _ints = [];

    // 监听项运行态（与 _watches 等长）。
    private bool[] _watchCompletedThisVisit = [];
    private bool[] _watchPrevConditionMet = [];
    private int[] _watchMatchCountThisVisit = [];
    private bool[] _watchPollingActive = [];

    // 在途命令确认槽位（固定容量，零分配）。
    private readonly PendingConfirmSlot[] _pendingConfirms = new PendingConfirmSlot[TimelineLimits.PendingConfirmCapacity];

    // Boss 读条边沿跟踪集合（双缓冲交换，稳态零分配）。
    private HashSet<(ulong ActorObjectId, uint ActionId)> _prevBossCasts = new(64);
    private HashSet<(ulong ActorObjectId, uint ActionId)> _currBossCasts = new(64);

    // 派发缓冲：按 _actionCapacity 预分配，计数消费。
    private TimelineTriggerAction[] _dispatched = [];
    private int _dispatchedCount;

    // 声明标志/整数镜像（供 RotationFactStore.TryGet、EncounterPhaseTracker 与诊断读取）。
    private readonly Dictionary<string, TimelineValue> _variableValues = new(StringComparer.Ordinal);

    private PackageSessionKey _ownerSessionKey;
    private bool _paused;
    private bool _running;
    private bool _combatStarted;
    private long _combatStartMs;
    private bool _hadCombatPhaseEntry;
    private int _lastObservedTransitionCount;
    private ulong _lastRuntimeSessionId;
    private long _runGeneration;

    // 动态 HoldBurst 租约状态。
    private bool _dynamicHoldActive;
    private long _dynamicHoldDeadlineMs;
    private bool _dynamicHoldPhaseBound;
    private int _dynamicHoldEntryTransitionCount;

    private readonly EncounterPhaseTracker _phaseTracker = new();

    /// <summary>当前阶段状态机快照。</summary>
    public TimelinePhaseState PhaseState => _phaseTracker.CurrentState;

    /// <summary>向内部阶段追踪器投递台词文本线索，供 <see cref="TimelinePhaseTriggerKind.VoiceLine"/> 匹配。</summary>
    public void NotifyVoiceLine(string text) => _phaseTracker.NotifyVoiceLine(text);

    /// <summary>当前 run 的标志与整数只读镜像视图（供 <see cref="RotationFactStore"/> 与诊断读取）。</summary>
    public IReadOnlyDictionary<string, TimelineValue> Variables => _variableValues;

    /// <summary>当前 run 的 generation：随 <see cref="ResetRun"/> 递增，供 <see cref="RotationFactStore"/> 隔离跨战斗命名事实。</summary>
    public long RunGeneration => _runGeneration;

    /// <summary>本帧是否存在由脚本/时间轴持有的爆发暂缓（动态 <c>HoldBurst</c> 租约或静态阶段禁止爆发窗）。</summary>
    public bool ScopeHoldsBurst { get; private set; }

    /// <summary>本场成功等到新动作确认的次数。</summary>
    public int Confirmations { get; private set; }

    /// <summary>本场因超时退出的确认或动态爆发暂缓次数，不计入成功确认。</summary>
    public int ScopeTimeouts { get; private set; }

    /// <summary>
    /// 本场因阶段代次（<see cref="TimelinePhaseState.TransitionCount"/>）变化而提前结束的 phaseBound 确认或爆发暂缓次数。
    /// 与 <see cref="ScopeTimeouts"/> 分开计数：同一个绑定只会落入其中一种终态。
    /// </summary>
    public int PhaseBoundScopeExits { get; private set; }

    /// <summary>显式命令带 <c>.Confirm</c> 但在收到确认之前超时的次数。</summary>
    public int UnconfirmedCommands { get; private set; }

    /// <summary>
    /// 本场确认等待的起点已被执行历史截断覆盖、查不到确认也无法证明其未发生的次数。
    /// 不计入成功确认，也不计入普通未确认；同一次等待之后拿到可证明的确认时撤销本计数。
    /// </summary>
    public int UndecidableConfirmations { get; private set; }

    /// <summary>原子发布一份时间轴（校验所有者、容量、结构与阶段绑定合法性；失败时完整保留上一份发布）。</summary>
    public TimelineRejectionReason Publish(TimelinePublication publication, PackageSessionKey currentSessionKey)
    {
        ArgumentNullException.ThrowIfNull(publication);

        if (publication.OwnerSessionKey != currentSessionKey)
            return TimelineRejectionReason.StaleOwner;

        var schedule = publication.Schedule;
        var hasPhaseGraph = schedule?.PhaseGraph is not null;
        var jobPlan = publication.JobPlan;

        if (jobPlan is null)
        {
            _hasPublication = true;
            _hasPhaseGraph = hasPhaseGraph;
            _watches = [];
            _prebuiltActions = [];
            _phaseWatchBuckets = new Dictionary<string, int[]>(StringComparer.Ordinal);
            _wildcardWatchIndices = [];
            _phaseBurstBuckets = new Dictionary<string, TimelineDeclaredBurstWindow[]>(StringComparer.Ordinal);
            _wildcardBurstWindows = [];
            _flags = [];
            _ints = [];
            _watchCompletedThisVisit = [];
            _watchPrevConditionMet = [];
            _watchMatchCountThisVisit = [];
            _watchPollingActive = [];
            _dispatched = new TimelineTriggerAction[_actionCapacity];
            _ownerSessionKey = currentSessionKey;
            _phaseTracker.SetGraph(schedule?.PhaseGraph);
            ResetRun();
            return TimelineRejectionReason.None;
        }

        if (jobPlan.Watches.Count > _watchCapacity
            || jobPlan.Flags.Count + jobPlan.Ints.Count > _stateCapacity)
        {
            return TimelineRejectionReason.CapacityExceeded;
        }

        var actionWatchCount = 0;
        for (var i = 0; i < jobPlan.Watches.Count; i++)
        {
            if (jobPlan.Watches[i].ActionKind is TimelineWatchActionKind.Command
                or TimelineWatchActionKind.Mutation
                or TimelineWatchActionKind.Hotkey)
            {
                actionWatchCount++;
            }
        }
        if (actionWatchCount > _actionCapacity)
            return TimelineRejectionReason.CapacityExceeded;

        if (!ValidateStateDeclarations(jobPlan.Flags, jobPlan.Ints))
            return TimelineRejectionReason.InvalidValue;

        if (!ValidateBurstWindows(jobPlan.PhaseBurstWindows))
            return TimelineRejectionReason.InvalidValue;

        var compiledWatches = new TimelineCompiledWatch[jobPlan.Watches.Count];
        var prebuiltActions = new TimelineTriggerAction?[jobPlan.Watches.Count];
        for (var i = 0; i < jobPlan.Watches.Count; i++)
        {
            var w = jobPlan.Watches[i];
            if (!ValidateWatch(w, hasPhaseGraph))
                return TimelineRejectionReason.InvalidValue;

            compiledWatches[i] = w;
            prebuiltActions[i] = BuildPrebuiltAction(w);
        }

        var phaseWatchBuckets = BuildPhaseWatchBuckets(compiledWatches, schedule?.PhaseGraph, out var wildcardWatches);
        var phaseBurstBuckets = BuildPhaseBurstBuckets(jobPlan.PhaseBurstWindows, schedule?.PhaseGraph, out var wildcardBursts);

        // 所有校验与预编译均已通过：执行原子切换。
        _hasPublication = true;
        _hasPhaseGraph = hasPhaseGraph;
        _watches = compiledWatches;
        _prebuiltActions = prebuiltActions;
        _phaseWatchBuckets = phaseWatchBuckets;
        _wildcardWatchIndices = wildcardWatches;
        _phaseBurstBuckets = phaseBurstBuckets;
        _wildcardBurstWindows = wildcardBursts;
        _flags = jobPlan.Flags.ToArray();
        _ints = jobPlan.Ints.ToArray();
        _watchCompletedThisVisit = new bool[compiledWatches.Length];
        _watchPrevConditionMet = new bool[compiledWatches.Length];
        _watchMatchCountThisVisit = new int[compiledWatches.Length];
        _watchPollingActive = new bool[compiledWatches.Length];
        _dispatched = new TimelineTriggerAction[_actionCapacity];
        _ownerSessionKey = currentSessionKey;
        _phaseTracker.SetGraph(schedule?.PhaseGraph);
        ResetRun();
        return TimelineRejectionReason.None;
    }

    /// <summary>卸载当前已发布的时间轴计划与状态，并通过 <see cref="ResetRun"/> 复位运行态与 generation。</summary>
    public void Clear()
    {
        _hasPublication = false;
        _hasPhaseGraph = false;
        _watches = [];
        _prebuiltActions = [];
        _phaseWatchBuckets = new Dictionary<string, int[]>(StringComparer.Ordinal);
        _wildcardWatchIndices = [];
        _phaseBurstBuckets = new Dictionary<string, TimelineDeclaredBurstWindow[]>(StringComparer.Ordinal);
        _wildcardBurstWindows = [];
        _flags = [];
        _ints = [];
        _watchCompletedThisVisit = [];
        _watchPrevConditionMet = [];
        _watchMatchCountThisVisit = [];
        _watchPollingActive = [];
        _dispatched = [];
        _ownerSessionKey = default;
        _phaseTracker.SetGraph(null);
        ResetRun();
    }

    /// <summary>设置暂停。暂停期间不推进，恢复后也不重放错过的窗口或事件。</summary>
    public void SetPaused(bool paused) => _paused = paused;

    /// <summary>
    /// 推进一帧。战斗相关（在战斗中或倒计时进行中）时自动启动；脱战或会话切换时自动复位。
    /// </summary>
    public void Tick(in CombatFrame frame, ITimelineFactSource? facts = null, TimelineScriptHost? scriptHost = null)
    {
        if (!_hasPublication)
            return;

        if (!IsCombatRelevant(in frame))
        {
            if (_running)
                ResetRun();
            return;
        }

        if (_paused)
            return;

        // 换运行时会话（换号 / 宿主重启）等于换一场：旧 run 的状态与标志/整数全部作废。
        if (_running && frame.Header.RuntimeSessionId != _lastRuntimeSessionId)
            ResetRun();
        _lastRuntimeSessionId = frame.Header.RuntimeSessionId;
        _running = true;

        scriptHost?.SyncRun(_runGeneration);

        var nowMs = frame.Header.SampledAtMs;
        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_combatStarted)
        {
            _combatStarted = true;
            _combatStartMs = nowMs;
        }

        var phaseState = _phaseTracker.Tick(in frame, _variableValues);
        var effectivePhaseId = _hasPhaseGraph ? (phaseState.PhaseId ?? string.Empty) : "global";
        var phaseElapsedMs = _hasPhaseGraph
            ? phaseState.PhaseElapsedMs
            : (inCombat ? Math.Max(0L, nowMs - _combatStartMs) : 0L);

        // 1. 阶段进入 / 重入切换时复位当前阶段监听项的单次访问状态。
        if (inCombat)
        {
            var phaseEntered = !_hadCombatPhaseEntry
                || (_hasPhaseGraph && phaseState.TransitionCount != _lastObservedTransitionCount);
            if (phaseEntered)
            {
                var isInitialCombatEntry = !_hadCombatPhaseEntry;
                _hadCombatPhaseEntry = true;
                _lastObservedTransitionCount = phaseState.TransitionCount;
                ResetPhaseVisitState(effectivePhaseId, resetWildcardPrevCondition: isInitialCombatEntry);
            }
        }

        // 2. 在评估新触发之前先结算在途动态爆发暂缓与命令确认（阶段边界优先于超时判定）。
        UpdateDynamicHoldLease(nowMs, phaseState.TransitionCount);
        UpdatePendingConfirmations(in frame, nowMs, phaseState.TransitionCount);

        // 3. 战斗中评估静态阶段爆发窗与监听项。
        var staticPhaseHold = false;
        if (inCombat)
        {
            staticPhaseHold = EvaluateStaticBurstHold(effectivePhaseId, phaseElapsedMs);

            scriptHost?.BeginFrame(in frame, phaseState, facts, _variableValues);

            var watchIndices = ResolvePhaseWatchIndices(effectivePhaseId);
            for (var i = 0; i < watchIndices.Length; i++)
            {
                var idx = watchIndices[i];
                EvaluateWatch(idx, in frame, nowMs, phaseElapsedMs, phaseState.TransitionCount, scriptHost);
            }

            RefreshBossCastCache(in frame);

            if (scriptHost is not null && scriptHost.TryConsumePendingBurstHold(out var hold, out var maxDurationMs, out var phaseBound))
            {
                if (hold)
                    ArmDynamicHold(nowMs, maxDurationMs, phaseBound, phaseState.TransitionCount);
                else
                    _dynamicHoldActive = false;
            }

            scriptHost?.EndFrame();
        }

        ScopeHoldsBurst = _dynamicHoldActive || staticPhaseHold;
    }

    /// <summary>取走本帧派发的动作。返回的 span 只在本次调用到下一次调用之间有效。</summary>
    public ReadOnlySpan<TimelineTriggerAction> DrainDispatched()
    {
        var result = _dispatched.AsSpan(0, _dispatchedCount);
        _dispatchedCount = 0;
        return result;
    }

    private static bool IsCombatRelevant(in CombatFrame frame) =>
        frame.Encounter.InCombat == true || frame.Encounter.CountdownRemainingMs is not null;

    private void ResetPhaseVisitState(string effectivePhaseId, bool resetWildcardPrevCondition)
    {
        var watchIndices = ResolvePhaseWatchIndices(effectivePhaseId);
        for (var i = 0; i < watchIndices.Length; i++)
        {
            var idx = watchIndices[i];
            _watchCompletedThisVisit[idx] = false;
            _watchMatchCountThisVisit[idx] = 0;
            _watchPollingActive[idx] = false;
            if (_watches[idx].PhaseId != "*" || resetWildcardPrevCondition)
                _watchPrevConditionMet[idx] = false;
        }
    }

    private int[] ResolvePhaseWatchIndices(string effectivePhaseId)
    {
        if (!string.IsNullOrEmpty(effectivePhaseId)
            && _phaseWatchBuckets.TryGetValue(effectivePhaseId, out var bucket))
        {
            return bucket;
        }

        return _wildcardWatchIndices;
    }

    private bool EvaluateStaticBurstHold(string effectivePhaseId, long phaseElapsedMs)
    {
        TimelineDeclaredBurstWindow[] windows;
        if (!string.IsNullOrEmpty(effectivePhaseId)
            && _phaseBurstBuckets.TryGetValue(effectivePhaseId, out var bucket))
        {
            windows = bucket;
        }
        else
        {
            windows = _wildcardBurstWindows;
        }

        var hold = false;
        for (var i = 0; i < windows.Length; i++)
        {
            var bw = windows[i];
            if (phaseElapsedMs >= bw.StartMs && phaseElapsedMs < bw.EndMs)
                hold = bw.Mode == TimelineBurstMode.Forbidden;
        }
        return hold;
    }

    private void EvaluateWatch(
        int idx,
        in CombatFrame frame,
        long nowMs,
        long phaseElapsedMs,
        int transitionCount,
        TimelineScriptHost? scriptHost)
    {
        var watch = _watches[idx];

        switch (watch.Kind)
        {
            case TimelineWatchKind.Mechanic:
            {
                if (_watchCompletedThisVisit[idx])
                    return;

                var startMs = watch.TriggerOffsetMs!.Value;
                var endMs = startMs + watch.WindowMs;
                if (phaseElapsedMs < startMs)
                    return;

                if (phaseElapsedMs >= endMs)
                {
                    _watchCompletedThisVisit[idx] = true;
                    return;
                }

                if (ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost))
                    _watchCompletedThisVisit[idx] = true;
                return;
            }

            case TimelineWatchKind.PhaseTime:
            {
                if (_watchCompletedThisVisit[idx])
                    return;

                var startMs = watch.OffsetMs;
                var endMs = startMs + watch.WindowMs;
                if (phaseElapsedMs < startMs)
                    return;

                if (phaseElapsedMs >= endMs)
                {
                    _watchCompletedThisVisit[idx] = true;
                    return;
                }

                if (ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost))
                    _watchCompletedThisVisit[idx] = true;
                return;
            }

            case TimelineWatchKind.PhaseEnter:
            {
                if (_watchCompletedThisVisit[idx])
                    return;

                if (ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost))
                    _watchCompletedThisVisit[idx] = true;
                return;
            }

            case TimelineWatchKind.PhaseFrame:
            {
                if (watch.ActionKind == TimelineWatchActionKind.Poll)
                {
                    if (_watchCompletedThisVisit[idx])
                        return;
                    if (ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost))
                        _watchCompletedThisVisit[idx] = true;
                }
                else
                {
                    ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost);
                }
                return;
            }

            case TimelineWatchKind.StatusApplied:
            {
                var currMet = HasScopedStatus(in frame, watch);
                var prevMet = _watchPrevConditionMet[idx];
                _watchPrevConditionMet[idx] = currMet;

                var edge = (!prevMet && currMet) || HasStatusAppliedEvent(in frame, watch);
                if (watch.ActionKind == TimelineWatchActionKind.Poll)
                {
                    if (edge)
                        _watchPollingActive[idx] = true;
                    if (_watchPollingActive[idx] && ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost))
                        _watchPollingActive[idx] = false;
                }
                else if (edge)
                {
                    ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost);
                }
                return;
            }

            case TimelineWatchKind.BossCast:
            {
                var matches = CountBossCastMatches(in frame, watch);
                var triggered = false;
                if (watch.Occurrence == 0)
                {
                    triggered = matches > 0;
                }
                else if (!_watchCompletedThisVisit[idx] && matches > 0)
                {
                    _watchMatchCountThisVisit[idx] += matches;
                    if (_watchMatchCountThisVisit[idx] >= watch.Occurrence)
                    {
                        _watchCompletedThisVisit[idx] = true;
                        triggered = true;
                    }
                }

                if (watch.ActionKind == TimelineWatchActionKind.Poll)
                {
                    if (triggered)
                        _watchPollingActive[idx] = true;
                    if (_watchPollingActive[idx] && ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost))
                        _watchPollingActive[idx] = false;
                }
                else if (triggered)
                {
                    ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost);
                }
                return;
            }

            case TimelineWatchKind.CombatEvent:
            {
                var matches = CountCombatEventMatches(in frame, watch);
                var triggered = false;
                if (watch.Occurrence == 0)
                {
                    triggered = matches > 0;
                }
                else if (!_watchCompletedThisVisit[idx] && matches > 0)
                {
                    _watchMatchCountThisVisit[idx] += matches;
                    if (_watchMatchCountThisVisit[idx] >= watch.Occurrence)
                    {
                        _watchCompletedThisVisit[idx] = true;
                        triggered = true;
                    }
                }

                if (watch.ActionKind == TimelineWatchActionKind.Poll)
                {
                    if (triggered)
                        _watchPollingActive[idx] = true;
                    if (_watchPollingActive[idx] && ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost))
                        _watchPollingActive[idx] = false;
                }
                else if (triggered)
                {
                    ExecuteWatchAction(idx, in frame, nowMs, transitionCount, scriptHost);
                }
                return;
            }
        }
    }

    private bool ExecuteWatchAction(
        int idx,
        in CombatFrame frame,
        long nowMs,
        int transitionCount,
        TimelineScriptHost? scriptHost)
    {
        var watch = _watches[idx];
        switch (watch.ActionKind)
        {
            case TimelineWatchActionKind.Command:
            case TimelineWatchActionKind.Mutation:
            case TimelineWatchActionKind.Hotkey:
            {
                if (_dispatchedCount < _dispatched.Length && _prebuiltActions[idx] is { } action)
                    _dispatched[_dispatchedCount++] = action;

                if (watch.ActionKind == TimelineWatchActionKind.Command && watch.ConfirmActionKey is { } confirmKey)
                {
                    var history = frame.ExecutionHistory.Entries.Span;
                    var watermark = history.IsEmpty ? 0L : history[^1].Sequence;
                    ArmPendingConfirmation(
                        new ActionCatalogKey(confirmKey),
                        nowMs,
                        nowMs + watch.ConfirmTimeoutMs,
                        watermark,
                        watch.ConfirmPhaseBound,
                        transitionCount);
                }
                return true;
            }

            case TimelineWatchActionKind.HoldBurst:
                ArmDynamicHold(nowMs, watch.HoldBurstMaxDurationMs, watch.HoldBurstPhaseBound, transitionCount);
                return true;

            case TimelineWatchActionKind.ReleaseBurst:
                _dynamicHoldActive = false;
                return true;

            case TimelineWatchActionKind.Run:
                if (scriptHost is not null && watch.ActionCallback is { } cb)
                    scriptHost.InvokeActionCallback(cb, in frame);
                return true;

            case TimelineWatchActionKind.Poll:
                return scriptHost is not null
                    && watch.PollingCallback is { } pollCb
                    && scriptHost.InvokePollingCallback(pollCb, in frame);

            default:
                return true;
        }
    }

    private void ArmDynamicHold(long nowMs, long maxDurationMs, bool phaseBound, int transitionCount)
    {
        if (maxDurationMs <= 0)
            return;
        _dynamicHoldActive = true;
        _dynamicHoldDeadlineMs = nowMs + maxDurationMs;
        _dynamicHoldPhaseBound = phaseBound;
        _dynamicHoldEntryTransitionCount = transitionCount;
    }

    private void UpdateDynamicHoldLease(long nowMs, int transitionCount)
    {
        if (!_dynamicHoldActive)
            return;

        if (_dynamicHoldPhaseBound && transitionCount != _dynamicHoldEntryTransitionCount)
        {
            _dynamicHoldActive = false;
            PhaseBoundScopeExits++;
            return;
        }

        if (nowMs >= _dynamicHoldDeadlineMs)
        {
            _dynamicHoldActive = false;
            ScopeTimeouts++;
        }
    }

    private void ArmPendingConfirmation(
        ActionCatalogKey actionKey,
        long startedAtMs,
        long deadlineMs,
        long watermark,
        bool phaseBound,
        int entryTransitionCount)
    {
        for (var i = 0; i < _pendingConfirms.Length; i++)
        {
            if (!_pendingConfirms[i].Active)
            {
                _pendingConfirms[i] = new PendingConfirmSlot
                {
                    Active = true,
                    ActionKey = actionKey,
                    StartedAtMs = startedAtMs,
                    DeadlineMs = deadlineMs,
                    Watermark = watermark,
                    PhaseBound = phaseBound,
                    EntryTransitionCount = entryTransitionCount,
                    UndecidableReported = false,
                };
                return;
            }
        }
    }

    private void UpdatePendingConfirmations(in CombatFrame frame, long nowMs, int transitionCount)
    {
        var history = frame.ExecutionHistory.Entries.Span;
        var cutoffMs = frame.ExecutionHistory.CutoffMs;
        var playerId = frame.Player.ObjectId;

        for (var i = 0; i < _pendingConfirms.Length; i++)
        {
            ref var slot = ref _pendingConfirms[i];
            if (!slot.Active)
                continue;

            // 阶段边界判定优先于超时判定。
            if (slot.PhaseBound && transitionCount != slot.EntryTransitionCount)
            {
                slot.Active = false;
                PhaseBoundScopeExits++;
                continue;
            }

            switch (QueryConfirmation(history, cutoffMs, slot.ActionKey, playerId, slot.Watermark, slot.StartedAtMs))
            {
                case ConfirmationQuery.Confirmed:
                    if (slot.UndecidableReported)
                    {
                        slot.UndecidableReported = false;
                        UndecidableConfirmations--;
                    }
                    Confirmations++;
                    slot.Active = false;
                    continue;

                case ConfirmationQuery.Undecidable:
                    if (!slot.UndecidableReported)
                    {
                        slot.UndecidableReported = true;
                        UndecidableConfirmations++;
                    }
                    break;
            }

            if (nowMs >= slot.DeadlineMs)
            {
                ScopeTimeouts++;
                if (!slot.UndecidableReported)
                    UnconfirmedCommands++;
                slot.Active = false;
            }
        }
    }

    private static bool HasScopedStatus(in CombatFrame frame, TimelineCompiledWatch watch)
    {
        switch (watch.StatusScope)
        {
            case TimelineStatusScope.Player:
                return HasStatusOnTarget(in frame, frame.Player.ObjectId, watch.StatusId, watch.MinStacks, watch.MinRemainingMs);

            case TimelineStatusScope.CurrentTarget:
                return frame.CurrentTarget.ObjectId is { } targetId
                    && targetId != 0
                    && HasStatusOnTarget(in frame, targetId, watch.StatusId, watch.MinStacks, watch.MinRemainingMs);

            case TimelineStatusScope.Boss:
            {
                var entities = frame.Entities.Span;
                for (var i = 0; i < entities.Length; i++)
                {
                    ref readonly var entity = ref entities[i];
                    if (entity.IsBoss == true
                        && HasStatusOnTarget(in frame, entity.ObjectId, watch.StatusId, watch.MinStacks, watch.MinRemainingMs))
                    {
                        return true;
                    }
                }
                return false;
            }

            case TimelineStatusScope.AnyParty:
            {
                var playerId = frame.Player.ObjectId;
                if (HasStatusOnTarget(in frame, playerId, watch.StatusId, watch.MinStacks, watch.MinRemainingMs))
                    return true;

                var party = frame.Party.Span;
                for (var i = 0; i < party.Length; i++)
                {
                    var memberId = party[i].ObjectId;
                    if (memberId != 0
                        && memberId != playerId
                        && HasStatusOnTarget(in frame, memberId, watch.StatusId, watch.MinStacks, watch.MinRemainingMs))
                    {
                        return true;
                    }
                }
                return false;
            }

            default:
                return false;
        }
    }

    private static bool HasStatusAppliedEvent(in CombatFrame frame, TimelineCompiledWatch watch)
    {
        var events = frame.Events.Events.Span;
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var ev = ref events[i];
            if (ev.Kind != CombatEventKind.StatusApplied || ev.ActionId != watch.StatusId)
                continue;
            if (watch.MinStacks > 1 && ev.AuxiliaryValue < watch.MinStacks)
                continue;

            var targetId = ev.TargetObjectId ?? ev.ActorObjectId;
            if (targetId == 0)
                continue;

            if (MatchesStatusScopeTarget(in frame, targetId, watch.StatusScope))
                return true;
        }
        return false;
    }

    private static bool MatchesStatusScopeTarget(in CombatFrame frame, ulong targetId, TimelineStatusScope scope)
    {
        switch (scope)
        {
            case TimelineStatusScope.Player:
                return targetId == frame.Player.ObjectId;

            case TimelineStatusScope.CurrentTarget:
                return frame.CurrentTarget.ObjectId is { } currentId && targetId == currentId;

            case TimelineStatusScope.Boss:
                return FrameQuery.TryFindEntity(frame, targetId, out var boss) && boss.IsBoss == true;

            case TimelineStatusScope.AnyParty:
            {
                if (targetId == frame.Player.ObjectId)
                    return true;
                var party = frame.Party.Span;
                for (var i = 0; i < party.Length; i++)
                {
                    if (party[i].ObjectId == targetId)
                        return true;
                }
                return false;
            }

            default:
                return false;
        }
    }

    private static bool HasStatusOnTarget(
        in CombatFrame frame,
        ulong targetObjectId,
        uint statusId,
        int minStacks,
        long minRemainingMs)
    {
        if (targetObjectId == 0 || statusId == 0)
            return false;

        var statuses = frame.Statuses.Span;
        var slot = frame.StatusIndex.First(statuses, targetObjectId, statusId);
        if (slot >= 0)
        {
            for (var current = slot; current >= 0; current = frame.StatusIndex.Next(current))
            {
                if ((uint)current >= (uint)statuses.Length)
                    break;

                ref readonly var status = ref statuses[current];
                if (MatchesStatusThresholds(in status, minStacks, minRemainingMs))
                    return true;
            }
            return false;
        }

        if (!frame.StatusIndex.IsEmpty)
            return false;

        for (var i = 0; i < statuses.Length; i++)
        {
            ref readonly var status = ref statuses[i];
            if (status.TargetObjectId == targetObjectId
                && status.StatusId == statusId
                && MatchesStatusThresholds(in status, minStacks, minRemainingMs))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesStatusThresholds(in StatusSnapshot status, int minStacks, long minRemainingMs)
    {
        if (minStacks > 1)
        {
            var stacks = status.Stacks is > 0 ? status.Stacks.Value : 1u;
            if (stacks < (uint)minStacks)
                return false;
        }

        if (minRemainingMs > 0 && (status.RemainingMs is not { } rem || rem < minRemainingMs))
            return false;

        return true;
    }

    private int CountBossCastMatches(in CombatFrame frame, TimelineCompiledWatch watch)
    {
        var events = frame.Events.Events.Span;
        if (watch.CastStage == TimelineCastStage.Finish)
        {
            var finished = 0;
            for (var i = 0; i < events.Length; i++)
            {
                ref readonly var ev = ref events[i];
                if (ev.Kind == CombatEventKind.CastFinished
                    && ev.ActionId == watch.CastActionId
                    && IsBossActor(in frame, ev.ActorObjectId))
                {
                    finished++;
                }
            }
            return finished;
        }

        var observed = 0;
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var ev = ref events[i];
            if (ev.Kind == CombatEventKind.CastStarted
                && ev.ActionId == watch.CastActionId
                && IsBossActor(in frame, ev.ActorObjectId))
            {
                observed++;
            }
        }

        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.IsBoss != true || entity.IsCasting != true || entity.CastActionId != watch.CastActionId)
                continue;
            if (_prevBossCasts.Contains((entity.ObjectId, watch.CastActionId)))
                continue;

            var seenInEvents = false;
            for (var e = 0; e < events.Length; e++)
            {
                ref readonly var ev = ref events[e];
                if (ev.Kind == CombatEventKind.CastStarted
                    && ev.ActorObjectId == entity.ObjectId
                    && ev.ActionId == watch.CastActionId)
                {
                    seenInEvents = true;
                    break;
                }
            }

            if (!seenInEvents)
                observed++;
        }

        return observed;
    }

    private static bool IsBossActor(in CombatFrame frame, ulong actorObjectId)
    {
        if (FrameQuery.TryFindEntity(frame, actorObjectId, out var entity))
            return entity.IsBoss == true;

        return frame.Entities.IsEmpty;
    }

    private static int CountCombatEventMatches(in CombatFrame frame, TimelineCompiledWatch watch)
    {
        var events = frame.Events.Events.Span;
        var count = 0;
        for (var i = 0; i < events.Length; i++)
        {
            ref readonly var ev = ref events[i];
            if (ev.Kind != watch.EventKind)
                continue;
            if (watch.CombatEventActionId != 0 && ev.ActionId != watch.CombatEventActionId)
                continue;
            if (watch.ActorDataId is { } dataId)
            {
                if (!FrameQuery.TryFindEntity(frame, ev.ActorObjectId, out var actor) || actor.DataId != dataId)
                    continue;
            }
            count++;
        }
        return count;
    }

    private void RefreshBossCastCache(in CombatFrame frame)
    {
        _currBossCasts.Clear();
        var entities = frame.Entities.Span;
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (entity.IsBoss == true && entity.IsCasting == true && entity.CastActionId is { } actionId)
                _currBossCasts.Add((entity.ObjectId, actionId));
        }

        (_prevBossCasts, _currBossCasts) = (_currBossCasts, _prevBossCasts);
    }

    // 一次等待窗口的查询结论：能证明发生、确定还没发生、或证据被截断而无法判定。
    private enum ConfirmationQuery : byte { NotConfirmed, Confirmed, Undecidable }

    private static ConfirmationQuery QueryConfirmation(ReadOnlySpan<ExecutionHistoryEntry> entries, long cutoffMs,
        ActionCatalogKey key, ulong actor, long watermark, long enteredAtMs) =>
        HasConfirmed(entries, key, actor, watermark, enteredAtMs)
            ? ConfirmationQuery.Confirmed
            : IsWindowTruncated(cutoffMs, enteredAtMs) ? ConfirmationQuery.Undecidable : ConfirmationQuery.NotConfirmed;

    private static bool IsWindowTruncated(long cutoffMs, long enteredAtMs) => cutoffMs > 0 && cutoffMs >= enteredAtMs;

    private static bool HasConfirmed(ReadOnlySpan<ExecutionHistoryEntry> entries, ActionCatalogKey key,
        ulong actor, long watermark, long enteredAtMs)
    {
        for (var i = entries.Length - 1; i >= 0 && entries[i].Sequence > watermark; i--)
        {
            ref readonly var terminal = ref entries[i];
            if (terminal.State != ExecutionHistoryState.Confirmed || terminal.ActionKey != key || terminal.ActorObjectId != actor)
                continue;
            for (var j = i - 1; j >= 0 && entries[j].Sequence > watermark; j--)
            {
                ref readonly var start = ref entries[j];
                if (start.State == ExecutionHistoryState.Submitted && start.AttemptId == terminal.AttemptId
                    && start.ActorObjectId == actor && start.ActionKey == key && start.OccurredAtMs >= enteredAtMs)
                    return true;
            }
        }
        return false;
    }

    private void ResetRun()
    {
        _runGeneration++;
        ScopeHoldsBurst = false;
        Confirmations = ScopeTimeouts = PhaseBoundScopeExits = UnconfirmedCommands = UndecidableConfirmations = 0;
        _running = false;
        _combatStarted = false;
        _combatStartMs = 0;
        _hadCombatPhaseEntry = false;
        _lastObservedTransitionCount = 0;
        _dispatchedCount = 0;
        _dynamicHoldActive = false;
        _dynamicHoldDeadlineMs = 0;
        _dynamicHoldPhaseBound = false;
        _dynamicHoldEntryTransitionCount = 0;

        Array.Clear(_pendingConfirms);
        _prevBossCasts.Clear();
        _currBossCasts.Clear();
        _phaseTracker.Reset();

        if (_watchCompletedThisVisit.Length > 0)
            Array.Clear(_watchCompletedThisVisit);
        if (_watchPrevConditionMet.Length > 0)
            Array.Clear(_watchPrevConditionMet);
        if (_watchMatchCountThisVisit.Length > 0)
            Array.Clear(_watchMatchCountThisVisit);
        if (_watchPollingActive.Length > 0)
            Array.Clear(_watchPollingActive);

        _variableValues.Clear();
        for (var i = 0; i < _flags.Length; i++)
            _variableValues[_flags[i].Name] = TimelineValue.FromBool(_flags[i].DefaultValue);
        for (var i = 0; i < _ints.Length; i++)
            _variableValues[_ints[i].Name] = TimelineValue.FromInt64(_ints[i].DefaultValue);
    }

    private static bool ValidateStateDeclarations(
        IReadOnlyList<TimelineDeclaredFlag> flags,
        IReadOnlyList<TimelineDeclaredInt> ints)
    {
        var seen = new HashSet<string>(flags.Count + ints.Count, StringComparer.Ordinal);
        for (var i = 0; i < flags.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(flags[i].Name) || !seen.Add(flags[i].Name))
                return false;
        }
        for (var i = 0; i < ints.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(ints[i].Name) || !seen.Add(ints[i].Name))
                return false;
        }
        return true;
    }

    private static bool ValidateBurstWindows(IReadOnlyList<TimelineDeclaredBurstWindow> windows)
    {
        for (var i = 0; i < windows.Count; i++)
        {
            var bw = windows[i];
            if (string.IsNullOrWhiteSpace(bw.PhaseId)
                || bw.StartMs < 0
                || bw.EndMs <= bw.StartMs
                || !Enum.IsDefined(bw.Mode))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ValidateWatch(TimelineCompiledWatch watch, bool hasPhaseGraph)
    {
        if (string.IsNullOrWhiteSpace(watch.PhaseId)
            || !Enum.IsDefined(watch.Kind)
            || !Enum.IsDefined(watch.ActionKind))
        {
            return false;
        }

        switch (watch.Kind)
        {
            case TimelineWatchKind.Mechanic:
                if (watch.LeadMs < 0
                    || watch.WindowMs <= 0
                    || watch.TriggerOffsetMs is not >= 0
                    || string.IsNullOrWhiteSpace(watch.ResolvedPhaseId))
                {
                    return false;
                }
                break;

            case TimelineWatchKind.PhaseTime:
                if (watch.OffsetMs < 0 || watch.WindowMs <= 0)
                    return false;
                break;

            case TimelineWatchKind.StatusApplied:
                if (watch.StatusId == 0
                    || !Enum.IsDefined(watch.StatusScope)
                    || watch.MinStacks < 1
                    || watch.MinRemainingMs < 0)
                {
                    return false;
                }
                break;

            case TimelineWatchKind.BossCast:
                if (watch.CastActionId == 0
                    || !Enum.IsDefined(watch.CastStage)
                    || watch.Occurrence < 0)
                {
                    return false;
                }
                break;

            case TimelineWatchKind.CombatEvent:
                if (watch.Occurrence < 0)
                    return false;
                break;
        }

        switch (watch.ActionKind)
        {
            case TimelineWatchActionKind.Command:
                if (string.IsNullOrWhiteSpace(watch.CommandName))
                    return false;
                if (watch.ConfirmActionKey is not null)
                {
                    if (string.IsNullOrWhiteSpace(watch.ConfirmActionKey) || watch.ConfirmTimeoutMs <= 0)
                        return false;
                    if (watch.ConfirmPhaseBound && !hasPhaseGraph)
                        return false;
                }
                break;

            case TimelineWatchActionKind.Mutation:
                if (string.IsNullOrWhiteSpace(watch.MutationKey))
                    return false;
                break;

            case TimelineWatchActionKind.Hotkey:
                if (string.IsNullOrWhiteSpace(watch.HotkeyKey))
                    return false;
                break;

            case TimelineWatchActionKind.HoldBurst:
                if (watch.HoldBurstMaxDurationMs <= 0)
                    return false;
                if (watch.HoldBurstPhaseBound && !hasPhaseGraph)
                    return false;
                break;

            case TimelineWatchActionKind.Run:
                if (watch.ActionCallback is null)
                    return false;
                break;

            case TimelineWatchActionKind.Poll:
                if (watch.PollingCallback is null)
                    return false;
                break;
        }

        return true;
    }

    private static TimelineTriggerAction? BuildPrebuiltAction(TimelineCompiledWatch watch)
    {
        switch (watch.ActionKind)
        {
            case TimelineWatchActionKind.Command:
            {
                Dictionary<string, TimelineValue>? argMap = null;
                if (watch.CommandArgs.Count > 0)
                {
                    argMap = new Dictionary<string, TimelineValue>(watch.CommandArgs.Count, StringComparer.Ordinal);
                    for (var i = 0; i < watch.CommandArgs.Count; i++)
                        argMap[watch.CommandArgs[i].Name] = watch.CommandArgs[i].Value;
                }
                return new NamedCommandInvocationAction(watch.CommandName!, argMap);
            }

            case TimelineWatchActionKind.Mutation:
                return new SettingMutationAction(watch.MutationKey!);

            case TimelineWatchActionKind.Hotkey:
                return new HotkeyInvocationAction(watch.HotkeyKey!);

            default:
                return null;
        }
    }

    private static Dictionary<string, int[]> BuildPhaseWatchBuckets(
        TimelineCompiledWatch[] watches,
        TimelinePhaseGraph? phaseGraph,
        out int[] wildcardWatchIndices)
    {
        var allPhaseIds = new HashSet<string>(StringComparer.Ordinal);
        if (phaseGraph is not null)
        {
            for (var i = 0; i < phaseGraph.Phases.Count; i++)
                allPhaseIds.Add(phaseGraph.Phases[i].Id);
        }
        else
        {
            allPhaseIds.Add("global");
        }

        var wildcardList = new List<int>();
        for (var i = 0; i < watches.Length; i++)
        {
            var phaseId = watches[i].PhaseId;
            if (phaseId == "*")
                wildcardList.Add(i);
            else
                allPhaseIds.Add(phaseId);
        }

        wildcardWatchIndices = wildcardList.ToArray();

        var buckets = new Dictionary<string, int[]>(allPhaseIds.Count, StringComparer.Ordinal);
        foreach (var phaseId in allPhaseIds)
        {
            var list = new List<int>();
            for (var i = 0; i < watches.Length; i++)
            {
                if (watches[i].PhaseId == "*" || string.Equals(watches[i].PhaseId, phaseId, StringComparison.Ordinal))
                    list.Add(i);
            }
            buckets[phaseId] = list.ToArray();
        }

        return buckets;
    }

    private static Dictionary<string, TimelineDeclaredBurstWindow[]> BuildPhaseBurstBuckets(
        IReadOnlyList<TimelineDeclaredBurstWindow> burstWindows,
        TimelinePhaseGraph? phaseGraph,
        out TimelineDeclaredBurstWindow[] wildcardBurstWindows)
    {
        var allPhaseIds = new HashSet<string>(StringComparer.Ordinal);
        if (phaseGraph is not null)
        {
            for (var i = 0; i < phaseGraph.Phases.Count; i++)
                allPhaseIds.Add(phaseGraph.Phases[i].Id);
        }
        else
        {
            allPhaseIds.Add("global");
        }

        var wildcardList = new List<TimelineDeclaredBurstWindow>();
        for (var i = 0; i < burstWindows.Count; i++)
        {
            var bw = burstWindows[i];
            if (bw.PhaseId == "*")
                wildcardList.Add(bw);
            else
                allPhaseIds.Add(bw.PhaseId);
        }

        wildcardBurstWindows = wildcardList.ToArray();

        var buckets = new Dictionary<string, TimelineDeclaredBurstWindow[]>(allPhaseIds.Count, StringComparer.Ordinal);
        foreach (var phaseId in allPhaseIds)
        {
            var list = new List<TimelineDeclaredBurstWindow>();
            for (var i = 0; i < burstWindows.Count; i++)
            {
                var bw = burstWindows[i];
                if (bw.PhaseId == "*" || string.Equals(bw.PhaseId, phaseId, StringComparison.Ordinal))
                    list.Add(bw);
            }
            buckets[phaseId] = list.ToArray();
        }

        return buckets;
    }

    private struct PendingConfirmSlot
    {
        public bool Active;
        public ActionCatalogKey ActionKey;
        public long StartedAtMs;
        public long DeadlineMs;
        public long Watermark;
        public bool PhaseBound;
        public int EntryTransitionCount;
        public bool UndecidableReported;
    }
}
