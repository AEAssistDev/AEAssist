using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;

namespace AEAssist4.Trust;

/// <summary>外部编排或攻略流派显式声明的疾跑需求窗口提示（可绑定阶段 ID 或全局时间偏移）。</summary>
public readonly record struct SprintWindowHint(
    string? PhaseId,
    long OffsetMs,
    string Tag,
    bool IsMandatory = true);

/// <summary>时间轴 63s 跨阶段疾跑预留评估快照（零堆分配值类型）。</summary>
public readonly record struct SprintReservationState(
    bool IsReservedForUpcomingMechanic,
    long? NextMandatoryWindowInMs,
    string? NextMandatoryWindowTag,
    bool IsDegradePlanRequired,
    string? NextMandatoryPhaseId = null);

/// <summary>
/// 63.0s 跨阶段疾跑预留顾问：沿当前阶段与 <see cref="TimelinePhaseGraph"/> 转移边的最短转阶段耗时下界
/// （防范压血跳阶段导致漏预留），前瞻未来 <c>63_000ms</c>（60s 疾跑冷却 + 3s 漂移）内的硬性疾跑需求，
/// 并在当前因 <see cref="SprintSchedulePriority.MandatoryHard"/> 破锁消费疾跑后自动标记未来 &lt;60s 硬窗需要降级替代方案。
/// 稳态评估零堆分配。
/// </summary>
[Service]
public sealed class TimelineSprintReservationAdvisor
{
    /// <summary>跨阶段疾跑前瞻预留窗口（毫秒）：60s 冷却 + 3s 时间轴漂移。</summary>
    public const long ReservationHorizonMs = 63_000;

    /// <summary>疾跑标准复唱时间（毫秒）。</summary>
    public const long SprintCooldownMs = 60_000;

    /// <summary>副本时间轴事件识别为硬性疾跑需求的标准标签之一。</summary>
    public const string SprintRequiredTag = "sprint_required";

    /// <summary>副本时间轴事件识别为硬性疾跑需求的标准标签之二。</summary>
    public const string MandatorySprintTag = "mandatory_sprint";

    private const int InlinePhaseCapacity = 64;

    private readonly CombatTimelineService? _timelineService;
    private long _lastHardSprintConsumedAtMs = long.MinValue;
    private string? _lastConsumedWindowKey;

    /// <summary>构造跨阶段疾跑预留顾问；<paramref name="timelineService"/> 可选以支持纯单测无宿主调用。</summary>
    public TimelineSprintReservationAdvisor(CombatTimelineService? timelineService = null)
    {
        _timelineService = timelineService;
    }

    /// <summary>判断某条时间轴事件标签是否为硬性疾跑需求标签。</summary>
    public static bool IsMandatorySprintTag(string? tag)
        => string.Equals(tag, SprintRequiredTag, StringComparison.OrdinalIgnoreCase)
           || string.Equals(tag, MandatorySprintTag, StringComparison.OrdinalIgnoreCase);

    /// <summary>判断在当前预留状态下是否允许消费疾跑；<see cref="SprintSchedulePriority.MandatoryHard"/> 可破除预留，非致命请求受 63s 预留封锁。</summary>
    public static bool AllowsSprintRequest(SprintSchedulePriority priority, in SprintReservationState reservation)
        => priority == SprintSchedulePriority.MandatoryHard || !reservation.IsReservedForUpcomingMechanic;

    /// <summary>记录一次因 <see cref="SprintSchedulePriority.MandatoryHard"/> 破锁消费疾跑的事件，用于激活后续 &lt;60s 硬窗的降级计划告警。</summary>
    public void NotifyMandatoryHardSprintConsumed(long nowMs, string? consumedWindowKey = null)
    {
        _lastHardSprintConsumedAtMs = nowMs;
        _lastConsumedWindowKey = string.IsNullOrWhiteSpace(consumedWindowKey) ? null : consumedWindowKey;
    }

    /// <summary>重置破锁消费记录（切图、重开或脱战时调用）。</summary>
    public void Reset()
    {
        _lastHardSprintConsumedAtMs = long.MinValue;
        _lastConsumedWindowKey = null;
    }

