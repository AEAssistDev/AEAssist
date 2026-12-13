using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// 运行时阶段图状态机：根据 <see cref="TimelinePhaseGraph"/> 与每帧 <see cref="CombatFrame"/> 追踪当前阶段、
/// 优先级转移边与校准点；稳态 <see cref="Tick"/> 零堆分配。
/// </summary>
[Service]
public sealed class EncounterPhaseTracker
{
    // 可选中边沿与施法、登场使用相同的实体容量；不能按敌对列表的槽数截断。
    private const int MaxKnownActors = 256;

    private TimelinePhaseGraph? _graph;
    private CompiledPhase[] _phases = [];
    private int _initialPhaseIndex = -1;
    private int _phaseIndex = -1;
    private long _phaseStartMs;
    private long _clockOffsetMs;
    private int _transitionCount;
    private bool _running;
    private ulong _lastRuntimeSessionId;

    private bool[] _syncFired = [];

    private readonly (ulong Actor, uint Action)[] _activeCasts = new (ulong, uint)[MaxKnownActors];
    private int _activeCastCount;

    private readonly ulong[] _knownActors = new ulong[MaxKnownActors];
    private int _knownActorCount;
    private readonly TargetabilityEntry[] _targetability = new TargetabilityEntry[MaxKnownActors];
    private int _targetabilityCount;

    /// <summary>当前阶段状态快照。</summary>
    public TimelinePhaseState CurrentState { get; private set; }

    /// <summary>装载新的阶段图并预编译转移与索引；传入 null 时清空阶段追踪。</summary>
    public void SetGraph(TimelinePhaseGraph? graph)
    {
        _graph = graph;
        if (graph is null || graph.Phases.Count == 0)
        {
            _phases = [];
            _initialPhaseIndex = -1;
            _syncFired = [];
            Reset();
            return;
        }

        var count = graph.Phases.Count;
        var indexById = new Dictionary<string, int>(count, StringComparer.Ordinal);
        for (var index = 0; index < count; index++)
            indexById[graph.Phases[index].Id] = index;

        _initialPhaseIndex = indexById[graph.InitialPhaseId];
        var compiled = new CompiledPhase[count];
        var maxSyncPoints = 0;

        for (var index = 0; index < count; index++)
        {
            var phase = graph.Phases[index];
            var transitionCount = phase.Transitions.Count;
            var sortedTransitions = new TimelinePhaseTransition[transitionCount];
            for (var t = 0; t < transitionCount; t++)
                sortedTransitions[t] = phase.Transitions[t];

            // 稳定插入排序：按 Priority 降序，同优先级保持声明顺序（FirstWins）。
            for (var i = 1; i < sortedTransitions.Length; i++)
            {
                var key = sortedTransitions[i];
                var j = i - 1;
                while (j >= 0 && sortedTransitions[j].Priority < key.Priority)
                {
                    sortedTransitions[j + 1] = sortedTransitions[j];
                    j--;
                }
                sortedTransitions[j + 1] = key;
            }

            var targetIndices = new int[transitionCount];
            for (var t = 0; t < transitionCount; t++)
                targetIndices[t] = indexById[sortedTransitions[t].TargetPhaseId];

            var syncCount = phase.SyncPoints.Count;
            if (syncCount > maxSyncPoints)
                maxSyncPoints = syncCount;

            var syncPoints = new TimelinePhaseSyncPoint[syncCount];
            for (var s = 0; s < syncCount; s++)
                syncPoints[s] = phase.SyncPoints[s];

            var counted = new Dictionary<TimelinePhaseTrigger, int>();
            foreach (var transition in sortedTransitions)
                Register(transition.Trigger);
            foreach (var sync in syncPoints)
                Register(sync.Trigger);
            compiled[index] = new CompiledPhase(phase.Id, phase.Reentrant, sortedTransitions, targetIndices, syncPoints,
                counted, counted.Keys.ToArray());

            void Register(TimelinePhaseTrigger trigger)
            {
                if (trigger.Occurrence > 1)
                    counted.TryAdd(trigger, 0);
                foreach (var child in trigger.Children)
                    Register(child);
            }
        }

        _phases = compiled;
        _syncFired = maxSyncPoints > 0 ? new bool[maxSyncPoints] : [];
        Reset();
    }

    /// <summary>复位状态机回到初始阶段（脱战或运行时会话切换时调用）。</summary>
    public void Reset()
    {
        _running = false;
        _phaseIndex = _initialPhaseIndex;
        _phaseStartMs = 0;
        _clockOffsetMs = 0;
        _transitionCount = 0;
        _lastRuntimeSessionId = 0;
        if (_syncFired.Length > 0)
            Array.Clear(_syncFired);
        _activeCastCount = 0;
        if (_phaseIndex >= 0)
            _phases[_phaseIndex].ClearCounts();
        _knownActorCount = 0;
        _targetabilityCount = 0;
        CurrentState = _phaseIndex >= 0 && _phaseIndex < _phases.Length
            ? new TimelinePhaseState(_phases[_phaseIndex].Id, 0, 0)
            : default;
    }

