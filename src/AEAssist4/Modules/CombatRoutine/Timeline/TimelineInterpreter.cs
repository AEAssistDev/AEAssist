using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 时间轴解释器：以同步、每帧重入的显式状态机推进节点树（避免框架线程裸 await 导致死锁）。
/// 发布时将树编译为 DFS 前序扁平数组（子树区间为 <c>[index, SubtreeEnd[index])</c>，子节点索引查 <c>_childIndices</c>），
/// 稳态推进零分配；战斗相关时启动，脱战自动复位。
/// </summary>
[Service]
public sealed class TimelineInterpreter(
    int nodeCapacity = TimelineLimits.NodeCapacity,
    int actionCapacity = TimelineLimits.ActionCapacity,
    int variableCapacity = TimelineLimits.VariableCapacity)
{

    // 编译产物：DFS 前序的扁平数组，下标布局见类型注释。
    private NodeKind[] _kinds = [];
    private int[] _childStarts = [];
    private int[] _childCounts = [];
    private int[] _childIndices = [];
    private int[] _subtreeEnds = [];
    private int[] _loopTimes = [];
    private TimelineParallelMode[] _parallelModes = [];
    private long[] _delayMs = [];
    private int[] _payloadIndex = [];
    private int[] _payloadCounts = [];
    private TimelineCondition[] _conditions = [];
    private TimelineTriggerAction[] _actions = [];
    private TimelineNode[] _strategyNodes = [];
    // 按策略节点存放进入时的阶段代次或历史水位；不保留任何帧切片。
    private long[] _entryMarkers = [];
    // 按节点记录本次确认等待是否已因历史截断而不可判定：同一次等待只报告一次，循环翻轮随节点复位。
    private bool[] _confirmUndecidable = [];
    private TimelineVariableDefinition[] _variables = [];

    // 运行状态：与 _kinds 同长，Publish/reset 时整体复位。
    private bool[] _done = [];
    private int[] _cursor = [];
    private long[] _deadlineMs = [];
    // 阻塞型叶子（wait / delay）完成时的帧号（-1 = 未完成），用于同帧重入守卫：
    // wait 为电平触发（每帧最多一次），delay 仅在有限 loop 翻轮时清零重新计时。
    private long[] _firedFrame = [];
    private long _frameIndex;
    private long _stepsThisFrame;
    // 本帧的 ACR 事实来源；只在一次 Tick 内有效。
    private ITimelineFactSource? _facts;
    private ulong _lastRuntimeSessionId;
    // run 的 generation：每复位一次 +1。命名事实按它判定"这条事实是不是本次 run 报的"。
    private long _runGeneration;

    // 待派发缓冲：按 actionCapacity 预分配，计数消费。
    private TimelineTriggerAction[] _dispatched = [];
    private int _dispatchedCount;

    // 待落地的变量变更：本次 Tick 写入、下一次 Tick 生效。
    private readonly List<(string Name, TimelineValue Value)> _pendingVariables = [];
    private readonly Dictionary<string, TimelineValue> _variableValues = new(StringComparer.Ordinal);

    private PackageSessionKey _ownerSessionKey;
    private bool _paused;
    private bool _running;
    private readonly EncounterPhaseTracker _phaseTracker = new();

    /// <summary>当前阶段状态机快照。</summary>
    public TimelinePhaseState PhaseState => _phaseTracker.CurrentState;

    /// <summary>当前变量表（只读视图）。生产代码里没有读取方，供诊断与测试用。</summary>
    public IReadOnlyDictionary<string, TimelineValue> Variables => _variableValues;

    /// <summary>当前 run 的 generation：随 <see cref="ResetRun"/> 递增，供 <see cref="RotationFactStore"/> 隔离跨战斗命名事实。</summary>
    public long RunGeneration => _runGeneration;

    /// <summary>本帧仍在等待的限时作用域请求抑制爆发，不改用户开关和旧式爆发窗。</summary>
    public bool ScopeHoldsBurst { get; private set; }
    /// <summary>本场成功等到新动作确认的次数。</summary>
    public int Confirmations { get; private set; }
    /// <summary>本场因超时退出的作用域数，不计入成功确认。</summary>
    public int ScopeTimeouts { get; private set; }
    /// <summary>
    /// 本场因阶段代次（<see cref="TimelinePhaseState.TransitionCount"/>）变化而提前结束的 phaseBound 作用域数。
    /// 与 <see cref="ScopeTimeouts"/> 分开计数：同一个作用域只会落入其中一种终态。
    /// </summary>
    public int PhaseBoundScopeExits { get; private set; }
    /// <summary>显式命令紧接确认节点、但在收到确认之前超时的次数（不计单纯等待职业循环）。</summary>
    public int UnconfirmedCommands { get; private set; }
    /// <summary>
    /// 本场确认等待的起点已被执行历史截断覆盖、查不到确认也无法证明其未发生的次数。
    /// 不计入成功确认，也不计入普通未确认；同一次等待之后拿到可证明的确认时撤销本计数。
    /// </summary>
    public int UndecidableConfirmations { get; private set; }

    /// <summary>装载一份发布：编译节点树、校验结构与规模、复位全部运行状态与变量。</summary>
    public TimelineRejectionReason Publish(TimelinePublication publication, PackageSessionKey currentSessionKey)
    {
        if (publication.OwnerSessionKey != currentSessionKey)
            return TimelineRejectionReason.StaleOwner;
        if (publication.Variables.Length > variableCapacity || !ValidateVariables(publication.Variables))
            return TimelineRejectionReason.InvalidValue;

        // 声明名单只在编译期用一次，用来挡"写一个没声明过的变量名"。
        var declaredVariables = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < publication.Variables.Length; index++)
            declaredVariables.Add(publication.Variables[index].Name);

        var rejection = Compile(publication.Root, declaredVariables, nodeCapacity, actionCapacity, out var program);
        if (rejection != TimelineRejectionReason.None)
            return rejection;

        _kinds = program.Kinds;
        _childStarts = program.ChildStarts;
        _childCounts = program.ChildCounts;
        _childIndices = program.ChildIndices;
        _subtreeEnds = program.SubtreeEnds;
        _loopTimes = program.LoopTimes;
        _parallelModes = program.ParallelModes;
        _delayMs = program.DelayMs;
        _payloadIndex = program.PayloadIndex;
        _payloadCounts = program.PayloadCounts;
        _conditions = program.Conditions;
        _actions = program.Actions;
        _strategyNodes = program.StrategyNodes;
        _entryMarkers = new long[_strategyNodes.Length];
        // 状态数组与派发缓冲一次分配到位：之后逐帧推进只做下标读写。
        _done = new bool[program.NodeCount];
        _cursor = new int[program.NodeCount];
        _deadlineMs = new long[program.NodeCount];
        _firedFrame = new long[program.NodeCount];
        _confirmUndecidable = new bool[program.NodeCount];
        _dispatched = new TimelineTriggerAction[actionCapacity];
        _frameIndex = 0;
        _variables = publication.Variables;
        _ownerSessionKey = currentSessionKey;
        _phaseTracker.SetGraph(publication.Schedule?.PhaseGraph);
        ResetRun();
        return TimelineRejectionReason.None;
    }

    /// <summary>卸载当前已发布的节点树与变量，并通过 <see cref="ResetRun"/> 复位运行态与 generation。</summary>
    public void Clear()
    {
        _kinds = [];
        _childStarts = [];
        _childCounts = [];
        _childIndices = [];
        _subtreeEnds = [];
        _loopTimes = [];
        _parallelModes = [];
        _delayMs = [];
        _payloadIndex = [];
        _payloadCounts = [];
        _conditions = [];
        _actions = [];
        _strategyNodes = [];
        _entryMarkers = [];
        _done = [];
        _cursor = [];
        _deadlineMs = [];
        _firedFrame = [];
        _confirmUndecidable = [];
        _dispatched = [];
        _variables = [];
        _ownerSessionKey = default;
        _phaseTracker.SetGraph(null);
        ResetRun();
    }

    /// <summary>设置暂停。暂停期间不推进，恢复后也不重放——树是阻塞的，错过的边沿天然不存在。</summary>
    public void SetPaused(bool paused) => _paused = paused;

    /// <summary>
    /// 推进一帧。战斗相关（在战斗中或倒计时进行中）时自动启动；脱战自动复位，下次进战斗从头跑。
    /// </summary>
    public void Tick(in CombatFrame frame, ITimelineFactSource? facts = null, TimelineScriptHost? scriptHost = null)
    {
        if (_kinds.Length == 0)
            return;

        if (!IsCombatRelevant(frame))
        {
            if (_running)
            {
                scriptHost?.OnFightEnd();
                ResetRun();
            }
            return;
        }
        if (_paused)
            return;

        // 换运行时会话（换号 / 宿主重启）等于换一场：旧 run 的状态与变量全部作废。
        if (_running && frame.Header.RuntimeSessionId != _lastRuntimeSessionId)
        {
            scriptHost?.OnFightEnd();
            ResetRun();
        }
        _lastRuntimeSessionId = frame.Header.RuntimeSessionId;

        var startingFight = !_running;
        _facts = facts;
        _running = true;
        _frameIndex++;
        _stepsThisFrame = 0;
        ApplyPendingVariables();

        var prevPhaseId = _phaseTracker.CurrentState.PhaseId;
        var prevTransitions = _phaseTracker.CurrentState.TransitionCount;
        var phaseState = _phaseTracker.Tick(in frame, _variableValues);

        if (scriptHost is not null)
        {
            scriptHost.BeginFrame(in frame, phaseState, _variableValues, facts);
            if (startingFight)
                scriptHost.OnFightStart();
            if (phaseState.PhaseId is { } phaseId
                && (startingFight
                    || !string.Equals(phaseId, prevPhaseId, StringComparison.Ordinal)
                    || phaseState.TransitionCount != prevTransitions))
            {
                scriptHost.OnPhaseEnter(phaseId);
            }
            scriptHost.OnFrame(in frame);
        }

        ScopeHoldsBurst = false;
        Advance(0, frame, frame.Header.SampledAtMs, scriptHost);
    }

    /// <summary>缓冲写入一个已声明的时间轴变量，将在下一次 <see cref="Tick"/> 生效。</summary>
    public bool QueueVariableMutation(string name, TimelineValue value)
    {
        if (!_variableValues.TryGetValue(name, out var existing) || existing.Kind != value.Kind)
            return false;
        _pendingVariables.Add((name, value));
        return true;
    }

    /// <summary>
    /// 取走本帧派发的动作。返回的 span 只在本次调用到下一次调用之间有效。
    /// 变量变更不走这里——它们在写入的下一帧直接生效。
    /// </summary>
    public ReadOnlySpan<TimelineTriggerAction> DrainDispatched()
    {
        var result = _dispatched.AsSpan(0, _dispatchedCount);
        _dispatchedCount = 0;
        return result;
    }

    // 战斗相关 = 在战斗中，或倒计时进行中。两个事实都读不到时按"不相关"处理（保守）。
    private static bool IsCombatRelevant(in CombatFrame frame) =>
        frame.Encounter.InCombat == true || frame.Encounter.CountdownRemainingMs is not null;

    // 推进一个节点；返回 true 表示该节点（含整棵子树）已完成。
    // 返回 false 表示它停在某个等待上——调用方必须立刻停止推进，否则同一条链会把后续节点提前跑掉。
    private bool Advance(int index, in CombatFrame frame, long nowMs, TimelineScriptHost? scriptHost)
    {
        if (_done[index])
            return true;
        // 步数兜底：正常树每帧只走活跃路径上的几个节点，触顶说明树里有不等待的循环。
        if (++_stepsThisFrame > TimelineLimits.MaxStepsPerFrame)
            return false;

        switch (_kinds[index])
        {
            case NodeKind.Scope:
            {
                var slot = _payloadIndex[index];
                var scope = (TimelineScopeNode)_strategyNodes[slot];
                if (_deadlineMs[index] == Unset)
                {
                    _deadlineMs[index] = nowMs + scope.TimeoutMs;
                    _entryMarkers[slot] = PhaseState.TransitionCount;
                }
                if (scope.PhaseBound && _entryMarkers[slot] != PhaseState.TransitionCount)
                {
                    PhaseBoundScopeExits++;
                    return _done[index] = true;
                }
                if (nowMs >= _deadlineMs[index])
                {
                    var cursor = _cursor[index];
                    if (cursor > 0 && scope.Children[cursor] is TimelineConfirmedNode
                        && scope.Children[cursor - 1] is TimelineActionNode action
                        && Array.Exists(action.Actions, static a => a is NamedCommandInvocationAction))
                    {
                        // 截断窗口覆盖等待起点时，"没等到确认"不能算普通未确认：提交/确认可能已被挤出历史。
                        var confirmIndex = Child(index, cursor);
                        if (_deadlineMs[confirmIndex] != Unset
                            && IsWindowTruncated(frame.ExecutionHistory.CutoffMs, _deadlineMs[confirmIndex]))
                        {
                            if (!_confirmUndecidable[confirmIndex])
                            {
                                _confirmUndecidable[confirmIndex] = true;
                                UndecidableConfirmations++;
                            }
                        }
                        else
                            UnconfirmedCommands++;
                    }
                    ScopeTimeouts++;
                    return _done[index] = true;
                }
                goto case NodeKind.Sequence;
            }
            case NodeKind.Sequence:
            {
                for (; _cursor[index] < _childCounts[index]; _cursor[index]++)
                {
                    if (!Advance(Child(index, _cursor[index]), frame, nowMs, scriptHost))
                    {
                        if (_kinds[index] == NodeKind.Scope && ((TimelineScopeNode)_strategyNodes[_payloadIndex[index]]).HoldBurst)
                            ScopeHoldsBurst = true;
                        return false;
                    }
                }
                return _done[index] = true;
            }

            case NodeKind.Parallel:
            {
                var inheritedHold = ScopeHoldsBurst;
                for (var offset = 0; offset < _childCounts[index]; offset++)
                {
                    var child = Child(index, offset);
                    if (_done[child])
                        continue;
                    if (!Advance(child, frame, nowMs, scriptHost))
                        continue;
                    // FirstWins：整体当场完成，其余分支不再推进（作废）。
                    if (_parallelModes[index] == TimelineParallelMode.FirstWins)
                    {
                        ScopeHoldsBurst = inheritedHold;
                        return _done[index] = true;
                    }
                }
                for (var offset = 0; offset < _childCounts[index]; offset++)
                {
                    if (!_done[Child(index, offset)])
                        return false;
                }
                return _done[index] = true;
            }

            case NodeKind.Loop:
            {
                var times = _loopTimes[index];
                // times 为 0 是无限循环，靠子树里的阻塞型叶子（wait / delay）让步：它每帧最多
                // 完成一次（重入守卫），所以无限循环的一个轮次恰好占一帧，不会同帧自旋。
                while (times == 0 || _cursor[index] < times)
                {
                    for (var offset = 0; offset < _childCounts[index]; offset++)
                    {
                        if (!Advance(Child(index, offset), frame, nowMs, scriptHost))
                            return false;
                    }
                    // 翻轮复位：仅有限循环（times != 0）额外重置 Delay 的 _firedFrame 重新计时；
                    // Wait 须保留电平重入守卫，无限循环（times == 0）不清以防单帧自旋至步数上限。
                    var finiteRepeat = times != 0;
                    for (var slot = index + 1; slot < _subtreeEnds[index]; slot++)
                    {
                        ResetNode(slot);
                        if (finiteRepeat && _kinds[slot] == NodeKind.Delay)
                            _firedFrame[slot] = -1;
                    }
                    _cursor[index]++;
                }
                return _done[index] = true;
            }

            case NodeKind.Confirmed:
            {
                var slot = _payloadIndex[index];
                var history = frame.ExecutionHistory.Entries.Span;
                if (_deadlineMs[index] == Unset)
                {
                    _deadlineMs[index] = nowMs;
                    _entryMarkers[slot] = history.IsEmpty ? 0 : history[^1].Sequence;
                    return false;
                }
                var key = ((TimelineConfirmedNode)_strategyNodes[slot]).ActionKey;
                switch (QueryConfirmation(history, frame.ExecutionHistory.CutoffMs, key, frame.Player.ObjectId,
                            _entryMarkers[slot], _deadlineMs[index]))
                {
                    case ConfirmationQuery.Confirmed:
                        // 同一次等待先被截断判为不可判定、之后又拿到可证明的确认：两项计数互斥，
                        // 撤销之前的不可判定，避免同一等待同时出现在两个诊断桶里。
                        if (_confirmUndecidable[index])
                        {
                            _confirmUndecidable[index] = false;
                            UndecidableConfirmations--;
                        }
                        Confirmations++;
                        return _done[index] = true;
                    case ConfirmationQuery.Undecidable:
                        if (!_confirmUndecidable[index])
                        {
                            _confirmUndecidable[index] = true;
                            UndecidableConfirmations++;
                        }
                        return false;
                    default:
                        return false;
                }
            }

            case NodeKind.Wait:
                // 本帧已经完成过一次就不再重入——这是 WhileTrue 语义与防自旋的共同落点。
                if (_firedFrame[index] == _frameIndex)
                    return false;
                if (TimelineConditionEvaluator.Evaluate(_conditions[_payloadIndex[index]], frame, _variableValues, _facts, _phaseTracker.CurrentState, scriptHost) != TimelineTruth.True)
                    return false;
                _firedFrame[index] = _frameIndex;
                return _done[index] = true;

            case NodeKind.Delay:
                // 先记截止时刻再判重入，避免进入首帧白丢。
                if (_deadlineMs[index] == Unset)
                    _deadlineMs[index] = nowMs + _delayMs[index];
                // 到点 + 本帧没触发过才完成。前半是延迟语义，后半是重入守卫：`delay(0)` 的
                // 无限循环靠它做到每帧最多一轮，而不是在一次 Tick 里自旋。
                if (nowMs < _deadlineMs[index] || _firedFrame[index] == _frameIndex)
                    return false;
                _firedFrame[index] = _frameIndex;
                return _done[index] = true;

            case NodeKind.Action:
                // 整批入队或整体顺延下一帧（循环无让步点时队列可能大于 ActionCount），避免截断丢动作。
                if (_dispatchedCount + _payloadCounts[index] > _dispatched.Length)
                    return false;
                for (var offset = 0; offset < _payloadCounts[index]; offset++)
                    Queue(_actions[_payloadIndex[index] + offset]);
                return _done[index] = true;

            default:
                return _done[index] = true;
        }
    }

    // 一次等待窗口的查询结论：能证明发生、确定还没发生、或证据被截断而无法判定。
    // 只有 `Confirmed` 能靠反查同一 attempt 的提交+确认得出；截断不会把缺证据变成成功。
    private enum ConfirmationQuery : byte { NotConfirmed, Confirmed, Undecidable }

    private static ConfirmationQuery QueryConfirmation(ReadOnlySpan<ExecutionHistoryEntry> entries, long cutoffMs,
        ActionCatalogKey key, ulong actor, long watermark, long enteredAtMs) =>
        HasConfirmed(entries, key, actor, watermark, enteredAtMs)
            ? ConfirmationQuery.Confirmed
            : IsWindowTruncated(cutoffMs, enteredAtMs) ? ConfirmationQuery.Undecidable : ConfirmationQuery.NotConfirmed;

    // `CutoffMs` 是已挤出容量的最旧记录的时刻水位（0 = 还没裁剪过）。它不早于等待起点，说明
    // 等待窗口内至少有一条记录已被丢弃，缺失的提交/确认无法证明不存在——"查不到"不等于"没发生"。
    private static bool IsWindowTruncated(long cutoffMs, long enteredAtMs) => cutoffMs > 0 && cutoffMs >= enteredAtMs;

    // 反查同一 attempt 的提交，避免旧请求的迟到确认、被拒、历史截断或重复终态造成误判。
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

    // 取某个复合节点的第 offset 个子节点：子节点在扁平数组里隔着各自的子树，要经 _childIndices 查。
    private int Child(int index, int offset) => _childIndices[_childStarts[index] + offset];

    private void Queue(TimelineTriggerAction action)
    {
        if (action is TimelineVariableMutationAction mutation)
        {
            _pendingVariables.Add((mutation.Name, mutation.Value));
            return;
        }
        // 容量在 Publish 就保证了一个 Tick 内不可能超过 actionCapacity。
        _dispatched[_dispatchedCount++] = action;
    }

    private void ApplyPendingVariables()
    {
        // 这里的名字一定在 _variableValues 里：Publish 的编译期已经挡掉了没声明过的写入目标
        // （见 ProgramBuilder.Emit 的 TimelineVariableMutationAction 分支）。
        for (var index = 0; index < _pendingVariables.Count; index++)
        {
            var (name, value) = _pendingVariables[index];
            _variableValues[name] = value;
        }
        _pendingVariables.Clear();
    }

    private void ResetRun()
    {
        // 全部复位路径收口于此并递增 _runGeneration，使事实与树/变量保持同一 run 边界。
        _runGeneration++;
        ScopeHoldsBurst = false;
        Confirmations = ScopeTimeouts = PhaseBoundScopeExits = UnconfirmedCommands = UndecidableConfirmations = 0;
        _running = false;
        // 事实来源也属于这一次 run：run 结束后不再保留上一次的引用，下一次 run 只能读它自己被告知的那份。
        _facts = null;
        _dispatchedCount = 0;
        _pendingVariables.Clear();
        _phaseTracker.Reset();
        // 树在这一次 run 里整体重来：每个节点的完成位、游标与截止时刻都清掉。`_firedFrame`
        // 不在其中——它存的是帧号，而 `_frameIndex` 只增不减（Publish 之外没有重置点），
        // 所以上一个 run 留下的帧号在新 run 里天然不再相等，清了反而是多此一举。
        for (var index = 0; index < _kinds.Length; index++)
            ResetNode(index);
        // 变量回默认值：变量属于这一次 run。
        _variableValues.Clear();
        for (var index = 0; index < _variables.Length; index++)
            _variableValues[_variables[index].Name] = _variables[index].DefaultValue;
    }

    private void ResetNode(int index)
    {
        _done[index] = false;
        _cursor[index] = 0;
        // 刻意保留 _firedFrame：_frameIndex 只增不减使 ResetRun 自动失效旧值，而 loop 翻轮对 Delay 的清零由 Loop 分支按节点类型处理。
        _deadlineMs[index] = Unset;
        _confirmUndecidable[index] = false;
    }

    private const long Unset = long.MinValue;

    private static bool ValidateVariables(TimelineVariableDefinition[] definitions)
    {
        for (var index = 0; index < definitions.Length; index++)
        {
            var definition = definitions[index];
            if (string.IsNullOrWhiteSpace(definition.Name) || !Enum.IsDefined(definition.Kind) || definition.DefaultValue.Kind != definition.Kind)
                return false;
            for (var other = index + 1; other < definitions.Length; other++)
                if (string.Equals(definitions[other].Name, definition.Name, StringComparison.Ordinal))
                    return false;
        }
        return true;
    }

    // ─────────────────────────── 编译 ───────────────────────────
    // 把节点树按 DFS 前序摊平。父节点写完立刻写它的整棵子树，所以子区间恒为 [index+1, SubtreeEnd[index])。

    private enum NodeKind : byte { Sequence, Parallel, Loop, Wait, Delay, Action, Scope, Confirmed }

    private readonly record struct Program(
        NodeKind[] Kinds,
        int[] ChildStarts,
        int[] ChildCounts,
        int[] ChildIndices,
        int[] SubtreeEnds,
        int[] LoopTimes,
        TimelineParallelMode[] ParallelModes,
        long[] DelayMs,
        int[] PayloadIndex,
        int[] PayloadCounts,
        TimelineCondition[] Conditions,
        TimelineTriggerAction[] Actions,
        TimelineNode[] StrategyNodes,
        int NodeCount,
        int ActionCount);

    // 编译整棵树。规模上限在这里当**早停条件**：一旦顶到上限立刻收手，不把一棵注定被拒的树
    // 先摊平成数组再判——拒得早，峰值内存也就止步在容量附近。
    // 拒绝原因要分得开：形状非法是 InvalidValue，纯规模超限是 CapacityExceeded（spec 分开要求）。
    private static TimelineRejectionReason Compile(
        TimelineNode root,
        IReadOnlySet<string> declaredVariables,
        int nodeCapacity,
        int actionCapacity,
        out Program program)
    {
        var builder = new ProgramBuilder(declaredVariables, nodeCapacity, actionCapacity);
        if (!builder.Emit(root) || builder.NodeCount == 0)
        {
            program = default;
            return builder.TooLarge ? TimelineRejectionReason.CapacityExceeded : TimelineRejectionReason.InvalidValue;
        }

        program = new Program(
            builder.Kinds.ToArray(),
            builder.ChildStarts.ToArray(),
            builder.ChildCounts.ToArray(),
            builder.ChildIndices.ToArray(),
            builder.SubtreeEnds.ToArray(),
            builder.LoopTimes.ToArray(),
            builder.ParallelModes.ToArray(),
            builder.DelayMs.ToArray(),
            builder.PayloadIndex.ToArray(),
            builder.PayloadCounts.ToArray(),
            builder.Conditions.ToArray(),
            builder.Actions.ToArray(),
            builder.StrategyNodes.ToArray(),
            builder.NodeCount,
            builder.ActionCount);
        return TimelineRejectionReason.None;
    }

    private sealed class ProgramBuilder(IReadOnlySet<string> declaredVariables, int nodeCapacity, int actionCapacity)
    {
        public readonly List<NodeKind> Kinds = [];
        public readonly List<int> ChildStarts = [];
        public readonly List<int> ChildCounts = [];
        public readonly List<int> ChildIndices = [];
        public readonly List<int> SubtreeEnds = [];
        public readonly List<int> LoopTimes = [];
        public readonly List<TimelineParallelMode> ParallelModes = [];
        public readonly List<long> DelayMs = [];
        public readonly List<int> PayloadIndex = [];
        public readonly List<int> PayloadCounts = [];
        public readonly List<TimelineCondition> Conditions = [];
        public readonly List<TimelineTriggerAction> Actions = [];
        public readonly List<TimelineNode> StrategyNodes = [];
        public int NodeCount => Kinds.Count;
        public int ActionCount { get; private set; }

        /// <summary>是不是因为顶到规模上限才失败的——调用方据此返回 CapacityExceeded 而不是 InvalidValue。</summary>
        public bool TooLarge { get; private set; }

        // 写一个节点占位，返回它的下标；随后再回填 SubtreeEnd 与子索引。
        private int Reserve(NodeKind kind)
        {
            var index = Kinds.Count;
            Kinds.Add(kind);
            ChildStarts.Add(0);
            ChildCounts.Add(0);
            SubtreeEnds.Add(0);
            LoopTimes.Add(0);
            ParallelModes.Add(TimelineParallelMode.WaitAll);
            DelayMs.Add(0);
            PayloadIndex.Add(0);
            PayloadCounts.Add(0);
            return index;
        }

        // 复合节点：先给自己这组子节点占好连续的槽位，再逐个递归写子、回填子根下标。
        // 必须"先占位后回填"——内层 EmitChildren 会往同一个 ChildIndices 里追加，
        // 边递归边追加会让父节点这组槽位被内层的条目挤开，取到的就是别人的子节点。
        private bool EmitChildren(int index, TimelineNode[] children)
        {
            if (children.Length == 0)
                return false;
            ChildStarts[index] = ChildIndices.Count;
            ChildCounts[index] = children.Length;
            for (var offset = 0; offset < children.Length; offset++)
                ChildIndices.Add(0);

            for (var offset = 0; offset < children.Length; offset++)
            {
                // Emit 的第一件事就是 Reserve，所以 Kinds.Count 正是这个子节点将要占的下标。
                var childIndex = Kinds.Count;
                if (!Emit(children[offset]))
                    return false;
                ChildIndices[ChildStarts[index] + offset] = childIndex;
            }
            SubtreeEnds[index] = Kinds.Count;
            return true;
        }

        public bool Emit(TimelineNode node)
        {
            // 早停：节点数已经顶到上限，再往下摊平只会白白把数组撑大，而结果注定是拒。
            if (Kinds.Count >= nodeCapacity)
            {
                TooLarge = true;
                return false;
            }

            switch (node)
            {
                case TimelineSequenceNode sequence:
                    return EmitChildren(Reserve(NodeKind.Sequence), sequence.Children);

                case TimelineParallelNode parallel:
                    if (!Enum.IsDefined(parallel.Mode))
                        return false;
                    var parallelIndex = Reserve(NodeKind.Parallel);
                    ParallelModes[parallelIndex] = parallel.Mode;
                    return EmitChildren(parallelIndex, parallel.Children);

                case TimelineLoopNode loop:
                    // Times = 0 是无限循环；正数则限 1..MaxLoopTimes。
                    if (loop.Times < 0 || loop.Times > TimelineLimits.MaxLoopTimes)
                        return false;
                    var loopIndex = Reserve(NodeKind.Loop);
                    LoopTimes[loopIndex] = loop.Times;
                    if (!EmitChildren(loopIndex, loop.Children))
                        return false;
                    // 无限循环必须有让步点，否则一帧内会无限重入。有 wait/delay 时
                    // _firedFrame 保证每帧最多一轮；没有就是作者写错了，装载期直接拒。
                    return loop.Times != 0 || HasBlockingLeaf(loopIndex);

                case TimelineScopeNode scope:
                    if (scope.TimeoutMs is <= 0 or > TimelineLimits.MaxDelayMs)
                        return false;
                    var scopeIndex = Reserve(NodeKind.Scope);
                    PayloadIndex[scopeIndex] = StrategyNodes.Count;
                    StrategyNodes.Add(scope);
                    return EmitChildren(scopeIndex, scope.Children);

                case TimelineConfirmedNode confirmed:
                    if (string.IsNullOrWhiteSpace(confirmed.ActionKey.Value))
                        return false;
                    var confirmedIndex = Reserve(NodeKind.Confirmed);
                    PayloadIndex[confirmedIndex] = StrategyNodes.Count;
                    StrategyNodes.Add(confirmed);
                    SubtreeEnds[confirmedIndex] = Kinds.Count;
                    return true;

                case TimelineWaitNode wait:
                    if (!TimelineConditionEvaluator.Validate(wait.Condition))
                        return false;
                    var waitIndex = Reserve(NodeKind.Wait);
                    PayloadIndex[waitIndex] = Conditions.Count;
                    Conditions.Add(wait.Condition);
                    SubtreeEnds[waitIndex] = Kinds.Count;
                    return true;

                case TimelineDelayNode delay:
                    if (delay.DurationMs < 0 || delay.DurationMs > TimelineLimits.MaxDelayMs)
                        return false;
                    var delayIndex = Reserve(NodeKind.Delay);
                    DelayMs[delayIndex] = delay.DurationMs;
                    SubtreeEnds[delayIndex] = Kinds.Count;
                    return true;

                case TimelineActionNode action:
                    if (action.Actions.Length == 0)
                        return false;
                    // 同样是早停：动作总数超了就不必再往下走。
                    if (ActionCount + action.Actions.Length > actionCapacity)
                    {
                        TooLarge = true;
                        return false;
                    }
                    for (var offset = 0; offset < action.Actions.Length; offset++)
                    {
                        var item = action.Actions[offset];
                        if (!IsValidAction(item))
                            return false;
                        // 仅允许写入已声明变量，防止凭空注入新键供 ACR 经 RotationFactStore 读取。
                        if (item is TimelineVariableMutationAction mutation && !declaredVariables.Contains(mutation.Name))
                            return false;
                    }
                    var actionIndex = Reserve(NodeKind.Action);
                    PayloadIndex[actionIndex] = Actions.Count;
                    PayloadCounts[actionIndex] = action.Actions.Length;
                    Actions.AddRange(action.Actions);
                    ActionCount += action.Actions.Length;
                    SubtreeEnds[actionIndex] = Kinds.Count;
                    return true;

                default:
                    return false;
            }
        }

        // 这棵子树里有没有会阻塞的叶子（wait / delay）。无限循环必须至少有一个。
        private bool HasBlockingLeaf(int index)
        {
            for (var slot = index + 1; slot < SubtreeEnds[index]; slot++)
                if (Kinds[slot] is NodeKind.Wait or NodeKind.Delay or NodeKind.Confirmed)
                    return true;
            return false;
        }

        private static bool IsValidAction(TimelineTriggerAction action) => action switch
        {
            NamedCommandInvocationAction value => !string.IsNullOrWhiteSpace(value.Name),
            TimelineVariableMutationAction value => !string.IsNullOrWhiteSpace(value.Name),
            SettingMutationAction value => !string.IsNullOrWhiteSpace(value.MutationKey),
            HotkeyInvocationAction value => !string.IsNullOrWhiteSpace(value.HotkeyKey),
            ScriptInvocationAction value => !string.IsNullOrWhiteSpace(value.Entry),
            _ => false
        };
    }
}