    /// <summary>使用绑定的 <see cref="CombatTimelineService"/> 评估当前帧 63s 跨阶段疾跑预留状态。</summary>
    public SprintReservationState Evaluate(
        long nowMs,
        float sprintCooldownRemainingMs = 0f,
        IReadOnlyList<SprintWindowHint>? declaredHints = null)
    {
        var schedule = _timelineService?.Current;
        var phaseState = _timelineService?.PhaseState ?? default;
        return Evaluate(schedule, phaseState, nowMs, sprintCooldownRemainingMs, declaredHints);
    }

    /// <summary>纯函数/状态评估入口：对给定时间轴快照与阶段状态执行 63s 最短耗时下界跨阶段前瞻。</summary>
    public SprintReservationState Evaluate(
        TimelineSchedule? schedule,
        TimelinePhaseState phaseState,
        long nowMs,
        float sprintCooldownRemainingMs = 0f,
        IReadOnlyList<SprintWindowHint>? declaredHints = null)
    {
        var hardBreakRemainingCdMs = ResolveHardBreakRemainingCooldownMs(nowMs, sprintCooldownRemainingMs);

        if (schedule is null && (declaredHints is null || declaredHints.Count == 0))
            return new SprintReservationState(false, null, null, false, null);

        var bestInMs = long.MaxValue;
        string? bestTag = null;
        string? bestPhaseId = null;

        var graph = schedule?.PhaseGraph;
        if (graph is { Phases.Count: > 0 })
        {
            EvaluatePhaseGraph(
                schedule!,
                graph,
                phaseState,
                declaredHints,
                hardBreakRemainingCdMs > 0 ? _lastConsumedWindowKey : null,
                ref bestInMs,
                ref bestTag,
                ref bestPhaseId);
        }
        else
        {
            var elapsedMs = Math.Max(0L, phaseState.PhaseElapsedMs);
            var skipKey = hardBreakRemainingCdMs > 0 ? _lastConsumedWindowKey : null;
            if (schedule is not null)
                ScanEvents(schedule.Events, null, elapsedMs, 0L, skipKey, ref bestInMs, ref bestTag, ref bestPhaseId);
            ScanHints(declaredHints, null, elapsedMs, 0L, skipKey, ref bestInMs, ref bestTag, ref bestPhaseId);
        }

        if (bestInMs > ReservationHorizonMs)
            return new SprintReservationState(false, null, null, false, null);

        var degradeRequired = hardBreakRemainingCdMs > 0 && bestInMs < hardBreakRemainingCdMs;
        return new SprintReservationState(
            IsReservedForUpcomingMechanic: true,
            NextMandatoryWindowInMs: bestInMs,
            NextMandatoryWindowTag: bestTag,
            IsDegradePlanRequired: degradeRequired,
            NextMandatoryPhaseId: bestPhaseId);
    }

    private long ResolveHardBreakRemainingCooldownMs(long nowMs, float sprintCooldownRemainingMs)
    {
        if (_lastHardSprintConsumedAtMs == long.MinValue)
            return 0L;

        if (nowMs < _lastHardSprintConsumedAtMs)
        {
            Reset();
            return 0L;
        }

        var elapsedSinceConsume = nowMs - _lastHardSprintConsumedAtMs;
        var modeledRemaining = elapsedSinceConsume >= SprintCooldownMs ? 0L : SprintCooldownMs - elapsedSinceConsume;
        var reportedRemaining = sprintCooldownRemainingMs > 0f && float.IsFinite(sprintCooldownRemainingMs)
            ? (long)MathF.Ceiling(sprintCooldownRemainingMs)
            : 0L;

        var effectiveRemaining = Math.Max(modeledRemaining, reportedRemaining);
        if (effectiveRemaining <= 0L)
        {
            Reset();
            return 0L;
        }

        return effectiveRemaining;
    }