    /// <summary>
    /// 推进一帧阶段状态机。脱战或会话变化时自动复位回 <see cref="TimelinePhaseGraph.InitialPhaseId"/>；
    /// 按优先级/声明顺序竞争转移边（FirstWins），并在同步点窗口内校准阶段时钟。
    /// </summary>
    public TimelinePhaseState Tick(in CombatFrame frame, IReadOnlyDictionary<string, TimelineValue>? variables = null)
    {
        if (_graph is null || _phases.Length == 0 || _initialPhaseIndex < 0)
        {
            CurrentState = default;
            return default;
        }

        if (frame.Encounter.InCombat != true)
        {
            if (_running || CurrentState.PhaseId is null)
                Reset();
            return CurrentState;
        }

        var nowMs = frame.Header.SampledAtMs;
        if (_running && frame.Header.RuntimeSessionId != _lastRuntimeSessionId)
            Reset();

        _lastRuntimeSessionId = frame.Header.RuntimeSessionId;

        if (!_running)
        {
            _running = true;
            _phaseIndex = _initialPhaseIndex;
            _phaseStartMs = nowMs;
            _clockOffsetMs = 0;
            _transitionCount = 0;
            if (_syncFired.Length > 0)
                Array.Clear(_syncFired);
        }

        var rawElapsed = Math.Max(0L, (nowMs - _phaseStartMs) + _clockOffsetMs);

        // 1. 评估当前阶段的转移边（已按 Priority 降序 + 声明顺序排列，FirstWins）。
        ref readonly var currentPhase = ref _phases[_phaseIndex];
        // 不受组合条件短路或同步窗开闭影响，每个计数条件每帧只观测一次。
        foreach (var trigger in currentPhase.Counted)
            currentPhase.Counts[trigger] += ObserveActions(trigger, in frame);
        var transitions = currentPhase.Transitions;
        for (var index = 0; index < transitions.Length; index++)
        {
            var targetIndex = currentPhase.TargetIndices[index];
            if (targetIndex == _phaseIndex && !_phases[targetIndex].Reentrant)
                continue;

            if (EvaluateTrigger(transitions[index].Trigger, rawElapsed, in frame, variables))
            {
                _phaseIndex = targetIndex;
                _phaseStartMs = nowMs;
                _clockOffsetMs = transitions[index].EntryOffsetMs;
                _transitionCount++;
                if (_syncFired.Length > 0)
                    Array.Clear(_syncFired);
                _phases[targetIndex].ClearCounts();
                rawElapsed = _clockOffsetMs;
                break;
            }
        }

        // 2. 评估当前阶段的时钟校准点。
        var syncPoints = _phases[_phaseIndex].SyncPoints;
        for (var index = 0; index < syncPoints.Length; index++)
        {
            if ((uint)index < (uint)_syncFired.Length && _syncFired[index])
                continue;

            var sync = syncPoints[index];
            var minMs = sync.ExpectedOffsetMs - sync.WindowBeforeMs;
            var maxMs = sync.ExpectedOffsetMs + sync.WindowAfterMs;
            if (rawElapsed < minMs || rawElapsed > maxMs)
                continue;

            if (EvaluateTrigger(sync.Trigger, rawElapsed, in frame, variables))
            {
                if ((uint)index < (uint)_syncFired.Length)
                    _syncFired[index] = true;
                _clockOffsetMs += sync.ExpectedOffsetMs - rawElapsed;
                rawElapsed = sync.ExpectedOffsetMs;
            }
        }

        // 3. 刷新实体边沿缓存（供下一帧检测 ActorSpawn 与 TargetableChanged）。
        RefreshEntityCaches(in frame);

        var state = new TimelinePhaseState(_phases[_phaseIndex].Id, rawElapsed, _transitionCount);
        CurrentState = state;
        return state;
    }

