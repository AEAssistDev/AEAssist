using System.Globalization;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;

namespace AEAssist4.Timeline.Validator.Generation.Job;

/// <summary>增量合并差异摘要。</summary>
public sealed record TimelinePatchDiffSummary(
    int PreservedManualOrLockedBurstWindows,
    int ReplacedAutoBurstWindows,
    int PreservedManualOrLockedMitigations,
    int ReplacedAutoMitigations,
    int PreservedManualOrLockedRules,
    int ReplacedAutoRules,
    IReadOnlyList<string> MissingLockedEventIds,
    IReadOnlyList<string> ShiftedLockedEvents);

/// <summary>增量合并结果。</summary>
public sealed record TimelinePatchMergeResult(
    JobTimelineDocument MergedDocument,
    IReadOnlyList<string> Warnings,
    TimelinePatchDiffSummary DiffSummary);

/// <summary>
/// 职业轴增量合并器：当副本轴更新并重新运行 <c>generate-job --existing</c> 时，
/// 原封不动保留所有 <c>origin: "manual"</c> 或 <c>locked: true</c> 条目，仅替换 <c>origin: "auto"</c> 条目；
/// 若锁定/手动条目的 <c>eventId</c> 在新版副本轴中消失或偏移超过 <c>2000ms</c>，输出显式告警与差异摘要。
/// </summary>
public static class TimelinePatchMerger
{
    /// <summary>触发锁定事件偏移告警的阈值（毫秒）。</summary>
    public const long ShiftWarningThresholdMs = 2_000;