    private static void EvaluatePhaseGraph(
        TimelineSchedule schedule,
        TimelinePhaseGraph graph,
        TimelinePhaseState phaseState,
        IReadOnlyList<SprintWindowHint>? declaredHints,
        string? skipWindowKeyAtZero,
        ref long bestInMs,
        ref string? bestTag,
        ref string? bestPhaseId)
    {
        var phases = graph.Phases;
        var count = phases.Count;
        var startIndex = FindPhaseIndex(phases, phaseState.PhaseId);
        var startElapsedMs = Math.Max(0L, phaseState.PhaseElapsedMs);
        if (startIndex < 0)
        {
            startIndex = FindPhaseIndex(phases, graph.InitialPhaseId);
            startElapsedMs = 0L;
        }
        if (startIndex < 0)
            return;

        // 零堆分配 Dijkstra（常规阶段数 <= 64 走 stackalloc；极端超大阶段图回退数组）。
        Span<long> distMs = count <= InlinePhaseCapacity ? stackalloc long[count] : new long[count];
        Span<bool> visited = count <= InlinePhaseCapacity ? stackalloc bool[count] : new bool[count];
        distMs.Fill(long.MaxValue);
        visited.Clear();
        distMs[startIndex] = 0L;

        for (var iter = 0; iter < count; iter++)
        {
            var u = -1;
            var uDist = long.MaxValue;
            for (var i = 0; i < count; i++)
            {
                if (!visited[i] && distMs[i] < uDist)
                {
                    uDist = distMs[i];
                    u = i;
                }
            }

            if (u < 0 || uDist > ReservationHorizonMs)
                break;

            visited[u] = true;
            var phase = phases[u];
            var phaseElapsedAtArrival = u == startIndex ? startElapsedMs : 0L;

            ScanPhaseWindow(
                schedule,
                phase,
                phaseElapsedAtArrival,
                uDist,
                declaredHints,
                u == startIndex ? skipWindowKeyAtZero : null,
                ref bestInMs,
                ref bestTag,
                ref bestPhaseId);

            // 沿出边按最短转阶段耗时下界松弛后继阶段。
            var transitions = phase.Transitions;
            for (var t = 0; t < transitions.Count; t++)
            {
                var transition = transitions[t];
                var targetIndex = FindPhaseIndex(phases, transition.TargetPhaseId);
                if (targetIndex < 0)
                    continue;

                var edgeMinDeltaMs = EstimateTransitionLowerBoundMs(schedule, phase, transition.Trigger, phaseElapsedAtArrival);
                var arriveAtMs = SaturatingAdd(uDist, edgeMinDeltaMs);
                if (arriveAtMs > ReservationHorizonMs)
                    continue;

                if (transition.EntryOffsetMs > 0)
                {
                    // 非零入口偏移（备用恢复锚点）不污染目标阶段 0 偏移的最短路径，直接扫描该偏移之后的硬窗。
                    ScanPhaseWindow(
                        schedule,
                        phases[targetIndex],
                        transition.EntryOffsetMs,
                        arriveAtMs,
                        declaredHints,
                        skipWindowKeyAtZero: null,
                        ref bestInMs,
                        ref bestTag,
                        ref bestPhaseId);
                }
                else if (arriveAtMs < distMs[targetIndex])
                {
                    distMs[targetIndex] = arriveAtMs;
                }
            }
        }
    }

    private static void ScanPhaseWindow(
        TimelineSchedule schedule,
        TimelinePhase phase,
        long phaseElapsedMs,
        long timeToReachPhaseMs,
        IReadOnlyList<SprintWindowHint>? declaredHints,
        string? skipWindowKeyAtZero,
        ref long bestInMs,
        ref string? bestTag,
        ref string? bestPhaseId)
    {
        ScanEvents(phase.Events, phase.Id, phaseElapsedMs, timeToReachPhaseMs, skipWindowKeyAtZero, ref bestInMs, ref bestTag, ref bestPhaseId);
        ScanGlobalEventsForPhase(schedule.Events, phase.Id, phaseElapsedMs, timeToReachPhaseMs, skipWindowKeyAtZero, ref bestInMs, ref bestTag, ref bestPhaseId);
        ScanHints(declaredHints, phase.Id, phaseElapsedMs, timeToReachPhaseMs, skipWindowKeyAtZero, ref bestInMs, ref bestTag, ref bestPhaseId);
    }

    private static void ScanEvents(
        IReadOnlyList<TimelineEncounterEvent> events,
        string? phaseId,
        long phaseElapsedMs,
        long baseTimeMs,
        string? skipWindowKeyAtZero,
        ref long bestInMs,
        ref string? bestTag,
        ref string? bestPhaseId)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            if (!TryGetMandatoryTag(ev.Tags, out var matchedTag))
                continue;

            var deltaMs = ev.OffsetMs - phaseElapsedMs;
            if (deltaMs < 0)
                continue;