    private bool EvaluateTrigger(
        TimelinePhaseTrigger trigger,
        long phaseElapsedMs,
        in CombatFrame frame,
        IReadOnlyDictionary<string, TimelineValue>? variables)
    {
        switch (trigger.Kind)
        {
            case TimelinePhaseTriggerKind.Time:
                return phaseElapsedMs >= trigger.AtMs;

            case TimelinePhaseTriggerKind.HpBelow:
            {
                var entities = frame.Entities.Span;
                for (var index = 0; index < entities.Length; index++)
                {
                    ref readonly var entity = ref entities[index];
                    if (!MatchesEntityFilter(in entity, trigger.EntityDataId, trigger.BnpcNameId, defaultBossOnly: true))
                        continue;
                    if (entity.CurrentHp is not { } currentHp || entity.MaxHp is not (> 0 and var maxHp))
                        continue;
                    var percent = (currentHp * 100.0) / maxHp;
                    if (percent < trigger.HpPercent)
                        return true;
                }
                return false;
            }

            case TimelinePhaseTriggerKind.AbilityCast:
            case TimelinePhaseTriggerKind.ActionEffect:
                return trigger.Occurrence > 1
                    ? _phases[_phaseIndex].Counts[trigger] >= trigger.Occurrence
                    : ObserveActions(trigger, in frame) > 0;

            case TimelinePhaseTriggerKind.ActorSpawn:
            {
                var entities = frame.Entities.Span;
                for (var index = 0; index < entities.Length; index++)
                {
                    ref readonly var entity = ref entities[index];
                    if (trigger.NameId != 0 && entity.BattleNpcNameId != trigger.NameId)
                        continue;
                    if (trigger.EntityDataId is { } dataId && entity.DataId != dataId)
                        continue;
                    if (!ContainsKnownActor(entity.ObjectId))
                        return true;
                }
                return false;
            }

            case TimelinePhaseTriggerKind.TargetableChanged:
            {
                var entities = frame.Entities.Span;
                for (var index = 0; index < entities.Length; index++)
                {
                    ref readonly var entity = ref entities[index];
                    if (!MatchesEntityFilter(in entity, trigger.EntityDataId, trigger.BnpcNameId, defaultBossOnly: false))
                        continue;
                    if (entity.IsTargetable is not { } currentTargetable)
                        continue;
                    if (TryGetPreviousTargetable(entity.ObjectId, out var prevTargetable)
                        && prevTargetable != currentTargetable
                        && currentTargetable == trigger.Targetable)
                        return true;
                }
                return false;
            }

            case TimelinePhaseTriggerKind.Variable:
                return MatchVariable(variables, trigger.VariableName, trigger.VariableValue);

            case TimelinePhaseTriggerKind.Any:
            {
                var children = trigger.Children;
                for (var index = 0; index < children.Count; index++)
                {
                    if (EvaluateTrigger(children[index], phaseElapsedMs, in frame, variables))
                        return true;
                }
                return false;
            }

            case TimelinePhaseTriggerKind.All:
            {
                var children = trigger.Children;
                // 同 DataId 可能有多个分身。终末血量和退场边沿必须来自同一实例。
                if (children.Count == 2 && TryMatchRetirement(children[0], children[1], in frame, out var retired))
                    return retired;
                if (children.Count == 0)
                    return false;
                for (var index = 0; index < children.Count; index++)
                {
                    if (!EvaluateTrigger(children[index], phaseElapsedMs, in frame, variables))
                        return false;
                }
                return true;
            }

            case TimelinePhaseTriggerKind.VoiceLine:
            default:
                return false;
        }
    }