    /// <summary>将旧职业轴 JSON 与新生成的自动职业轴及新版副本轴执行增量合并。</summary>
    public static TimelinePatchMergeResult Merge(
        string existingJobJson,
        JobTimelineDocument generatedAuto,
        TimelineSchedule newEncounterSchedule)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingJobJson);
        ArgumentNullException.ThrowIfNull(generatedAuto);
        ArgumentNullException.ThrowIfNull(newEncounterSchedule);

        var existing = JobTimelineSerializer.Deserialize(existingJobJson);
        var warnings = new List<string>();
        var unresolved = new List<EncounterUnresolvedEntry>(generatedAuto.Unresolved ?? []);
        var eventLookup = BuildEventLookup(newEncounterSchedule);

        // 1. 合并 burstPlan.windows：保留 manual / locked，过滤与保留窗重叠的新 auto 窗。
        var existingWindows = existing.BurstPlan?.Windows ?? [];
        var preservedWindows = existingWindows.Where(IsPreserved).ToList();
        var replacedAutoWindowsCount = existingWindows.Count(w => !IsPreserved(w));

        var mergedWindows = new List<BurstPlanWindowEntry>(preservedWindows);
        foreach (var autoWin in generatedAuto.BurstPlan.Windows)
        {
            var overlapsPreserved = preservedWindows.Any(p =>
                Math.Min(p.EndMs, autoWin.EndMs) > Math.Max(p.StartMs, autoWin.StartMs));
            if (!overlapsPreserved)
                mergedWindows.Add(autoWin);
        }

        mergedWindows.Sort(static (left, right) =>
        {
            var cmp = left.StartMs.CompareTo(right.StartMs);
            return cmp != 0 ? cmp : left.EndMs.CompareTo(right.EndMs);
        });

        // 2. 合并 mitigationPlan：保留 manual / locked，检查其 eventId 是否消失或偏移 > 2000ms。
        var existingMit = existing.MitigationPlan ?? [];
        var preservedMit = existingMit.Where(IsPreserved).ToList();
        var replacedAutoMitCount = existingMit.Count(m => !IsPreserved(m));

        var missingLocked = new List<string>();
        var shiftedLocked = new List<string>();

        foreach (var item in preservedMit)
        {
            if (!eventLookup.TryGetValue(item.EventId, out var newEvent))
            {
                missingLocked.Add(item.EventId);
                var msg = $"Locked/manual mitigation for eventId '{item.EventId}' ({item.Command}) was not found in updated encounter.";
                warnings.Add(msg);
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"missing-locked-{item.EventId}",
                    "locked-event-missing",
                    msg,
                    "Preserved manual/locked entry untouched; review or update eventId."));
                continue;
            }

            if (item.OffsetMs > 0 || newEvent.OffsetMs > 0)
            {
                var delta = newEvent.OffsetMs - item.OffsetMs;
                if (Math.Abs(delta) > ShiftWarningThresholdMs)
                {
                    var sign = delta >= 0 ? "+" : string.Empty;
                    var detail = $"{item.EventId}: {item.OffsetMs}ms -> {newEvent.OffsetMs}ms ({sign}{delta}ms)";
                    shiftedLocked.Add(detail);
                    var msg = $"Locked/manual mitigation for eventId '{item.EventId}' ({item.Command}) shifted by {sign}{delta}ms ({item.OffsetMs}ms -> {newEvent.OffsetMs}ms).";
                    warnings.Add(msg);
                    unresolved.Add(new EncounterUnresolvedEntry(
                        $"shifted-locked-{item.EventId}",
                        "locked-event-shifted",
                        msg,
                        "Preserved manual/locked entry untouched; verify leadMs/timing."));
                }
            }
        }

        var mergedMit = new List<MitigationPlanEntry>(preservedMit);
        foreach (var autoItem in generatedAuto.MitigationPlan)
        {
            // 若手动/锁定条目已覆盖同一 eventId + command，则不重复插入同命令的 auto 条目。
            var covered = preservedMit.Any(p =>
                string.Equals(p.EventId, autoItem.EventId, StringComparison.Ordinal)
                && string.Equals(p.Command, autoItem.Command, StringComparison.Ordinal));
            if (!covered)
                mergedMit.Add(autoItem);
        }

        mergedMit.Sort(static (left, right) =>
        {
            var cmp = string.CompareOrdinal(left.PhaseId ?? string.Empty, right.PhaseId ?? string.Empty);
            if (cmp != 0) return cmp;
            var leftTrigger = Math.Max(0L, left.OffsetMs - left.LeadMs);
            var rightTrigger = Math.Max(0L, right.OffsetMs - right.LeadMs);
            cmp = leftTrigger.CompareTo(rightTrigger);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(left.EventId, right.EventId);
        });

        // 3. 合并 rules[]：保留 manual / locked，替换 auto。
        var existingRules = existing.Rules ?? [];
        var preservedRules = existingRules.Where(IsPreserved).ToList();
        var replacedAutoRulesCount = existingRules.Count(r => !IsPreserved(r));
        var mergedRules = new List<JobRuleEntry>(preservedRules);
        if (generatedAuto.Rules is not null)
            mergedRules.AddRange(generatedAuto.Rules);

        var diffSummary = new TimelinePatchDiffSummary(
            preservedWindows.Count,
            replacedAutoWindowsCount,
            preservedMit.Count,
            replacedAutoMitCount,
            preservedRules.Count,
            replacedAutoRulesCount,
            missingLocked,
            shiftedLocked);

        var evidence = new List<EncounterEvidenceEntry>(generatedAuto.Evidence ?? [])
        {
            new EncounterEvidenceEntry(
                "patch-merge",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Merged existing job timeline: preserved manual/locked (burst={preservedWindows.Count}, mit={preservedMit.Count}, rules={preservedRules.Count}); replaced auto (burst={replacedAutoWindowsCount}, mit={replacedAutoMitCount}, rules={replacedAutoRulesCount}); warnings={warnings.Count}.")),
        };

        var mergedDoc = generatedAuto with
        {
            Id = string.IsNullOrWhiteSpace(existing.Id) ? generatedAuto.Id : existing.Id,
            Title = string.IsNullOrWhiteSpace(existing.Title) ? generatedAuto.Title : existing.Title,
            BurstPlan = new BurstPlanDocument { Windows = mergedWindows },
            MitigationPlan = mergedMit,
            Rules = mergedRules.Count > 0 ? mergedRules : null,
            Evidence = evidence,
            Unresolved = unresolved,
        };

        return new TimelinePatchMergeResult(mergedDoc, warnings, diffSummary);
    }

    private static bool IsPreserved(BurstPlanWindowEntry entry) =>
        entry.Locked || string.Equals(entry.Origin, "manual", StringComparison.OrdinalIgnoreCase);

    private static bool IsPreserved(MitigationPlanEntry entry) =>
        entry.Locked || string.Equals(entry.Origin, "manual", StringComparison.OrdinalIgnoreCase);

    private static bool IsPreserved(JobRuleEntry entry) =>
        entry.Locked || string.Equals(entry.Origin, "manual", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, TimelineEncounterEvent> BuildEventLookup(TimelineSchedule schedule)
    {
        var map = new Dictionary<string, TimelineEncounterEvent>(StringComparer.Ordinal);
        foreach (var ev in schedule.Events)
            map[ev.Id] = ev;
        if (schedule.PhaseGraph is { } graph)
        {
            foreach (var phase in graph.Phases)
            {
                foreach (var ev in phase.Events)
                    map[ev.Id] = ev;
            }
        }
        return map;
    }
}
