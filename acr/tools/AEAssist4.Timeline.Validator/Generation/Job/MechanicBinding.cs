using System.Globalization;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>
/// 双轴计划的机制语义锚点解析：把“阶段 + 技能 ID + 第 N 次出现”解析为副本轴上的具体事件。
/// 候选取自阶段节点内的事件，以及顶层 <see cref="TimelineSchedule.Events"/> 中
/// <see cref="TimelineEncounterEvent.PhaseId"/> 等于该阶段的事件；两者按
/// <see cref="TimelineEncounterEvent.OffsetMs"/>、<see cref="TimelineEncounterEvent.ImpactAtMs"/>
/// 升序排列。拒绝缺失、歧义、序号越界、同时间不可区分、无有效阶段与不可安全匹配的引用。
/// </summary>
public static class MechanicBinding
{
    /// <summary>
    /// 解析一条机制语义引用；<paramref name="occurrence"/> 从 1 起，省略时要求候选唯一。
    /// </summary>
    /// <exception cref="MechanicBindingException">引用缺失、歧义、越界、同时间或不可安全匹配。</exception>
    public static TimelineEncounterEvent Resolve(
        TimelineSchedule schedule,
        string phaseId,
        uint actionId,
        int? occurrence = null)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        var evaluation = Evaluate(schedule, phaseId, actionId, occurrence);
        if (evaluation.Failure is { } failure)
            throw new MechanicBindingException(failure, phaseId, actionId, occurrence, evaluation.Detail!);