    private bool TryMatchRetirement(TimelinePhaseTrigger hp, TimelinePhaseTrigger edge, in CombatFrame frame, out bool retired)
    {
        retired = false;
        if (hp.Kind == TimelinePhaseTriggerKind.TargetableChanged)
            (hp, edge) = (edge, hp);
        if (hp.Kind != TimelinePhaseTriggerKind.HpBelow || edge.Kind != TimelinePhaseTriggerKind.TargetableChanged || edge.Targetable
            || hp.EntityDataId != edge.EntityDataId || hp.BnpcNameId != edge.BnpcNameId
            || (hp.EntityDataId is null && hp.BnpcNameId is null))
            return false;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsTargetable == false && MatchesEntityFilter(in entity, hp.EntityDataId, hp.BnpcNameId, false)
                && entity.MaxHp is > 0 and var max && entity.CurrentHp is { } current && current * 100.0 / max < hp.HpPercent
                && TryGetPreviousTargetable(entity.ObjectId, out var previous) && previous)
            {
                retired = true;
                break;
            }
        }
        return true;
    }

    private static bool MatchVariable(
        IReadOnlyDictionary<string, TimelineValue>? variables,
        string? name,
        string? expectedText)
    {
        if (variables is null || string.IsNullOrEmpty(name) || !variables.TryGetValue(name, out var value))
            return false;

        return value.Kind switch
        {
            TimelineValueKind.Utf8String => string.Equals(value.Utf8String, expectedText, StringComparison.Ordinal),
            TimelineValueKind.Bool => expectedText is not null
                && bool.TryParse(expectedText, out var expectedBool)
                && value.Bool == expectedBool,
            TimelineValueKind.Int64 or TimelineValueKind.DurationMs => expectedText is not null
                && long.TryParse(expectedText, CultureInfo.InvariantCulture, out var expectedInt)
                && value.Int64 == expectedInt,
            TimelineValueKind.FiniteDouble => expectedText is not null
                && double.TryParse(expectedText, CultureInfo.InvariantCulture, out var expectedDouble)
                && value.FiniteDouble == expectedDouble,
            _ => false,
        };
    }

    private static bool MatchesActorFilter(
        in CombatFrame frame,
        ulong actorObjectId,
        uint? entityDataId,
        uint? bnpcNameId)
    {
        if (entityDataId is null && bnpcNameId is null)
            return true;

        if (!FrameQuery.TryFindEntity(frame, actorObjectId, out var entity))
            return false;

        return MatchesEntityFilter(in entity, entityDataId, bnpcNameId, defaultBossOnly: false);
    }

    private int ObserveActions(TimelinePhaseTrigger trigger, in CombatFrame frame)
    {
        var kind = trigger.Kind == TimelinePhaseTriggerKind.AbilityCast ? CombatEventKind.CastStarted : CombatEventKind.ActionEffect;
        var observed = 0;
        foreach (ref readonly var ev in frame.Events.Events.Span)
            if (ev.Kind == kind && ev.ActionId == trigger.ActionId
                && MatchesActorFilter(in frame, ev.ActorObjectId, trigger.EntityDataId, trigger.BnpcNameId))
                observed++;
        if (kind != CombatEventKind.CastStarted)
            return observed;

        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.IsCasting != true || entity.CastActionId != trigger.ActionId
                || !MatchesEntityFilter(in entity, trigger.EntityDataId, trigger.BnpcNameId, false))
                continue;
            var seen = false;
            for (var i = 0; i < _activeCastCount; i++)
                if (_activeCasts[i] == (entity.ObjectId, trigger.ActionId))
                    seen = true;
            foreach (ref readonly var ev in frame.Events.Events.Span)
                if (ev.Kind == kind && ev.ActorObjectId == entity.ObjectId && ev.ActionId == trigger.ActionId)
                    seen = true;
            if (!seen)
                observed++;
        }
        return observed;
    }

    private static bool MatchesEntityFilter(
        in EntitySnapshot entity,
        uint? entityDataId,
        uint? bnpcNameId,
        bool defaultBossOnly)
    {
        if (entityDataId is { } dataId && entity.DataId != dataId)
            return false;
        if (bnpcNameId is { } nameId && entity.BattleNpcNameId != nameId)
            return false;
        if (defaultBossOnly && entityDataId is null && bnpcNameId is null && entity.IsBoss != true && entity.Category != CombatEntityCategory.Hostile)
            return false;
        return true;
    }

    private bool ContainsKnownActor(ulong objectId)
    {
        for (var index = 0; index < _knownActorCount; index++)
        {
            if (_knownActors[index] == objectId)
                return true;
        }
        return false;
    }

    private bool TryGetPreviousTargetable(ulong objectId, out bool targetable)
    {
        for (var index = 0; index < _targetabilityCount; index++)
        {
            if (_targetability[index].ObjectId == objectId)
            {
                targetable = _targetability[index].IsTargetable;
                return true;
            }
        }
        targetable = false;
        return false;
    }

    private void RefreshEntityCaches(in CombatFrame frame)
    {
        var entities = frame.Entities.Span;

        var actorCount = Math.Min(entities.Length, _knownActors.Length);
        _activeCastCount = 0;
        for (var index = 0; index < actorCount; index++)
        {
            _knownActors[index] = entities[index].ObjectId;
            if (entities[index].IsCasting == true && entities[index].CastActionId is { } action)
                _activeCasts[_activeCastCount++] = (entities[index].ObjectId, action);
        }
        _knownActorCount = actorCount;

        var targetabilityCount = 0;
        for (var index = 0; index < entities.Length && targetabilityCount < _targetability.Length; index++)
        {
            ref readonly var entity = ref entities[index];
            if (entity.IsTargetable is { } targetable)
                _targetability[targetabilityCount++] = new TargetabilityEntry(entity.ObjectId, targetable);
        }
        _targetabilityCount = targetabilityCount;
    }

    private readonly record struct TargetabilityEntry(ulong ObjectId, bool IsTargetable);

    private readonly record struct CompiledPhase(
        string Id,
        bool Reentrant,
        TimelinePhaseTransition[] Transitions,
        int[] TargetIndices,
        TimelinePhaseSyncPoint[] SyncPoints,
        Dictionary<TimelinePhaseTrigger, int> Counts,
        TimelinePhaseTrigger[] Counted)
    {
        public void ClearCounts()
        {
            foreach (var trigger in Counted)
                Counts[trigger] = 0;
        }
    }
}
