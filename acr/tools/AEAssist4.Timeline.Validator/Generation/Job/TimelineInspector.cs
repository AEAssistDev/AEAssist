using System.Globalization;
using System.Text;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>
/// 时间轴审阅器：按阶段与分支输出紧凑 Markdown 表格，列示阶段内偏移、参考绝对时间、
/// Boss 机制（种类/伤害属性/威胁度）、停手窗口、爆发窗口、已排减伤与 CD 余量，以及未覆盖高危告警。
/// </summary>
public static class TimelineInspector
{
    /// <summary>生成紧凑 Markdown 审阅报告。</summary>
    public static string Inspect(
        TimelineSchedule schedule,
        JobTimelineDocument? job = null,
        JobProfileDocument? profile = null,
        string? encounterId = null)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        var sb = new StringBuilder(2048);
        var encName = encounterId ?? job?.EncounterId ?? "encounter";
        var encHash = TimelineScheduleHash.Of(schedule);
        sb.AppendLine(CultureInfo.InvariantCulture, $"# Timeline Inspection: {encName}");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Length: {FormatMs(schedule.LengthMs)} ({schedule.LengthMs}ms) | ScheduleHash: `{encHash}`");
        if (job is not null)
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Job: `{job.AcrId}` (`{job.Id}`) | Bursts: {job.BurstPlan.Windows.Count} | Mitigations: {job.MitigationPlan.Count}");
        sb.AppendLine();

        var cooldownByCommand = profile?.MitigationProfile
            .ToDictionary(static m => m.Command, static m => m.CooldownMs, StringComparer.Ordinal)
            ?? new Dictionary<string, long>(StringComparer.Ordinal);

        var mitByEvent = job?.MitigationPlan
            .GroupBy(static m => m.EventId, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToList(), StringComparer.Ordinal)
            ?? new Dictionary<string, List<MitigationPlanEntry>>(StringComparer.Ordinal);

        var navigator = JobTimelineGenerator.PhaseGraphNavigator.Build(schedule);
        var warnings = new List<string>();
        var lastUsesByCommand = new Dictionary<string, List<(string PhaseId, long TriggerMs)>>(StringComparer.Ordinal);

        if (schedule.PhaseGraph is not { } graph)
        {
            RenderSection(
                sb,
                "global",
                "Global Schedule",
                refStartMs: 0L,
                schedule.Events,
                schedule.Segments.Select(static s => new TimelinePhaseScript(s.StartMs, s.DurationMs, s.Window)).ToList(),
                job,
                mitByEvent,
                cooldownByCommand,
                navigator,
                lastUsesByCommand,
                warnings);
        }
        else
        {
            var refStarts = ComputeReferenceStartTimes(graph, schedule.LengthMs);
            foreach (var phase in graph.Phases)
            {
                var refStart = refStarts.GetValueOrDefault(phase.Id, 0L);
                var label = string.IsNullOrWhiteSpace(phase.Name) ? phase.Id : $"{phase.Id} ({phase.Name})";
                RenderSection(
                    sb,
                    phase.Id,
                    label,
                    refStart,
                    phase.Events,
                    phase.Windows,
                    job,
                    mitByEvent,
                    cooldownByCommand,
                    navigator,
                    lastUsesByCommand,
                    warnings);
            }
        }

        sb.AppendLine("## Warnings");
        sb.AppendLine();
        if (warnings.Count == 0)
        {
            sb.AppendLine("- None.");
        }
        else
        {
            foreach (var w in warnings)
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {w}");
        }

