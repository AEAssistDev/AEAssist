using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Facts;

/// <summary>
/// DoT 全局时钟复核：只看 v2 缓存事件，不建世界、不引用 Simulation/BardAI。每次 <c>applydebuff</c>/<c>refreshdebuff</c> 成一段，
/// 段尾是下一次同状态施加、<c>removedebuff</c> 或 <c>meta.endTime</c>；段内跳伤按 <c>damage</c> 事件数（<c>calculateddamage</c> 不取）。
/// </summary>
public static class FactsDotClockAnalyzer
{
    private const uint StatusIdOffset = 1_000_000;

    private static readonly uint CausticBite = JobProfile.Current.Statuses.CausticBiteDot - StatusIdOffset;

    private static readonly uint Stormbite = JobProfile.Current.Statuses.StormbiteDot - StatusIdOffset;

    private static readonly long GlobalTickIntervalMs = JobProfile.Current.Timing.GlobalTickMs;

    private static readonly Dictionary<uint, string> StatusNames = new()
    {
        [CausticBite] = "caustic-bite",
        [Stormbite] = "stormbite",
    };

    /// <summary>对一批已读入的 parse 生成报告；调用方负责按 corpus 根读文件。</summary>
    public static FactsDotClockReport Analyze(IReadOnlyList<FactsParseInput> parses, string corpus)
    {
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(corpus);

        var ordered = parses
            .OrderBy(parse => parse.ReportCode, StringComparer.Ordinal)
            .ThenBy(parse => parse.FightId)
            .ToArray();

        var segments = new List<FactsDotClockSegment>();
        var counterexamples = new List<FactsDotClockCounterexample>();
        var skipped = new List<FactsDotClockSkippedParse>();
        var tickStatusesByTarget = new Dictionary<(ulong Target, long Timestamp), HashSet<uint>>();
        var tickCountHistogram = new SortedDictionary<int, int>();
        var firstTickDelayHistogram = new SortedDictionary<long, int>();
        var statusApplications = new SortedDictionary<uint, int>();
        var statusTicks = new SortedDictionary<uint, int>();
        var includedParses = 0;

        // 按 parse 下标并行流式解析事件，主线程按有序索引聚合，保证 100% 确定性。
        var parsedEvents = new (List<ParsedEvent>? Events, Exception? Error)[ordered.Length];
        if (ordered.Length > 1)
        {
            Parallel.For(
                0,
                ordered.Length,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, ordered.Length) },
                i =>
                {
                    try
                    {
                        parsedEvents[i] = (ReadEvents(ordered[i]), null);
                    }
                    catch (Exception exception)
                    {
                        parsedEvents[i] = (null, exception);
                    }
                });
        }
        else if (ordered.Length == 1)
        {
            parsedEvents[0] = (ReadEvents(ordered[0]), null);
        }

        for (var parseIndex = 0; parseIndex < ordered.Length; parseIndex++)
        {
            if (parsedEvents[parseIndex].Error is { } error)
                ExceptionDispatchInfo.Capture(error).Throw();
            var parse = ordered[parseIndex];
            var events = parsedEvents[parseIndex].Events!;
            if (!events.Any(item => item.Type == "cast" && item.Source == parse.BardActorId))
            {
                skipped.Add(new FactsDotClockSkippedParse(
                    parse.ReportCode, parse.FightId, "bard actor has no cast event"));
                continue;
            }

            includedParses++;

            var ticks = DeduplicateTicks(events, parse.BardActorId);
            foreach (var tick in ticks)
            {
                var key = (tick.Target!.Value, tick.Timestamp);
                if (!tickStatusesByTarget.TryGetValue(key, out var tickStatusSet))
                {
                    tickStatusSet = [];
                    tickStatusesByTarget[key] = tickStatusSet;
                }

                tickStatusSet.Add(tick.StatusId);
                statusTicks[tick.StatusId] = statusTicks.GetValueOrDefault(tick.StatusId) + 1;
            }

            var applications = events
                .Where(item => item.Type is "applydebuff" or "refreshdebuff")
                .Where(item => item.Source == parse.BardActorId && item.Target is not null && IsDot(item.StatusId))
                .OrderBy(item => item.Timestamp)
                .ThenBy(item => item.Order)
                .ToArray();
            var removals = events
                .Where(item => item.Type == "removedebuff" && item.Target is not null && IsDot(item.StatusId))
                .OrderBy(item => item.Timestamp)
                .ThenBy(item => item.Order)
                .ToArray();

            foreach (var status in new[] { CausticBite, Stormbite })
            {
                var targets = applications
                    .Where(item => item.StatusId == status)
                    .Select(item => item.Target!.Value)
                    .Distinct()
                    .Order()
                    .ToArray();

                foreach (var target in targets)
                {
                    var starts = applications
                        .Where(item => item.StatusId == status && item.Target == target)
                        .ToArray();
                    var removalsForTarget = removals
                        .Where(item => item.StatusId == status && item.Target == target)
                        .ToArray();

                    for (var index = 0; index < starts.Length; index++)
                    {
                        var start = starts[index];
                        var nextStart = index + 1 < starts.Length ? starts[index + 1].Timestamp : (long?)null;
                        var removal = removalsForTarget
                            .Where(item => item.Timestamp >= start.Timestamp)
                            .Select(item => (long?)item.Timestamp)
                            .FirstOrDefault();
                        var (end, endedBy) = ResolveEnd(parse, nextStart, removal);
                        if (end < start.Timestamp)
                            end = start.Timestamp;

                        var tickTimes = ticks
                            .Where(item => item.StatusId == status && item.Target == target
                                && item.Timestamp >= start.Timestamp && item.Timestamp < end)
                            .Select(item => item.Timestamp)
                            .ToArray();
                        long? firstTickDelay = tickTimes.Length > 0
                            ? tickTimes.Min() - start.Timestamp
                            : null;

                        var segment = new FactsDotClockSegment(
                            parse.ReportCode,
                            parse.FightId,
                            target,
                            status,
                            start.Timestamp - parse.StartTime,
                            end - parse.StartTime,
                            endedBy,
                            tickTimes.Length,
                            firstTickDelay);
                        segments.Add(segment);
                        statusApplications[status] = statusApplications.GetValueOrDefault(status) + 1;
                        tickCountHistogram[segment.Ticks] = tickCountHistogram.GetValueOrDefault(segment.Ticks) + 1;
                        if (firstTickDelay is { } delay)
                        {
                            firstTickDelayHistogram[delay] = firstTickDelayHistogram.GetValueOrDefault(delay) + 1;
                        }
                    }
                }
            }
        }

        foreach (var segment in segments)
        {
            if (segment.FirstTickDelayMs > GlobalTickIntervalMs)
            {
                counterexamples.Add(new FactsDotClockCounterexample(
                    segment.Report, segment.Fight, segment.Target, segment.Status, segment.StartMs,
                    "first-tick-later-than-3000ms"));
            }

            if (segment.Ticks > 15)
            {
                counterexamples.Add(new FactsDotClockCounterexample(
                    segment.Report, segment.Fight, segment.Target, segment.Status, segment.StartMs,
                    "more-than-15-ticks"));
            }
        }

        segments.Sort(static (left, right) => CompareSegments(left, right));
        counterexamples.Sort(static (left, right) =>
        {
            var report = string.CompareOrdinal(left.Report, right.Report);
            if (report != 0)
                return report;
            var fight = left.Fight.CompareTo(right.Fight);
            if (fight != 0)
                return fight;
            var target = left.Target.CompareTo(right.Target);
            if (target != 0)
                return target;
            var status = left.Status.CompareTo(right.Status);
            return status != 0 ? status : left.StartMs.CompareTo(right.StartMs);
        });
        skipped.Sort(static (left, right) =>
        {
            var report = string.CompareOrdinal(left.Report, right.Report);
            return report != 0 ? report : left.Fight.CompareTo(right.Fight);
        });

        var uniqueTicks = tickStatusesByTarget.Count;
        var sharedTicks = tickStatusesByTarget.Count(pair => pair.Value.Count >= 2);
        var sharedRatio = uniqueTicks == 0 ? 0d : (double)sharedTicks / uniqueTicks;
        var minDelay = firstTickDelayHistogram.Count == 0 ? 0 : firstTickDelayHistogram.Keys.Min();
        var hasPhaseSpread = firstTickDelayHistogram.Count >= 2 && minDelay <= 2_800;
        var conclusion = sharedRatio >= 0.90d && hasPhaseSpread ? "global-clock" : "inconclusive";
        var basis = FormattableString.Invariant(
            $"shared-tick-ratio={sharedRatio:0.###} ({sharedTicks}/{uniqueTicks}), first-tick-delay-distinct={firstTickDelayHistogram.Count}, min-first-tick-delay-ms={minDelay}; rule: global-clock iff ratio >= 0.90 and min delay <= 2800ms.");

        var statuses = statusApplications
            .Select(pair => new FactsDotClockStatus(
                pair.Key,
                StatusNames[pair.Key],
                pair.Value,
                statusTicks.GetValueOrDefault(pair.Key)))
            .ToArray();

        return new FactsDotClockReport(
            "brd-facts-dot-clock-v1",
            1,
            corpus,
            includedParses,
            segments.Count,
            skipped,
            statuses,
            segments,
            tickCountHistogram,
            firstTickDelayHistogram,
            uniqueTicks,
            sharedTicks,
            sharedRatio,
            firstTickDelayHistogram.Count,
            counterexamples,
            conclusion,
            basis);
    }

    private static (long End, string EndedBy) ResolveEnd(
        FactsParseInput parse,
        long? nextStart,
        long? removal)
    {
        if (nextStart is { } next && (removal is null || next <= removal.Value))
            return (next, "refresh");
        if (removal is { } removed)
            return (removed, "removedebuff");
        return (parse.EndTime, "fight-end");
    }

    private static List<ParsedEvent> ReadEvents(FactsParseInput parse)
    {
        IEnumerable<string> sourceLines = parse.EventsPath is { } path
            ? File.ReadLines(path)
            : parse.EventLines;
        var events = parse.EventsPath is null
            ? new List<ParsedEvent>(parse.EventLines.Count)
            : new List<ParsedEvent>();
        var index = 0;
        foreach (var line in sourceLines)
        {
            var order = index++;
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var type = root.TryGetProperty("type", out var typeElement) && typeElement.ValueKind == JsonValueKind.String
                    ? typeElement.GetString() ?? string.Empty
                    : string.Empty;
                var timestamp = root.TryGetProperty("timestamp", out var timestampElement)
                    && timestampElement.ValueKind == JsonValueKind.Number
                    && timestampElement.TryGetInt64(out var parsedTimestamp)
                        ? parsedTimestamp
                        : 0;
                var source = root.TryGetProperty("sourceID", out var sourceElement)
                    && sourceElement.ValueKind == JsonValueKind.Number
                    && sourceElement.TryGetInt32(out var parsedSource)
                        ? parsedSource
                        : 0;
                ulong? target = root.TryGetProperty("targetID", out var targetElement)
                    && targetElement.ValueKind == JsonValueKind.Number
                    && targetElement.TryGetUInt64(out var parsedTarget)
                        ? parsedTarget
                        : null;
                var statusId = 0u;
                if (root.TryGetProperty("ability", out var ability)
                    && ability.ValueKind == JsonValueKind.Object
                    && ability.TryGetProperty("guid", out var guidElement)
                    && guidElement.ValueKind == JsonValueKind.Number
                    && guidElement.TryGetUInt32(out var guid)
                    && guid >= StatusIdOffset)
                {
                    statusId = guid - StatusIdOffset;
                }

                var packet = root.TryGetProperty("packetID", out var packetElement)
                    ? packetElement.GetRawText()
                    : string.Empty;

                events.Add(new ParsedEvent(timestamp, type, source, target, statusId, packet, order));
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"Facts event line {order + 1} of {parse.ReportCode}/f{parse.FightId} is not valid JSON.", exception);
            }
        }

        return events;
    }

    private static List<ParsedEvent> DeduplicateTicks(List<ParsedEvent> events, int bardActorId)
    {
        var ticks = new List<ParsedEvent>();
        var seen = new HashSet<(string Packet, long Timestamp, uint StatusId, int Source, ulong Target)>();
        foreach (var item in events)
        {
            if (item.Type != "damage" || item.Source != bardActorId || item.Target is null || !IsDot(item.StatusId))
                continue;
            if (seen.Add((item.Packet, item.Timestamp, item.StatusId, item.Source, item.Target.Value)))
                ticks.Add(item);
        }

        ticks.Sort(static (left, right) =>
        {
            var timestamp = left.Timestamp.CompareTo(right.Timestamp);
            return timestamp != 0 ? timestamp : left.Order.CompareTo(right.Order);
        });
        return ticks;
    }

    private static int CompareSegments(FactsDotClockSegment left, FactsDotClockSegment right)
    {
        var report = string.CompareOrdinal(left.Report, right.Report);
        if (report != 0)
            return report;
        var fight = left.Fight.CompareTo(right.Fight);
        if (fight != 0)
            return fight;
        var target = left.Target.CompareTo(right.Target);
        if (target != 0)
            return target;
        var status = left.Status.CompareTo(right.Status);
        return status != 0 ? status : left.StartMs.CompareTo(right.StartMs);
    }

    private static bool IsDot(uint statusId) => StatusNames.ContainsKey(statusId);

    /// <summary>解析后的一行事件；`Order` 保留文件内顺序，用于同一 timestamp 的稳定排序。</summary>
    private readonly record struct ParsedEvent(
        long Timestamp,
        string Type,
        int Source,
        ulong? Target,
        uint StatusId,
        string Packet,
        int Order);
}