        return evaluation.Resolved!;
    }

    /// <summary>
    /// 列出指定阶段内携带该技能 ID 的全部候选事件，按解析顺序（偏移、命中时刻、事件 ID）排列。
    /// 无候选时返回空列表；阶段非法、技能 ID 为 0 或候选归属矛盾时抛出与 <see cref="Resolve"/> 相同的异常。
    /// </summary>
    public static IReadOnlyList<TimelineEncounterEvent> EnumerateCandidates(
        TimelineSchedule schedule,
        string phaseId,
        uint actionId)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        var collection = CollectCandidates(schedule, phaseId, actionId);
        if (collection.Failure is { } failure)
            throw new MechanicBindingException(failure, phaseId, actionId, null, collection.Detail!);

        return collection.Ordered;
    }

    /// <summary>
    /// 审计整份副本轴：为每个阶段的每个技能 ID 生成逐序号引用，给出具体事件 ID 与时刻，
    /// 并把同时间竞争、事件归属矛盾、技能 ID 为 0 的缺口一并列出。
    /// 结果只含标量字段（不含事件对象），可直接 <c>JsonSerializer</c> 序列化为报告。
    /// 顶层无 <see cref="TimelineEncounterEvent.PhaseId"/> 的全局事件不参与阶段引用，也不计入缺口。
    /// </summary>
    public static MechanicBindingAudit Audit(TimelineSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        var references = new List<MechanicBindingAuditEntry>();
        var gaps = new List<MechanicBindingGap>();

        if (schedule.PhaseGraph is not { } graph)
        {
            foreach (var ev in schedule.Events)
            {
                if (ev.PhaseId is { } phaseId)
                {
                    gaps.Add(new MechanicBindingGap(
                        phaseId, ev.ActionId, ev.Id, ev.OffsetMs, MechanicBindingFailureKind.NoValidPhase,
                        $"top-level event '{ev.Id}' declares phase '{phaseId}' but the schedule has no phase graph."));
                }
            }

            return new MechanicBindingAudit(references, gaps);
        }

        var knownPhases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var phase in graph.Phases)
            knownPhases.Add(phase.Id);

        foreach (var ev in schedule.Events)
        {
            if (ev.PhaseId is { } phaseId && !knownPhases.Contains(phaseId))
            {
                gaps.Add(new MechanicBindingGap(
                    phaseId, ev.ActionId, ev.Id, ev.OffsetMs, MechanicBindingFailureKind.NoValidPhase,
                    $"top-level event '{ev.Id}' declares phase '{phaseId}' which is not declared in the phase graph."));
            }
        }

        foreach (var phase in graph.Phases)
        {
            var groups = new SortedDictionary<uint, List<TimelineEncounterEvent>>();

            foreach (var ev in schedule.Events)
            {
                if (ev.PhaseId is { } phaseId && string.Equals(phaseId, phase.Id, StringComparison.Ordinal))
                    AddToGroups(groups, ev);
            }

            foreach (var ev in phase.Events)
            {
                if (ev.PhaseId is { } declared && !string.Equals(declared, phase.Id, StringComparison.Ordinal))
                {
                    gaps.Add(new MechanicBindingGap(
                        phase.Id, ev.ActionId, ev.Id, ev.OffsetMs, MechanicBindingFailureKind.UnsafeMatch,
                        $"phase '{phase.Id}' contains event '{ev.Id}' declaring phaseId '{declared}'; phase attribution is contradictory."));
                    continue;
                }

                AddToGroups(groups, ev);
            }

            foreach (var (actionId, events) in groups)
            {
                if (actionId == 0)
                {
                    foreach (var ev in events)
                    {
                        gaps.Add(new MechanicBindingGap(
                            phase.Id, 0, ev.Id, ev.OffsetMs, MechanicBindingFailureKind.InvalidActionId,
                            $"event '{ev.Id}' has actionId 0 (no specific action) and cannot anchor a semantic reference."));
                    }

                    continue;
                }

                var ordered = Order(events);
                for (var index = 0; index < ordered.Count; index++)
                {
                    var occurrence = index + 1;
                    var evaluation = Evaluate(schedule, phase.Id, actionId, occurrence);
                    var candidate = ordered[index];
                    references.Add(new MechanicBindingAuditEntry(
                        new MechanicBindingReference(phase.Id, actionId, occurrence),
                        candidate.Id,
                        candidate.OffsetMs,
                        candidate.ImpactAtMs,
                        candidate.Kind,
                        candidate.Severity,
                        candidate.Name,
                        evaluation.Failure is null,
                        evaluation.Failure,
                        evaluation.Detail));
                }
            }
        }

        return new MechanicBindingAudit(references, gaps);
    }

    private static void AddToGroup(
        SortedDictionary<uint, List<TimelineEncounterEvent>> groups,
        TimelineEncounterEvent encounterEvent)
    {
        if (!groups.TryGetValue(encounterEvent.ActionId, out var events))
        {
            events = [];
            groups.Add(encounterEvent.ActionId, events);
        }

        events.Add(encounterEvent);
    }

    private static void AddToGroups(
        SortedDictionary<uint, List<TimelineEncounterEvent>> groups,
        TimelineEncounterEvent encounterEvent)
    {
        AddToGroup(groups, encounterEvent);
        foreach (var actionId in encounterEvent.ActionIds)
            AddToGroup(groups, actionId, encounterEvent);
    }

    private static void AddToGroup(
        SortedDictionary<uint, List<TimelineEncounterEvent>> groups,
        uint actionId,
        TimelineEncounterEvent encounterEvent)
    {
        if (!groups.TryGetValue(actionId, out var events))
        {
            events = [];
            groups.Add(actionId, events);
        }

        events.Add(encounterEvent);
    }

    private static CandidateCollection CollectCandidates(
        TimelineSchedule schedule,
        string phaseId,
        uint actionId)
    {
        if (string.IsNullOrWhiteSpace(phaseId))
            return Failure(MechanicBindingFailureKind.InvalidPhaseId, "phaseId must be non-empty.");

        if (actionId == 0)
        {
            return Failure(
                MechanicBindingFailureKind.InvalidActionId,
                "actionId 0 means no specific action and cannot anchor a semantic reference.");
        }

        if (schedule.PhaseGraph is not { } graph)
            return Failure(MechanicBindingFailureKind.NoValidPhase, "schedule has no phase graph.");

        TimelinePhase? phase = null;
        foreach (var candidate in graph.Phases)
        {
            if (string.Equals(candidate.Id, phaseId, StringComparison.Ordinal))
            {
                phase = candidate;
                break;
            }
        }

        if (phase is null)
        {
            var known = string.Join(", ", graph.Phases.Select(static p => p.Id));
            return Failure(
                MechanicBindingFailureKind.NoValidPhase,
                $"phase '{phaseId}' is not declared; known phases: [{known}].");
        }

        var candidates = new List<TimelineEncounterEvent>();
        foreach (var ev in schedule.Events)
        {
            if (ev.PhaseId is { } declaredPhase
                && string.Equals(declaredPhase, phase.Id, StringComparison.Ordinal)
                && ev.MatchesActionId(actionId))
            {
                candidates.Add(ev);
            }
        }

        foreach (var ev in phase.Events)
        {
            if (ev.PhaseId is { } declared && !string.Equals(declared, phase.Id, StringComparison.Ordinal))
            {
                if (ev.MatchesActionId(actionId))
                {
                    return Failure(
                        MechanicBindingFailureKind.UnsafeMatch,
                        $"phase '{phase.Id}' contains event '{ev.Id}' declaring phaseId '{declared}'; phase attribution is contradictory.");
                }

                continue;
            }

            if (ev.MatchesActionId(actionId))
                candidates.Add(ev);
        }

        var ordered = Order(candidates);
        foreach (var ev in ordered)
        {
            if (HasDuplicateId(schedule, ev.Id))
            {
                return Failure(
                    MechanicBindingFailureKind.UnsafeMatch,
                    $"event id '{ev.Id}' is declared more than once in the schedule; it cannot identify a single event.");
            }
        }

        return new CandidateCollection(ordered, null, null);
    }

    private static Evaluation Evaluate(
        TimelineSchedule schedule,
        string phaseId,
        uint actionId,
        int? occurrence)
    {
        var collection = CollectCandidates(schedule, phaseId, actionId);
        if (collection.Failure is { } collectionFailure)
            return new Evaluation(null, collectionFailure, collection.Detail);

        var ordered = collection.Ordered;
        if (ordered.Count == 0)
        {
            return new Evaluation(
                null,
                MechanicBindingFailureKind.Missing,
                $"phase '{phaseId}' has no event with actionId {actionId}.");
        }

        if (occurrence is null)
        {
            if (ordered.Count > 1)
            {
                return new Evaluation(
                    null,
                    MechanicBindingFailureKind.Ambiguous,
                    $"phase '{phaseId}' has {ordered.Count} events with actionId {actionId}; "
                    + $"pass occurrence (1-based), candidates: {DescribeCandidates(ordered, 0, ordered.Count - 1)}.");
            }

            return new Evaluation(ordered[0], null, null);
        }

        if (occurrence < 1)
        {
            return new Evaluation(
                null,
                MechanicBindingFailureKind.InvalidOccurrence,
                $"occurrence {occurrence} must be >= 1 (1-based).");
        }

        var index = occurrence.Value - 1;
        if (index >= ordered.Count)
        {
            return new Evaluation(
                null,
                MechanicBindingFailureKind.OccurrenceOutOfRange,
                $"occurrence {occurrence} exceeds {ordered.Count} matching event(s) in phase '{phaseId}' "
                + $"for actionId {actionId}.");
        }

        var start = index;
        while (start > 0 && SameTime(ordered[start - 1], ordered[index]))
            start--;

        var end = index;
        while (end + 1 < ordered.Count && SameTime(ordered[end + 1], ordered[index]))
            end++;

        if (end > start)
        {
            var selected = ordered[index];
            return new Evaluation(
                null,
                MechanicBindingFailureKind.SameTimeIndistinguishable,
                $"occurrences {start + 1}..{end + 1} in phase '{phaseId}' for actionId {actionId} share "
                + $"offsetMs={selected.OffsetMs} and impactAtMs={selected.ImpactAtMs} "
                + $"({DescribeCandidates(ordered, start, end)}); time cannot distinguish them.");
        }

        return new Evaluation(ordered[index], null, null);
    }

    private static bool SameTime(TimelineEncounterEvent left, TimelineEncounterEvent right) =>
        left.OffsetMs == right.OffsetMs && left.ImpactAtMs == right.ImpactAtMs;

    private static IReadOnlyList<TimelineEncounterEvent> Order(List<TimelineEncounterEvent> candidates) =>
        candidates
            .OrderBy(static ev => ev.OffsetMs)
            .ThenBy(static ev => ev.ImpactAtMs)
            .ThenBy(static ev => ev.Id, StringComparer.Ordinal)
            .ToArray();

    private static string DescribeCandidates(
        IReadOnlyList<TimelineEncounterEvent> ordered,
        int start,
        int end)
    {
        var builder = new StringBuilder();
        for (var index = start; index <= end; index++)
        {
            if (builder.Length > 0)
                builder.Append(", ");

            var ev = ordered[index];
            builder.Append(CultureInfo.InvariantCulture, $"'{ev.Id}'@{ev.OffsetMs}ms(+{ev.ImpactAtMs}ms)");
        }

        return builder.ToString();
    }

    private static bool HasDuplicateId(TimelineSchedule schedule, string eventId)
    {
        var count = 0;
        foreach (var ev in EnumerateAllEvents(schedule))
        {
            if (string.Equals(ev.Id, eventId, StringComparison.Ordinal) && ++count > 1)
                return true;
        }

        return false;
    }

    private static IEnumerable<TimelineEncounterEvent> EnumerateAllEvents(TimelineSchedule schedule)
    {
        foreach (var ev in schedule.Events)
            yield return ev;

        if (schedule.PhaseGraph is { } graph)
        {
            foreach (var phase in graph.Phases)
            {
                foreach (var ev in phase.Events)
                    yield return ev;
            }
        }
    }

    private static CandidateCollection Failure(MechanicBindingFailureKind failure, string detail) =>
        new([], failure, detail);

    private readonly record struct CandidateCollection(
        IReadOnlyList<TimelineEncounterEvent> Ordered,
        MechanicBindingFailureKind? Failure,
        string? Detail);

    private readonly record struct Evaluation(
        TimelineEncounterEvent? Resolved,
        MechanicBindingFailureKind? Failure,
        string? Detail);
}