        return sb.ToString();
    }

    private static void RenderSection(
        StringBuilder sb,
        string phaseId,
        string title,
        long refStartMs,
        IReadOnlyList<TimelineEncounterEvent> events,
        IReadOnlyList<TimelinePhaseScript> windows,
        JobTimelineDocument? job,
        Dictionary<string, List<MitigationPlanEntry>> mitByEvent,
        Dictionary<string, long> cooldownByCommand,
        JobTimelineGenerator.PhaseGraphNavigator navigator,
        Dictionary<string, List<(string PhaseId, long TriggerMs)>> lastUsesByCommand,
        List<string> warnings)
    {
        sb.AppendLine(CultureInfo.InvariantCulture, $"## Phase `{title}` (ref start: {FormatMs(refStartMs)})");
        sb.AppendLine();
        sb.AppendLine("| Local Offset | Ref Abs Time | Mechanic | Kind / DamageType / Severity | Downtime | Burst Window | Mitigation (CD Margin) | Warning |");
        sb.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- |");

        foreach (var ev in events)
        {
            var absMs = refStartMs + ev.OffsetMs;
            var downtimeDesc = FormatDowntimeAt(ev.OffsetMs, windows);
            var burstDesc = FormatBurstAt(absMs, job);
            var (mitDesc, rowWarn) = FormatMitigationsAndCheck(
                ev, phaseId, mitByEvent, cooldownByCommand, navigator, lastUsesByCommand, job is not null);

            if (!string.IsNullOrEmpty(rowWarn))
                warnings.Add($"[{phaseId}@{FormatMs(ev.OffsetMs)}] {ev.Name ?? ev.Id}: {rowWarn}");

            var mechName = ev.Name is { Length: > 0 } ? $"{ev.Name} (`{ev.Id}`)" : $"`{ev.Id}`";
            if (ev.Skippable)
                mechName += " [skip]";

            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {FormatMs(ev.OffsetMs)} | {FormatMs(absMs)} | {mechName} | {ev.Kind} / {ev.DamageType} / {ev.Severity} | {downtimeDesc} | {burstDesc} | {mitDesc} | {(string.IsNullOrEmpty(rowWarn) ? "-" : rowWarn)} |");
        }

        if (events.Count == 0)
            sb.AppendLine("| - | - | *(no events)* | - | - | - | - | - |");

        sb.AppendLine();
    }

    private static (string MitDesc, string Warning) FormatMitigationsAndCheck(
        TimelineEncounterEvent ev,
        string phaseId,
        Dictionary<string, List<MitigationPlanEntry>> mitByEvent,
        Dictionary<string, long> cooldownByCommand,
        JobTimelineGenerator.PhaseGraphNavigator navigator,
        Dictionary<string, List<(string PhaseId, long TriggerMs)>> lastUsesByCommand,
        bool hasJob)
    {
        if (!mitByEvent.TryGetValue(ev.Id, out var entries) || entries.Count == 0)
        {
            if (hasJob && ev.Severity >= TimelineEventSeverity.High
                && ev.Kind is TimelineEncounterEventKind.Raidwide or TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed)
            {
                return ("-", $"Uncovered {ev.Severity} {ev.Kind}");
            }
            return ("-", string.Empty);
        }

        var parts = new List<string>(entries.Count);
        var rowWarning = string.Empty;

        foreach (var entry in entries)
        {
            var triggerMs = Math.Max(0L, (entry.OffsetMs > 0 ? entry.OffsetMs : ev.OffsetMs) - entry.LeadMs);
            var cdMs = cooldownByCommand.GetValueOrDefault(entry.Command, 0L);

            var marginText = "ready";
            if (cdMs > 0 && lastUsesByCommand.TryGetValue(entry.Command, out var prevUses))
            {
                long? minMargin = null;
                foreach (var (prevPhase, prevTrig) in prevUses)
                {
                    if (navigator.TryMinElapsedMs(prevPhase, prevTrig, phaseId, triggerMs, out var gap))
                    {
                        var margin = gap - cdMs;
                        if (minMargin is null || margin < minMargin)
                            minMargin = margin;
                    }
                }

                if (minMargin is { } m)
                {
                    marginText = m >= 0 ? $"+{m / 1000.0:0.#}s" : $"CONFLICT {m / 1000.0:0.#}s";
                    if (m < 0)
                        rowWarning = $"CD negative margin ({m}ms) for {entry.Command}";
                }
            }

            if (!lastUsesByCommand.TryGetValue(entry.Command, out var list))
            {
                list = [];
                lastUsesByCommand[entry.Command] = list;
            }
            list.Add((phaseId, triggerMs));

            var label = entry.ActionKey ?? entry.Command;
            if (entry.Locked || string.Equals(entry.Origin, "manual", StringComparison.OrdinalIgnoreCase))
                label += " [locked]";
            parts.Add($"{label} ({marginText})");
        }

        return (string.Join(", ", parts), rowWarning);
    }

    private static string FormatDowntimeAt(long localOffsetMs, IReadOnlyList<TimelinePhaseScript> windows)
    {
        foreach (var w in windows)
        {
            if (localOffsetMs >= w.OffsetMs && localOffsetMs < w.OffsetMs + w.DurationMs)
                return w.Window.ToString();
        }
        return "-";
    }

    private static string FormatBurstAt(long absMs, JobTimelineDocument? job)
    {
        if (job?.BurstPlan?.Windows is not { Count: > 0 } windows)
            return "-";
        foreach (var w in windows)
        {
            if (absMs >= w.StartMs && absMs < w.EndMs)
                return w.Mode;
        }
        return "-";
    }

    private static Dictionary<string, long> ComputeReferenceStartTimes(TimelinePhaseGraph graph, long lengthMs)
    {
        var starts = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            [graph.InitialPhaseId] = 0L,
        };
        var byId = graph.Phases.ToDictionary(static p => p.Id, StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(graph.InitialPhaseId);

        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (!byId.TryGetValue(id, out var phase))
                continue;
            var currentStart = starts[id];
            var estDur = EstimateDuration(phase);
            foreach (var tr in phase.Transitions)
            {
                var nextStart = currentStart + estDur;
                if (!starts.ContainsKey(tr.TargetPhaseId))
                {
                    starts[tr.TargetPhaseId] = Math.Min(lengthMs, nextStart);
                    queue.Enqueue(tr.TargetPhaseId);
                }
            }
        }

        return starts;
    }

    private static long EstimateDuration(TimelinePhase phase)
    {
        var maxEvent = phase.Events.Count > 0 ? phase.Events.Max(static e => e.OffsetMs + Math.Max(1_000L, e.CastMs)) : 0L;
        var maxWin = phase.Windows.Count > 0 ? phase.Windows.Max(static w => w.OffsetMs + w.DurationMs) : 0L;
        var maxTime = phase.Transitions
            .Where(static t => t.Trigger.Kind == TimelinePhaseTriggerKind.Time)
            .Select(static t => t.Trigger.AtMs)
            .DefaultIfEmpty(0L)
            .Max();
        return Math.Max(1_000L, Math.Max(maxEvent, Math.Max(maxWin, maxTime)));
    }

    private static string FormatMs(long ms)
    {
        var totalSec = ms / 1000.0;
        var mins = (int)(totalSec / 60);
        var rem = totalSec - mins * 60;
        return string.Create(CultureInfo.InvariantCulture, $"{mins:00}:{rem:00.0}");
    }
}
