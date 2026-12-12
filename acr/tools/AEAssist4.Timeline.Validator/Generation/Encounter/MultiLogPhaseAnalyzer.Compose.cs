using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

// MultiLogPhaseAnalyzer 的机械合成阶段：读取作者编写的阶段规格 + 分析包，产出 schema v4 副本轴。
// 脚本只负责按阶段搬运对齐事件、推导同步点与停手窗；阶段边界与跳转条件完全来自规格。
public static partial class MultiLogPhaseAnalyzer
{
    /// <summary>atMs 阶段锚点吸附的默认容差：找不到这么近的事件就报错，避免把阶段切在错的地方。</summary>
    private const long DefaultAnchorToleranceMs = 5_000L;

    /// <summary>
    /// 按作者阶段规格合成副本轴：规格决定阶段边界与转移条件，事件/同步点/停手窗由对齐数据机械推导。
    /// </summary>
    public static EncounterGenerationResult ComposeFromSpec(
        EncounterAnalysisDocument analysis,
        EncounterPhaseSpecDocument spec,
        EncounterAnalysisOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(spec);

        if (spec.Phases.Count == 0)
            throw new InvalidOperationException("Phase spec must declare at least one phase.");
        if (!string.IsNullOrWhiteSpace(spec.EncounterId)
            && !string.Equals(spec.EncounterId, analysis.EncounterId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Phase spec encounterId '{spec.EncounterId}' does not match analysis '{analysis.EncounterId}'.");
        }

        options ??= new EncounterAnalysisOptions
        {
            EncounterId = analysis.EncounterId,
            Title = analysis.Title,
            TerritoryId = analysis.TerritoryId,
            ContentId = analysis.ContentId,
            FflogsEncounterId = analysis.FflogsEncounterId,
            ZoneId = analysis.ZoneId,
            Patch = analysis.Patch,
            StableTimeStdDevMs = analysis.StableTimeStdDevMs,
            DivergentTimeStdDevMs = analysis.DivergentTimeStdDevMs,
        };

        if (analysis.Fights.Count == 0)
            throw new InvalidOperationException("Analysis contains no fights.");

        var evidence = new List<EncounterEvidenceEntry>();
        var unresolved = new List<EncounterUnresolvedEntry>(analysis.Unresolved);

        var phaseIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var phase in spec.Phases)
        {
            if (string.IsNullOrWhiteSpace(phase.Id))
                throw new InvalidOperationException("Phase spec contains a phase without id.");
            if (!phaseIds.Add(phase.Id))
                throw new InvalidOperationException($"Duplicate phase id '{phase.Id}' in phase spec.");
        }

        var fights = BuildSyntheticFights(analysis);
        var lengthMs = analysis.LengthMs;
        var phaseCount = spec.Phases.Count;
        var anchors = new long[phaseCount][];
        var ends = new long[phaseCount][];

        // 1. 逐阶段解析每场战斗的锚点。
        for (var p = 0; p < phaseCount; p++)
        {
            anchors[p] = new long[fights.Count];
            if (p == 0 && spec.Phases[p].Start is null)
                continue;
            anchors[p] = ResolvePhaseAnchors(analysis, spec.Phases[p], fights, p > 0 ? anchors[p - 1] : null, unresolved);
        }

        // 2. 阶段终点 = 下一阶段锚点，末阶段 = 战斗总长。
        for (var p = 0; p < phaseCount; p++)
        {
            ends[p] = new long[fights.Count];
            for (var i = 0; i < fights.Count; i++)
                ends[p][i] = p + 1 < phaseCount ? anchors[p + 1][i] : lengthMs;
        }

        // 2b. 各阶段锚点中位数，供“第 N 次”触发器的兜底时间使用。
        var anchorMsById = new Dictionary<string, long>(phaseCount, StringComparer.Ordinal);
        for (var p = 0; p < phaseCount; p++)
            anchorMsById[spec.Phases[p].Id] = (long)Math.Round(Median(anchors[p].Select(static a => (double)a)));

        // 3. 按每场战斗的锚点把对齐事件投票分配到阶段。
        var phaseEvents = new List<AlignedEvent>[phaseCount];
        for (var p = 0; p < phaseCount; p++)
            phaseEvents[p] = [];
        AssignAlignedEventsToPhases(analysis, anchors, phaseEvents, unresolved);

        // 4. 逐阶段生成事件、同步点、停手窗与转移边。
        var phases = new List<TimelinePhase>(phaseCount);
        var metrics = new Dictionary<string, double>();
        var totalEvents = 0;
        var totalSyncPoints = 0;

        for (var p = 0; p < phaseCount; p++)
        {
            var specPhase = spec.Phases[p];
            var isTerminal = p == phaseCount - 1;
            var phaseFights = BuildPhaseFights(fights, anchors[p], ends[p]);
            var minPresence = Math.Max(1, (int)Math.Ceiling(fights.Count * 0.75));
            var backbone = phaseEvents[p].Where(a => a.Observations.Count >= minPresence).ToList();
            // 与旧单阶段路径一致：骨干（>=75% 日志）＋ 仅慢速桶出现的尾段机制（标 skippable）。
            var selected = SelectTerminalEvents(phaseEvents[p], backbone, phaseFights);
            var materialized = MaterializePhaseEvents(
                specPhase.Id,
                0L,
                selected,
                phaseFights,
                options,
                unresolved);

            var syncPoints = BuildSyncPoints(backbone, 0L, options);
            var windows = ComposeWindows(
                analysis.Fights
                    .SelectMany((fight, index) => fight.DowntimeWindows.Select(w => (FightIndex: index, Window: w)))
                    .Where(entry => entry.FightIndex < fights.Count)
                    .Select(entry => (entry.FightIndex, Window: ClipWindow(entry.Window, anchors[p][entry.FightIndex], ends[p][entry.FightIndex])))
                    .Where(entry => entry.Window is not null)
                    .Select(entry => (entry.FightIndex, Window: entry.Window!.Value)),
                Math.Max(1_000L, (long)Math.Round(Median(Enumerable.Range(0, fights.Count).Select(i => (double)(ends[p][i] - anchors[p][i]))))),
                fights.Count);

            var transitions = ResolveTransitions(specPhase, phaseIds, anchorMsById[specPhase.Id], anchorMsById);
            phases.Add(new TimelinePhase(
                specPhase.Id,
                specPhase.Name,
                entryTrigger: null,
                windows: windows,
                events: materialized,
                transitions: transitions,
                syncPoints: syncPoints,
                reentrant: specPhase.Reentrant ?? false));

            totalEvents += materialized.Count;
            totalSyncPoints += syncPoints.Count;
            metrics[$"{specPhase.Id}.events"] = materialized.Count;
            metrics[$"{specPhase.Id}.syncPoints"] = syncPoints.Count;
            metrics[$"{specPhase.Id}.anchorMedianMs"] = Math.Round(Median(anchors[p].Select(static a => (double)a)));

            var boundary = Median(anchors[p].Select(static a => (double)a));
            evidence.Add(new EncounterEvidenceEntry(
                "phase-boundary",
                BuildPhaseClaim(specPhase, boundary, p == 0),
                [analysis.EncounterId],
                new Dictionary<string, double>
                {
                    ["anchorMedianMs"] = Math.Round(boundary),
                    ["eventCount"] = materialized.Count,
                    ["syncPointCount"] = syncPoints.Count,
                }));
        }

        metrics["phaseCount"] = phaseCount;
        metrics["eventCount"] = totalEvents;
        metrics["syncPointCount"] = totalSyncPoints;

        evidence.Insert(0, new EncounterEvidenceEntry(
            "phase-spec",
            $"Phase segmentation authored by {spec.Author ?? "unknown"}: "
            + string.Join(" -> ", spec.Phases.Select(static phase => phase.Id))
            + $" ({phaseCount} phases, {totalEvents} events).",
            [analysis.Schema, analysis.EncounterId],
            metrics));

        var graph = new TimelinePhaseGraph(spec.Phases[0].Id, phases);
        var schedule = new TimelineSchedule(
            lengthMs,
            analysis.Segments,
            [],
            analysis.Targets.ToArray(),
            [],
            [],
            graph);

        return new EncounterGenerationResult(
            options.EncounterId,
            !string.IsNullOrWhiteSpace(options.Title) ? options.Title! : analysis.Title,
            options.TerritoryId,
            options.ContentId,
            options.FflogsEncounterId,
            options.ZoneId,
            options.Patch,
            schedule,
            evidence,
            unresolved);
    }