            var totalInMs = SaturatingAdd(baseTimeMs, deltaMs);
            if (totalInMs == 0 && MatchesSkipKey(skipWindowKeyAtZero, ev.Id, matchedTag))
                continue;

            if (totalInMs <= ReservationHorizonMs && totalInMs < bestInMs)
            {
                bestInMs = totalInMs;
                bestTag = matchedTag;
                bestPhaseId = phaseId ?? ev.PhaseId;
            }
        }
    }

    private static void ScanGlobalEventsForPhase(
        IReadOnlyList<TimelineEncounterEvent> globalEvents,
        string phaseId,
        long phaseElapsedMs,
        long baseTimeMs,
        string? skipWindowKeyAtZero,
        ref long bestInMs,
        ref string? bestTag,
        ref string? bestPhaseId)
    {
        for (var i = 0; i < globalEvents.Count; i++)
        {
            var ev = globalEvents[i];
            if (!string.Equals(ev.PhaseId, phaseId, StringComparison.Ordinal))
                continue;
            if (!TryGetMandatoryTag(ev.Tags, out var matchedTag))
                continue;

            var deltaMs = ev.OffsetMs - phaseElapsedMs;
            if (deltaMs < 0)
                continue;

            var totalInMs = SaturatingAdd(baseTimeMs, deltaMs);
            if (totalInMs == 0 && MatchesSkipKey(skipWindowKeyAtZero, ev.Id, matchedTag))
                continue;

            if (totalInMs <= ReservationHorizonMs && totalInMs < bestInMs)
            {
                bestInMs = totalInMs;
                bestTag = matchedTag;
                bestPhaseId = phaseId;
            }
        }
    }

    private static void ScanHints(
        IReadOnlyList<SprintWindowHint>? hints,
        string? phaseId,
        long phaseElapsedMs,
        long baseTimeMs,
        string? skipWindowKeyAtZero,
        ref long bestInMs,
        ref string? bestTag,
        ref string? bestPhaseId)
    {
        if (hints is null || hints.Count == 0)
            return;

        for (var i = 0; i < hints.Count; i++)
        {
            var hint = hints[i];
            if (!hint.IsMandatory)
                continue;

            var phaseMatches = phaseId is null
                ? string.IsNullOrWhiteSpace(hint.PhaseId) || string.Equals(hint.PhaseId, "global", StringComparison.Ordinal)
                : string.Equals(hint.PhaseId, phaseId, StringComparison.Ordinal);
            if (!phaseMatches)
                continue;

            var deltaMs = hint.OffsetMs - phaseElapsedMs;
            if (deltaMs < 0)
                continue;

            var totalInMs = SaturatingAdd(baseTimeMs, deltaMs);
            var tag = string.IsNullOrWhiteSpace(hint.Tag) ? SprintRequiredTag : hint.Tag;
            if (totalInMs == 0 && MatchesSkipKey(skipWindowKeyAtZero, tag, tag))
                continue;

            if (totalInMs <= ReservationHorizonMs && totalInMs < bestInMs)
            {
                bestInMs = totalInMs;
                bestTag = tag;
                bestPhaseId = phaseId;
            }
        }
    }

    private static bool TryGetMandatoryTag(IReadOnlyList<string> tags, out string matchedTag)
    {
        for (var i = 0; i < tags.Count; i++)
        {
            var tag = tags[i];
            if (IsMandatorySprintTag(tag))
            {
                matchedTag = tag;
                return true;
            }
        }

        matchedTag = string.Empty;
        return false;
    }

    private static bool MatchesSkipKey(string? skipKey, string id, string tag)
        => skipKey is not null
           && (string.Equals(skipKey, id, StringComparison.OrdinalIgnoreCase)
               || string.Equals(skipKey, tag, StringComparison.OrdinalIgnoreCase));

    private static long EstimateTransitionLowerBoundMs(
        TimelineSchedule schedule,
        TimelinePhase phase,
        TimelinePhaseTrigger trigger,
        long phaseElapsedMs)
    {
        switch (trigger.Kind)
        {
            case TimelinePhaseTriggerKind.Time:
                return Math.Max(0L, trigger.AtMs - phaseElapsedMs);

            case TimelinePhaseTriggerKind.All:
                {
                    // All 要求所有子条件成立，耗时下界取各子条件的最大值。
                    var maxChild = 0L;
                    var children = trigger.Children;
                    for (var i = 0; i < children.Count; i++)
                    {
                        var childBound = EstimateTransitionLowerBoundMs(schedule, phase, children[i], phaseElapsedMs);
                        if (childBound > maxChild)
                            maxChild = childBound;
                    }
                    return maxChild;
                }

            case TimelinePhaseTriggerKind.Any:
                {
                    // Any 任一子条件成立即转阶段，耗时下界取各子条件的最小值。
                    var children = trigger.Children;
                    if (children.Count == 0)
                        return 0L;
                    var minChild = long.MaxValue;
                    for (var i = 0; i < children.Count; i++)
                    {
                        var childBound = EstimateTransitionLowerBoundMs(schedule, phase, children[i], phaseElapsedMs);
                        if (childBound < minChild)
                            minChild = childBound;
                    }
                    return minChild == long.MaxValue ? 0L : minChild;
                }

            case TimelinePhaseTriggerKind.AbilityCast:
            case TimelinePhaseTriggerKind.ActionEffect:
                {
                    var useImpact = trigger.Kind == TimelinePhaseTriggerKind.ActionEffect
                                    || trigger.CastStage == TimelineCastStage.Finish;
                    return TryFindNthActionEventTimeMs(
                        schedule,
                        phase,
                        trigger.ActionId,
                        trigger.Occurrence,
                        useImpact,
                        out var triggerAtMs)
                        ? Math.Max(0L, triggerAtMs - phaseElapsedMs)
                        : 0L;
                }

            default:
                // 血量压血（HpBelow）、实体退场/生成、状态、连线、变量等动态触发器可能被高输出提前触发，保守下界为 0ms。
                return 0L;
        }
    }

    private static bool TryFindNthActionEventTimeMs(
        TimelineSchedule schedule,
        TimelinePhase phase,
        uint actionId,
        int occurrence,
        bool useImpactTime,
        out long eventTimeMs)
    {
        eventTimeMs = 0L;
        if (actionId == 0 || occurrence <= 0)
            return false;

        // 零堆分配找出按时间升序排列的第 occurrence 个匹配事件（occurrence 上限 64）。
        var needed = Math.Min(occurrence, TimelinePhaseTrigger.MaxOccurrence);
        Span<long> smallest = stackalloc long[needed];
        var found = 0;

        CollectMatchingEvents(phase.Events, actionId, useImpactTime, smallest, ref found);
        var globalEvents = schedule.Events;
        for (var i = 0; i < globalEvents.Count; i++)
        {
            var ev = globalEvents[i];
            if (string.Equals(ev.PhaseId, phase.Id, StringComparison.Ordinal) && ev.MatchesActionId(actionId))
                InsertSortedBounded(smallest, ref found, useImpactTime ? ev.ImpactAtMs : ev.OffsetMs);
        }

        if (found < needed)
            return false;

        eventTimeMs = smallest[needed - 1];
        return true;
    }

    private static void CollectMatchingEvents(
        IReadOnlyList<TimelineEncounterEvent> events,
        uint actionId,
        bool useImpactTime,
        Span<long> smallest,
        ref int found)
    {
        for (var i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            if (ev.MatchesActionId(actionId))
                InsertSortedBounded(smallest, ref found, useImpactTime ? ev.ImpactAtMs : ev.OffsetMs);
        }
    }

    private static void InsertSortedBounded(Span<long> smallest, ref int found, long value)
    {
        var capacity = smallest.Length;
        if (found == capacity && value >= smallest[capacity - 1])
            return;

        var insertAt = found < capacity ? found : capacity - 1;
        if (found < capacity)
            found++;

        while (insertAt > 0 && smallest[insertAt - 1] > value)
        {
            smallest[insertAt] = smallest[insertAt - 1];
            insertAt--;
        }
        smallest[insertAt] = value;
    }

    private static int FindPhaseIndex(IReadOnlyList<TimelinePhase> phases, string? phaseId)
    {
        if (string.IsNullOrWhiteSpace(phaseId))
            return -1;
        for (var i = 0; i < phases.Count; i++)
        {
            if (string.Equals(phases[i].Id, phaseId, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    private static long SaturatingAdd(long a, long b)
        => a >= long.MaxValue - b ? long.MaxValue : a + b;
}