    private static string BuildPhaseClaim(EncounterPhaseSpecPhase phase, double anchorMedianMs, bool isInitial)
    {
        var name = string.IsNullOrWhiteSpace(phase.Name) ? string.Empty : " " + phase.Name;
        var start = isInitial
            ? "0.0s (initial phase)"
            : (anchorMedianMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s (median anchor)";
        var claim = phase.Id + name + " starts at " + start;
        if (!string.IsNullOrWhiteSpace(phase.Rationale))
            claim += ": " + phase.Rationale;
        return claim;
    }

    private static List<NormalizedFight> BuildSyntheticFights(EncounterAnalysisDocument analysis)
    {
        var fights = new List<NormalizedFight>(analysis.Fights.Count);
        for (var i = 0; i < analysis.Fights.Count; i++)
        {
            var fight = analysis.Fights[i];
            var bucket = Enum.TryParse<KillTimeBucket>(fight.Bucket, ignoreCase: true, out var parsed)
                ? parsed
                : KillTimeBucket.Median;
            fights.Add(new NormalizedFight
            {
                ReportCode = fight.ReportCode,
                FightId = fight.FightId,
                DurationMs = fight.DurationMs,
                Bucket = bucket,
                BucketString = fight.Bucket,
            });
        }

        return fights;
    }

    private static long[] ResolvePhaseAnchors(
        EncounterAnalysisDocument analysis,
        EncounterPhaseSpecPhase phase,
        List<NormalizedFight> fights,
        long[]? previousAnchors,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var anchorSpec = phase.Start
            ?? throw new InvalidOperationException($"Phase '{phase.Id}' requires a 'start' anchor.");
        var anchorEvent = ResolveAnchorEvent(analysis, phase.Id, anchorSpec);
        var observed = anchorEvent.OffsetsMs
            .Where(static offset => offset is not null)
            .Select(static offset => (double)offset!.Value)
            .ToList();
        if (observed.Count == 0)
            throw new InvalidOperationException($"Phase '{phase.Id}' anchor action {anchorEvent.ActionId} has no observations.");
        var median = Median(observed);

        var result = new long[fights.Count];
        for (var i = 0; i < fights.Count; i++)
        {
            var offset = anchorEvent.OffsetsMs[i];
            if (offset is null)
            {
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"missing-anchor-{phase.Id}-{i}",
                    "missing-anchor",
                    $"Phase '{phase.Id}' anchor action {anchorEvent.ActionId} (occurrence {anchorEvent.Occurrence}) is absent in fight #{i}; using the cross-log median.",
                    $"Anchor {median:0}ms."));
            }

            var value = offset ?? (long)Math.Round(median);
            if (previousAnchors is not null && value <= previousAnchors[i])
            {
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"anchor-order-{phase.Id}-{i}",
                    "anchor-order",
                    $"Phase '{phase.Id}' anchor in fight #{i} ({value}ms) does not advance past the previous phase ({previousAnchors[i]}ms).",
                    $"Clamped to {previousAnchors[i] + 1_000}ms."));
                value = previousAnchors[i] + 1_000;
            }

            result[i] = Math.Clamp(value, 0L, Math.Max(0L, fights[i].DurationMs - 1_000));
        }

        return result;
    }

    private static EncounterAnalysisEvent ResolveAnchorEvent(
        EncounterAnalysisDocument analysis,
        string phaseId,
        EncounterPhaseAnchor anchor)
    {
        if (anchor.ActionId is { } actionId)
        {
            var matches = analysis.Events
                .Where(e => e.ActionId == actionId && (anchor.Occurrence is null || e.Occurrence == anchor.Occurrence))
                .OrderBy(static e => e.Occurrence)
                .ToList();
            return matches.Count > 0
                ? matches[0]
                : throw new InvalidOperationException(
                    $"Phase '{phaseId}' anchor actionId {actionId}"
                    + (anchor.Occurrence is { } occurrence ? $" occurrence {occurrence}" : string.Empty)
                    + " was not observed in the analysis events.");
        }

        if (anchor.AtMs is { } atMs)
        {
            // 取最接近 atMs 的事件：阶段锚点必须与转移触发时刻重合（运行时进入新阶段会重置阶段时钟），
            // 因此作者通常直接把“上一阶段结束的时刻”写成 atMs，脚本吸附到那里附近的那条事件上。
            var tolerance = anchor.ToleranceMs ?? DefaultAnchorToleranceMs;
            EncounterAnalysisEvent? best = null;
            var bestDistance = double.MaxValue;
            foreach (var candidate in analysis.Events)
            {
                var observed = candidate.OffsetsMs
                    .Where(static offset => offset is not null)
                    .Select(static offset => (double)offset!.Value)
                    .ToList();
                if (observed.Count == 0)
                    continue;

                var distance = Math.Abs(Median(observed) - atMs);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }

            if (best is null)
                throw new InvalidOperationException($"Phase '{phaseId}' anchor atMs {atMs} could not be snapped: the analysis has no observed events.");

            if (bestDistance > tolerance)
            {
                throw new InvalidOperationException(
                    $"Phase '{phaseId}' anchor atMs {atMs} found no event within ±{tolerance}ms "
                    + $"(nearest is {bestDistance:0}ms away: action {best.ActionId} '{best.Name}', occurrence {best.Occurrence}). "
                    + "Fix the anchor time or raise toleranceMs.");
            }

            return best;
        }

        throw new InvalidOperationException($"Phase '{phaseId}' anchor must set 'actionId' or 'atMs'.");
    }

    private static int PhaseIndexForOffset(long[][] anchors, int fightIndex, long offsetMs)
    {
        for (var p = anchors.Length - 1; p > 0; p--)
        {
            if (offsetMs >= anchors[p][fightIndex])
                return p;
        }

        return 0;
    }

    private static void AssignAlignedEventsToPhases(
        EncounterAnalysisDocument analysis,
        long[][] anchors,
        List<AlignedEvent>[] phaseEvents,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var phaseCount = anchors.Length;
        foreach (var analysisEvent in analysis.Events)
        {
            var votes = new int[phaseCount];
            for (var i = 0; i < analysis.Fights.Count && i < analysisEvent.OffsetsMs.Count; i++)
            {
                if (analysisEvent.OffsetsMs[i] is { } offset)
                    votes[PhaseIndexForOffset(anchors, i, offset)]++;
            }

            var totalVotes = votes.Sum();
            if (totalVotes == 0)
                continue;

            var assigned = 0;
            for (var p = 1; p < phaseCount; p++)
            {
                if (votes[p] > votes[assigned])
                    assigned = p;
            }

            if (votes[assigned] < totalVotes)
            {
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"straddling-{analysisEvent.ActionId}-{analysisEvent.Occurrence}",
                    "straddling-phase-boundary",
                    $"Event {analysisEvent.Name ?? analysisEvent.ActionId.ToString(CultureInfo.InvariantCulture)} "
                    + $"({analysisEvent.ActionId}) is observed in different phases across logs ({votes[assigned]}/{totalVotes} in the majority phase); "
                    + "minority observations are excluded from the phase timeline.",
                    $"Assigned to the majority phase."));
            }

            var observations = new List<EventObservation>();
            for (var i = 0; i < analysis.Fights.Count && i < analysisEvent.OffsetsMs.Count; i++)
            {
                if (analysisEvent.OffsetsMs[i] is not { } offset)
                    continue;
                if (PhaseIndexForOffset(anchors, i, offset) != assigned)
                    continue;
                observations.Add(new EventObservation(i, ToNormalizedEvent(analysisEvent, offset - anchors[assigned][i])));
            }

            if (observations.Count == 0)
                continue;

            phaseEvents[assigned].Add(new AlignedEvent(
                (analysisEvent.ActionId, analysisEvent.Occurrence),
                observations[0].Event,
                observations));
        }
    }

    private static NormalizedEvent ToNormalizedEvent(EncounterAnalysisEvent source, long relativeOffsetMs) =>
        new(
            source.ActionId,
            source.Name,
            Math.Max(0L, relativeOffsetMs),
            source.CastMs,
            source.ImpactOffsetMs,
            ParseEnum<TimelineEncounterEventKind>(source.Kind, source.Name, source.ActionId),
            ParseEnum<TimelineDamageType>(source.DamageType, source.Name, source.ActionId),
            ParseEnum<TimelineEventSeverity>(source.Severity, source.Name, source.ActionId),
            source.HpBeforePercent);

    private static TEnum ParseEnum<TEnum>(string text, string? name, uint actionId)
        where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(text, ignoreCase: true, out var value)
            ? value
            : throw new InvalidOperationException(
                $"Analysis event {name ?? actionId.ToString(CultureInfo.InvariantCulture)} ({actionId}) has unsupported {typeof(TEnum).Name} '{text}'.");

    private static List<NormalizedFight> BuildPhaseFights(List<NormalizedFight> fights, long[] anchors, long[] ends)
    {
        var result = new List<NormalizedFight>(fights.Count);
        for (var i = 0; i < fights.Count; i++)
        {
            var source = fights[i];
            result.Add(new NormalizedFight
            {
                ReportCode = source.ReportCode,
                FightId = source.FightId,
                EncounterId = source.EncounterId,
                EncounterName = source.EncounterName,
                ZoneId = source.ZoneId,
                DurationMs = Math.Max(1_000L, ends[i] - anchors[i]),
                Bucket = source.Bucket,
                BucketString = source.BucketString,
            });
        }

        return result;
    }

    private static TimelineInterval? ClipWindow(TimelineInterval window, long startMs, long endMs)
    {
        var start = Math.Max(window.StartMs, startMs);
        var end = Math.Min(window.EndMs, endMs);
        return end > start ? new TimelineInterval(start - startMs, end - startMs) : null;
    }

    private static IReadOnlyList<TimelinePhaseScript> ComposeWindows(
        IEnumerable<(int FightIndex, TimelineInterval Window)> windows,
        long phaseDurationMs,
        int fightCount)
    {
        var clusters = new List<(List<TimelineInterval> Windows, HashSet<int> Fights)>();
        foreach (var (fightIndex, window) in windows.OrderBy(static w => w.Window.StartMs))
        {
            var cluster = clusters.FirstOrDefault(c => c.Windows.Any(existing =>
                Math.Min(existing.EndMs, window.EndMs) > Math.Max(existing.StartMs, window.StartMs)));
            if (cluster.Windows is null)
                clusters.Add(([window], [fightIndex]));
            else
            {
                cluster.Windows.Add(window);
                cluster.Fights.Add(fightIndex);
            }
        }

        var minSupport = Math.Max(1, (int)Math.Ceiling(fightCount * 0.70));
        var result = new List<TimelinePhaseScript>();
        foreach (var (group, fightsCovered) in clusters)
        {
            if (fightsCovered.Count < minSupport)
                continue;

            var startMs = (long)Math.Round(Median(group.Select(static w => (double)w.StartMs)));
            var endMs = (long)Math.Round(Median(group.Select(static w => (double)w.EndMs)));
            startMs = Math.Clamp(startMs, 0L, Math.Max(0L, phaseDurationMs - 1));
            endMs = Math.Clamp(endMs, startMs + 1, phaseDurationMs);
            if (endMs <= startMs)
                continue;

            result.Add(new TimelinePhaseScript(startMs, endMs - startMs, TimelineWindowFlags.Untargetable));
        }

        result.Sort(static (left, right) => left.OffsetMs.CompareTo(right.OffsetMs));
        return result;
    }

    private static IReadOnlyList<TimelinePhaseTransition> ResolveTransitions(
        EncounterPhaseSpecPhase phase,
        HashSet<string> phaseIds,
        long sourceAnchorMs,
        IReadOnlyDictionary<string, long> anchorMsById)
    {
        if (phase.Transitions is not { Count: > 0 })
            return [];

        var result = new List<TimelinePhaseTransition>(phase.Transitions.Count);
        foreach (var transition in phase.Transitions)
        {
            if (string.IsNullOrWhiteSpace(transition.To))
                throw new InvalidOperationException($"Phase '{phase.Id}' has a transition without target phase.");
            if (!phaseIds.Contains(transition.To))
                throw new InvalidOperationException($"Phase '{phase.Id}' transition target '{transition.To}' is not declared.");
            if (transition.Trigger is null)
                throw new InvalidOperationException($"Phase '{phase.Id}' transition to '{transition.To}' is missing a trigger.");

            var trigger = WrapOccurrenceBackstop(
                ResolveTrigger(transition.Trigger, phase.Id),
                transition.Trigger,
                sourceAnchorMs,
                transition.To,
                anchorMsById);

            result.Add(new TimelinePhaseTransition(
                transition.To,
                trigger,
                transition.Priority));
        }

        return result;
    }

    /// <summary>
    /// “第 N 次读条”无法确认时补一条时间兜底：若第 N 次观测缺失（例如读条在上一阶段就已开始），
    /// 阶段仍会在目标锚点后 5 秒推进，避免状态机永久卡在旧阶段。
    /// </summary>
    private static TimelinePhaseTrigger WrapOccurrenceBackstop(
        TimelinePhaseTrigger trigger,
        EncounterTriggerSpec spec,
        long sourceAnchorMs,
        string targetPhaseId,
        IReadOnlyDictionary<string, long> anchorMsById)
    {
        if (spec.Occurrence is not > 1)
            return trigger;
        if (spec.Kind is not ("ability-cast" or "action-effect"))
            return trigger;
        if (!anchorMsById.TryGetValue(targetPhaseId, out var targetAnchorMs))
            return trigger;

        var backstopMs = Math.Max(1_500L, targetAnchorMs - sourceAnchorMs + 5_000L);
        return TimelinePhaseTrigger.Any([trigger, TimelinePhaseTrigger.Time(backstopMs)]);
    }

    private static TimelinePhaseTrigger ResolveTrigger(EncounterTriggerSpec spec, string phaseId)
    {
        switch (spec.Kind)
        {
            case "time":
                return TimelinePhaseTrigger.Time(spec.AtMs
                    ?? throw new InvalidOperationException($"Phase '{phaseId}' has a 'time' trigger without atMs."));
            case "hp-below":
                return TimelinePhaseTrigger.HpBelow(
                    (float)(spec.HpPercent
                        ?? throw new InvalidOperationException($"Phase '{phaseId}' has an 'hp-below' trigger without hpPercent.")),
                    null,
                    spec.BnpcNameId);
            case "ability-cast":
                return TimelinePhaseTrigger.AbilityCast(
                    spec.ActionId ?? throw new InvalidOperationException($"Phase '{phaseId}' has an 'ability-cast' trigger without actionId."),
                    null,
                    spec.BnpcNameId,
                    spec.Occurrence ?? 1);
            case "action-effect":
                return TimelinePhaseTrigger.ActionEffect(
                    spec.ActionId ?? throw new InvalidOperationException($"Phase '{phaseId}' has an 'action-effect' trigger without actionId."),
                    null,
                    spec.BnpcNameId,
                    spec.Occurrence ?? 1);
            case "targetable-changed":
                return TimelinePhaseTrigger.TargetableChanged(
                    spec.Targetable ?? throw new InvalidOperationException($"Phase '{phaseId}' has a 'targetable-changed' trigger without targetable."),
                    null,
                    spec.BnpcNameId);
            case "variable":
                return TimelinePhaseTrigger.Variable(
                    spec.VariableName ?? throw new InvalidOperationException($"Phase '{phaseId}' has a 'variable' trigger without variableName."),
                    spec.VariableValue);
            case "any":
                return TimelinePhaseTrigger.Any(ResolveChildTriggers(spec, phaseId));
            case "all":
                return TimelinePhaseTrigger.All(ResolveChildTriggers(spec, phaseId));
            default:
                throw new InvalidOperationException($"Phase '{phaseId}' uses unsupported trigger kind '{spec.Kind}'.");
        }
    }

    private static IReadOnlyList<TimelinePhaseTrigger> ResolveChildTriggers(EncounterTriggerSpec spec, string phaseId)
    {
        if (spec.Children is not { Count: > 0 })
            throw new InvalidOperationException($"Phase '{phaseId}' has a '{spec.Kind}' trigger without children.");
        return spec.Children.Select(child => ResolveTrigger(child, phaseId)).ToArray();
    }
}
