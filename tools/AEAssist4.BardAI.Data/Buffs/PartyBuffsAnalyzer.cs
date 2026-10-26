using AEAssist4.BardAI.Data.Axes;

namespace AEAssist4.BardAI.Data.Buffs;

/// <summary>
/// C3 的纯分析器：从已解码的 v2 事件重建"队友挂在自己身上的 buff"与"诗人自己的 buff"两个相位面。
///
/// 口径（也写进 `docs/contracts/brd-party-buffs-v1.md`）：
/// * 队友 buff = `applybuff` / `refreshbuff`，`targetID` = 序列诗人 actor，`sourceID` = `actors.json`
///   里另一个玩家职业；宠物、`Unknown` 子类型、缺失 actor 一律进 `unknownSources[]`，不猜；
/// * 每个 status 的相位样本是**每份 parse 的第一次挂载偏移**（最多 20 个，对齐计划 C3 的
///   "20 份 parse 的起始时刻分布"）；`allStarts` 另收全部 apply/refresh 时刻，用于重建整条时间轴；
/// * run 从第一次挂载开始，`refreshbuff` 只续期；`removebuff` 收口；战斗结束仍未收口的 run 以
///   战斗结束为终点并计入 `durations.missingRemove`；
/// * 诗人的群体 buff 在 v2 里是按目标错开 ~130 ms 逐条记录的（Battle Voice 9 个目标要 1.2 s），
///   所以 `ownBuffs[]` 先按 5 秒间隔把逐目标事件折成一次"施放簇"，相位与时长都以簇为准；
///   否则一次施放会被数成 9 个相位、把分位数拉成噪声；
/// * 分位用 nearest-rank，与 `brd-kpi-v1` / `brd-fidelity-v1` 同口径；
/// * 输出顺序全部固定（status id / actor id / parse rank），没有墙钟、没有随机。
/// </summary>
public static class PartyBuffsAnalyzer
{
    /// <summary>计划 C3 / A6 的样本下限：首次挂载样本不足 10 的 status 要打标，不当作分布证据。</summary>
    public const int MinSamples = 10;

    /// <summary>overlap 的秒格分辨率（与共识轴的 1 秒网格同口径）。</summary>
    public const int OverlapResolutionMs = 1_000;

    /// <summary>判断"团辅"的时间窗：同一 source 同一 status 在队友挂到自己前后 3 秒内也挂给了别人。</summary>
    public const long PartyWideWindowMs = 3_000;

    /// <summary>
    /// 把诗人自己群体 buff 的逐目标事件折成一次施放的间隔：一次施放的 9 个目标在 1.2 s 内记完，
    /// 歌的 aura 每 3 s 刷新一次；5 s 能把两者都归进同一个簇，又不会把两次独立施放并在一起。
    /// </summary>
    public const long OwnCastGapMs = 5_000;

    /// <summary>生成一份 `brd-party-buffs-v1` 报告；parses 至少 1 份。</summary>
    public static PartyBuffsReport Analyze(
        IReadOnlyList<BardAxesParseInput> parses,
        string fight,
        string set,
        string generatedOn)
    {
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(generatedOn);
        if (parses.Count == 0)
            throw new ArgumentException("at least one parse is required.", nameof(parses));

        var ordered = parses
            .OrderBy(parse => parse.Rank)
            .ThenBy(parse => parse.Id, StringComparer.Ordinal)
            .ToArray();
        var facts = ordered.Select(BuildFacts).ToArray();
        var maxDurationMs = facts.Max(fact => fact.Input.DurationMs);
        if (maxDurationMs <= 0)
            throw new InvalidDataException($"{facts[0].Input.Id}: fight duration is not positive.");
        var overlapBins = (int)((maxDurationMs + OverlapResolutionMs - 1) / OverlapResolutionMs);
        if (overlapBins < 1)
            overlapBins = 1;

        var teammateBuffs = BuildTeammateRows(facts, overlapBins);
        var ownBuffs = BuildOwnRows(facts, overlapBins);
        var unknownSources = BuildUnknownSources(facts);

        var warnings = new List<PartyBuffWarning>();
        foreach (var row in teammateBuffs.Concat(ownBuffs))
        {
            if (row.FirstStarts.N < MinSamples)
            {
                warnings.Add(new PartyBuffWarning(
                    "below-min-samples",
                    row.Section,
                    row.StatusId,
                    row.Name,
                    row.FirstStarts.N,
                    FormattableString.Invariant(
                        $"first-start samples n={row.FirstStarts.N} < {MinSamples}; the plan's n >= 10 rule is not met, so this status is not distribution evidence yet.")));
            }
        }

        var skipped = facts.Sum(fact => fact.SkippedBuffEvents);
        if (skipped > 0)
        {
            warnings.Add(new PartyBuffWarning(
                "unattributed-buff-event",
                "all",
                0,
                string.Empty,
                skipped,
                FormattableString.Invariant(
                    $"{skipped} buff event(s) had no ability guid or no target and could not be attributed to a status.")));
        }

        var parseSummary = new PartyBuffsParseSummary(
            facts.Length,
            facts.Select(fact => fact.Input.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            facts.Select(fact => new PartyBuffsParseSource(
                fact.Input.Id,
                fact.Input.Rank,
                fact.Input.CacheRelativePath,
                fact.Input.BardActorId,
                fact.Input.DurationMs,
                fact.Input.Events.Count)).ToArray());

        return new PartyBuffsReport(
            "brd-party-buffs-v1",
            fight,
            set,
            generatedOn,
            MinSamples,
            parseSummary,
            new PartyBuffsMethod(
                "applybuff / refreshbuff whose targetID equals the parse's sequence bardActorId; the bard's own buffs are sourceID == bardActorId and are kept in ownBuffs[].",
                "teammate = actors.json has the source actor with a player job/class subType and it is not the bard; unknown = missing actor, empty/Unknown subType, Pet, NPC/Boss/LimitBreak, or a different actor id carrying the bard's name. Pets are never guessed into a teammate.",
                "firstStarts = one sample per parse (the first apply/refresh of the status on the bard; for ownBuffs, the first cast cluster); allStarts = every application or cluster start pooled. The firstStarts n is the sample count the n >= 10 rule talks about.",
                "a run opens at the first application and closes at removebuff; refreshbuff extends the run; a second applybuff while a run is open closes that run and opens a new one; a run still open at fight end closes at fight end and is counted in durations.missingRemove. ownBuffs durations use the cast cluster's canonical target (the bard when present, otherwise the first target).",
                "1 s bins from fight start; a parse counts in a bin when one of its runs overlaps [bin*1000, (bin+1)*1000).",
                "nearest-rank: rank = ceil(percent/100 * n), value = sorted[rank-1]; no interpolated quantiles. This matches brd-kpi-v1 / brd-fidelity-v1, so eval can take one observed quantile and stay deterministic.",
                "statuses whose firstStarts.n is below 10 carry sampleWarning = below-min-samples and a warnings[] row; they are reported, not dropped, and must not be used as distribution evidence."),
            teammateBuffs,
            ownBuffs,
            unknownSources,
            warnings);
    }

    private static ParseFacts BuildFacts(BardAxesParseInput input)
    {
        if (input.Actors is null)
            throw new InvalidDataException($"{input.Id}: actors.json is required to classify buff sources.");

        var actors = new Dictionary<long, BardAxesActor>();
        foreach (var actor in input.Actors)
            actors.TryAdd(actor.Id, actor);
        var bardName = actors.TryGetValue(input.BardActorId, out var bardActor) ? bardActor.Name : string.Empty;

        var teammate = new Dictionary<int, BuffWork>();
        var own = new Dictionary<int, BuffWork>();
        var unknown = new Dictionary<long, UnknownWork>();
        var skipped = 0;

        var events = input.Events.ToArray();
        Array.Sort(events, static (left, right) =>
        {
            var time = left.Timestamp.CompareTo(right.Timestamp);
            return time != 0 ? time : left.Order.CompareTo(right.Order);
        });

        foreach (var item in events)
        {
            if (!IsBuffEvent(item.Type))
                continue;

            var statusId = StatusIdOf(item.AbilityId);
            if (statusId <= 0 || item.TargetId is not { } targetId)
            {
                skipped++;
                continue;
            }

            var relativeMs = item.Timestamp - input.StartTime;
            if (string.Equals(item.Type, PartyBuffEventType.RemoveBuff, StringComparison.Ordinal))
            {
                var termination = new BuffTermination(relativeMs, item.Order);
                if (targetId == input.BardActorId)
                {
                    if (teammate.TryGetValue(statusId, out var teammateWork))
                        teammateWork.Removes.Add(termination);
                    if (own.TryGetValue(statusId, out var ownWork))
                    {
                        ownWork.Removes.Add(termination);
                        ownWork.AddRemove(targetId, termination);
                    }
                }
                else if (own.TryGetValue(statusId, out var partyWork)
                    && PartyBuffsClassifier.IsPartyTarget(targetId, input.BardActorId, actors))
                {
                    partyWork.AddRemove(targetId, termination);
                }

                continue;
            }

            var isRefresh = string.Equals(item.Type, PartyBuffEventType.RefreshBuff, StringComparison.Ordinal);
            var source = PartyBuffsClassifier.ClassifySource(item.SourceId, input.BardActorId, bardName, actors);
            var application = new BuffApplication(relativeMs, item.Order, item.SourceId ?? 0, targetId, isRefresh);

            if (targetId == input.BardActorId)
            {
                if (source.Role == PartyBuffSourceRole.Bard)
                {
                    Add(own, statusId, item.AbilityName).ToBard.Add(application);
                }
                else if (source.Role == PartyBuffSourceRole.Teammate)
                {
                    Add(teammate, statusId, item.AbilityName).ToBard.Add(application);
                }
                else
                {
                    var sourceId = item.SourceId ?? 0;
                    if (!unknown.TryGetValue(sourceId, out var unknownWork))
                    {
                        var sourceActor = actors.TryGetValue(sourceId, out var knownActor) ? knownActor : null;
                        unknownWork = new UnknownWork(
                            sourceId,
                            sourceActor?.Name ?? string.Empty,
                            sourceActor?.SubType ?? string.Empty,
                            source.Reason);
                        unknown[sourceId] = unknownWork;
                    }

                    unknownWork.Add(statusId, item.AbilityName);
                }

                continue;
            }

            if (!PartyBuffsClassifier.IsPartyTarget(targetId, input.BardActorId, actors))
                continue;

            if (source.Role == PartyBuffSourceRole.Bard)
                Add(own, statusId, item.AbilityName).ToOtherParty.Add(application);
            else if (source.Role == PartyBuffSourceRole.Teammate)
                Add(teammate, statusId, item.AbilityName).ToOtherParty.Add(application);
        }

        return new ParseFacts(input, actors, teammate, own, unknown, skipped);
    }

    private static IReadOnlyList<PartyBuffStatusReport> BuildTeammateRows(
        IReadOnlyList<ParseFacts> facts,
        int overlapBins)
    {
        var groups = GroupWorks(facts, own: false);
        var rows = new List<PartyBuffStatusReport>(groups.Count);
        foreach (var pair in groups)
        {
            var entries = pair.Value
                .OrderBy(entry => entry.Fact.Input.Rank)
                .ThenBy(entry => entry.Fact.Input.Id, StringComparer.Ordinal)
                .ToArray();
            var name = entries
                .Select(entry => entry.Work.Name)
                .FirstOrDefault(value => value.Length > 0) ?? string.Empty;

            var firstStarts = new List<long>(entries.Length);
            var allStarts = new List<long>();
            var durations = new List<long>();
            var perParse = new List<PartyBuffParseRow>(entries.Length);
            var sourceAccumulator = new Dictionary<string, ActorAccumulator>(StringComparer.Ordinal);
            var targetAccumulator = new Dictionary<string, ActorAccumulator>(StringComparer.Ordinal);
            var overlap = new int[overlapBins];
            var applications = 0;
            var missingRemove = 0;
            var partyWide = false;

            foreach (var entry in entries)
            {
                var work = entry.Work;
                var runs = BuildRuns(work.ToBard, work.Removes, entry.Fact.Input.DurationMs);
                firstStarts.Add(runs.FirstStart!.Value);
                foreach (var application in work.ToBard)
                    allStarts.Add(application.RelativeMs);
                applications += work.ToBard.Count;

                foreach (var run in runs.Runs)
                {
                    durations.Add(run.EndMs - run.StartMs);
                    AddIntervalOverlap(overlap, run.StartMs, run.EndMs, overlapBins);
                    if (run.MissingRemove)
                        missingRemove++;
                }

                perParse.Add(new PartyBuffParseRow(
                    entry.Fact.Input.Id,
                    entry.Fact.Input.Rank,
                    runs.FirstStart,
                    runs.FirstRefresh,
                    work.ToBard.Count,
                    runs.Runs.Count,
                    runs.MissingRemove));

                foreach (var application in work.ToBard)
                {
                    Accumulate(sourceAccumulator, application.SourceId, entry.Fact, entry.Fact.Input.Id);
                    Accumulate(targetAccumulator, application.TargetId, entry.Fact, entry.Fact.Input.Id);
                }

                partyWide |= IsPartyWide(work);
            }

            rows.Add(new PartyBuffStatusReport(
                pair.Key,
                name,
                "teammate",
                partyWide,
                BuildActorRefs(sourceAccumulator),
                BuildActorRefs(targetAccumulator),
                applications,
                entries.Length,
                PartyBuffQuantiles.Describe(firstStarts),
                PartyBuffQuantiles.Describe(allStarts),
                DescribeDurations(durations, missingRemove),
                new PartyBuffOverlap(OverlapResolutionMs, overlap),
                perParse,
                firstStarts.Count < MinSamples ? "below-min-samples" : string.Empty));
        }

        return rows;
    }

    private static IReadOnlyList<PartyBuffStatusReport> BuildOwnRows(
        IReadOnlyList<ParseFacts> facts,
        int overlapBins)
    {
        var groups = GroupWorks(facts, own: true);
        var rows = new List<PartyBuffStatusReport>(groups.Count);
        foreach (var pair in groups)
        {
            var entries = pair.Value
                .OrderBy(entry => entry.Fact.Input.Rank)
                .ThenBy(entry => entry.Fact.Input.Id, StringComparer.Ordinal)
                .ToArray();
            var name = entries
                .Select(entry => entry.Work.Name)
                .FirstOrDefault(value => value.Length > 0) ?? string.Empty;

            var firstStarts = new List<long>(entries.Length);
            var allStarts = new List<long>();
            var durations = new List<long>();
            var perParse = new List<PartyBuffParseRow>(entries.Length);
            var sourceAccumulator = new Dictionary<string, ActorAccumulator>(StringComparer.Ordinal);
            var targetAccumulator = new Dictionary<string, ActorAccumulator>(StringComparer.Ordinal);
            var overlap = new int[overlapBins];
            var applications = 0;
            var missingRemove = 0;
            var partyWide = false;

            foreach (var entry in entries)
            {
                var work = entry.Work;
                var durationMs = entry.Fact.Input.DurationMs;
                var byTarget = BuildTargetApplications(work);
                var runsByTarget = new Dictionary<long, BuffRuns>();
                foreach (var targetPair in byTarget)
                {
                    var removes = work.RemovesByTarget.TryGetValue(targetPair.Key, out var targetRemoves)
                        ? targetRemoves
                        : [];
                    runsByTarget[targetPair.Key] = BuildRuns(targetPair.Value, removes, durationMs);
                }

                var clusters = BuildCastClusters(work);
                var firstCluster = clusters[0];
                firstStarts.Add(firstCluster[0].RelativeMs);
                var parseMissingRemove = 0;
                foreach (var cluster in clusters)
                {
                    var clusterStart = cluster[0].RelativeMs;
                    allStarts.Add(clusterStart);
                    var (endMs, missing) = ResolveClusterDuration(cluster, runsByTarget, entry.Fact.Input.BardActorId);
                    durations.Add(Math.Max(0, endMs - clusterStart));
                    if (missing)
                        parseMissingRemove++;
                }

                applications += clusters.Count;
                missingRemove += parseMissingRemove;

                perParse.Add(new PartyBuffParseRow(
                    entry.Fact.Input.Id,
                    entry.Fact.Input.Rank,
                    firstCluster[0].RelativeMs,
                    firstCluster[0].Refresh,
                    clusters.Count,
                    clusters.Count,
                    parseMissingRemove));

                foreach (var targetPair in byTarget)
                {
                    foreach (var application in targetPair.Value)
                        Accumulate(targetAccumulator, application.TargetId, entry.Fact, entry.Fact.Input.Id);
                }

                foreach (var application in work.ToBard)
                    Accumulate(sourceAccumulator, application.SourceId, entry.Fact, entry.Fact.Input.Id);
                foreach (var application in work.ToOtherParty)
                    Accumulate(sourceAccumulator, application.SourceId, entry.Fact, entry.Fact.Input.Id);

                partyWide |= work.ToOtherParty.Count > 0;
                AddOwnOverlap(overlap, runsByTarget, overlapBins);
            }

            rows.Add(new PartyBuffStatusReport(
                pair.Key,
                name,
                "own",
                partyWide,
                BuildActorRefs(sourceAccumulator),
                BuildActorRefs(targetAccumulator),
                applications,
                entries.Length,
                PartyBuffQuantiles.Describe(firstStarts),
                PartyBuffQuantiles.Describe(allStarts),
                DescribeDurations(durations, missingRemove),
                new PartyBuffOverlap(OverlapResolutionMs, overlap),
                perParse,
                firstStarts.Count < MinSamples ? "below-min-samples" : string.Empty));
        }

        return rows;
    }

    private static SortedDictionary<int, List<StatusEntry>> GroupWorks(IReadOnlyList<ParseFacts> facts, bool own)
    {
        var groups = new SortedDictionary<int, List<StatusEntry>>();
        foreach (var fact in facts)
        {
            var works = own ? fact.Own : fact.Teammate;
            foreach (var pair in works)
            {
                if (pair.Value.ToBard.Count == 0 && (!own || pair.Value.ToOtherParty.Count == 0))
                    continue;
                if (!groups.TryGetValue(pair.Key, out var entries))
                {
                    entries = [];
                    groups[pair.Key] = entries;
                }

                entries.Add(new StatusEntry(fact, pair.Value));
            }
        }

        return groups;
    }

    private static Dictionary<long, List<BuffApplication>> BuildTargetApplications(BuffWork work)
    {
        var byTarget = new Dictionary<long, List<BuffApplication>>();
        AddApplications(byTarget, work.ToBard);
        AddApplications(byTarget, work.ToOtherParty);
        return byTarget;
    }

    private static void AddApplications(
        Dictionary<long, List<BuffApplication>> byTarget,
        IReadOnlyList<BuffApplication> applications)
    {
        foreach (var application in applications)
        {
            if (!byTarget.TryGetValue(application.TargetId, out var list))
            {
                list = [];
                byTarget[application.TargetId] = list;
            }

            list.Add(application);
        }
    }

    private static List<List<BuffApplication>> BuildCastClusters(BuffWork work)
    {
        var applications = work.ToBard
            .Concat(work.ToOtherParty)
            .OrderBy(application => application.RelativeMs)
            .ThenBy(application => application.Order)
            .ToArray();
        var clusters = new List<List<BuffApplication>>();
        foreach (var application in applications)
        {
            if (clusters.Count == 0
                || application.RelativeMs - clusters[^1][^1].RelativeMs > OwnCastGapMs)
            {
                clusters.Add([]);
            }

            clusters[^1].Add(application);
        }

        return clusters;
    }

    private static (long EndMs, bool MissingRemove) ResolveClusterDuration(
        IReadOnlyList<BuffApplication> cluster,
        IReadOnlyDictionary<long, BuffRuns> runsByTarget,
        int bardActorId)
    {
        var canonical = cluster.Any(application => application.TargetId == bardActorId)
            ? cluster.First(application => application.TargetId == bardActorId)
            : cluster[0];
        if (runsByTarget.TryGetValue(canonical.TargetId, out var runs))
        {
            foreach (var run in runs.Runs)
            {
                if (run.StartMs == canonical.RelativeMs)
                    return (run.EndMs, run.MissingRemove);
            }
        }

        return (cluster.Max(application => application.RelativeMs), false);
    }

    private static void AddOwnOverlap(
        int[] counts,
        IReadOnlyDictionary<long, BuffRuns> runsByTarget,
        int bins)
    {
        var intervals = runsByTarget.Values
            .SelectMany(runs => runs.Runs)
            .OrderBy(run => run.StartMs)
            .ThenBy(run => run.EndMs)
            .ToArray();

        long? mergedStart = null;
        var mergedEnd = 0L;
        foreach (var interval in intervals)
        {
            if (mergedStart is null)
            {
                mergedStart = interval.StartMs;
                mergedEnd = interval.EndMs;
                continue;
            }

            if (interval.StartMs <= mergedEnd)
            {
                mergedEnd = Math.Max(mergedEnd, interval.EndMs);
                continue;
            }

            AddIntervalOverlap(counts, mergedStart.Value, mergedEnd, bins);
            mergedStart = interval.StartMs;
            mergedEnd = interval.EndMs;
        }

        if (mergedStart is { } start)
            AddIntervalOverlap(counts, start, mergedEnd, bins);
    }

    private static IReadOnlyList<PartyBuffUnknownSource> BuildUnknownSources(IReadOnlyList<ParseFacts> facts)
    {
        var combined = new Dictionary<string, UnknownAccumulator>(StringComparer.Ordinal);
        foreach (var fact in facts)
        {
            foreach (var pair in fact.Unknown)
            {
                var key = string.Join('\u001f', pair.Value.SourceId, pair.Value.Name, pair.Value.SubType, pair.Value.Reason);
                if (!combined.TryGetValue(key, out var accumulator))
                {
                    accumulator = new UnknownAccumulator(
                        pair.Value.SourceId, pair.Value.Name, pair.Value.SubType, pair.Value.Reason);
                    combined[key] = accumulator;
                }

                accumulator.Applications += pair.Value.Applications;
                accumulator.ParseIds.Add(fact.Input.Id);
                foreach (var status in pair.Value.Statuses)
                    accumulator.AddStatus(status.Key, status.Value.Name, status.Value.Applications);
            }
        }

        return combined.Values
            .OrderBy(accumulator => accumulator.SourceId)
            .ThenBy(accumulator => accumulator.Name, StringComparer.Ordinal)
            .ThenBy(accumulator => accumulator.SubType, StringComparer.Ordinal)
            .ThenBy(accumulator => accumulator.Reason, StringComparer.Ordinal)
            .Select(accumulator => new PartyBuffUnknownSource(
                accumulator.SourceId,
                accumulator.Name,
                accumulator.SubType,
                accumulator.Reason,
                accumulator.Applications,
                accumulator.Statuses
                    .Select(pair => new PartyBuffUnknownStatus(pair.Key, pair.Value.Name, pair.Value.Applications))
                    .ToArray(),
                accumulator.ParseIds.Order(StringComparer.Ordinal).ToArray()))
            .ToArray();
    }

    private static BuffRuns BuildRuns(
        IReadOnlyList<BuffApplication> applications,
        IReadOnlyList<BuffTermination> removes,
        long durationMs)
    {
        var timeline = new List<(long RelativeMs, int Order, int Kind)>(applications.Count + removes.Count);
        foreach (var application in applications)
            timeline.Add((application.RelativeMs, application.Order, application.Refresh ? 1 : 0));
        foreach (var remove in removes)
            timeline.Add((remove.RelativeMs, remove.Order, 2));
        timeline.Sort(static (left, right) =>
        {
            var time = left.RelativeMs.CompareTo(right.RelativeMs);
            return time != 0 ? time : left.Order.CompareTo(right.Order);
        });

        var runs = new List<BuffRun>(applications.Count);
        long? firstStart = null;
        var firstRefresh = false;
        long? openStart = null;
        var missingRemove = 0;

        foreach (var item in timeline)
        {
            if (item.Kind == 0)
            {
                if (firstStart is null)
                    firstStart = item.RelativeMs;
                if (openStart is { } open)
                    runs.Add(new BuffRun(open, Math.Max(open, item.RelativeMs), false));
                openStart = item.RelativeMs;
            }
            else if (item.Kind == 1)
            {
                if (firstStart is null)
                {
                    firstStart = item.RelativeMs;
                    firstRefresh = true;
                }

                openStart ??= item.RelativeMs;
            }
            else if (openStart is { } open)
            {
                runs.Add(new BuffRun(open, Math.Max(open, item.RelativeMs), false));
                openStart = null;
            }
        }

        if (openStart is { } stillOpen)
        {
            runs.Add(new BuffRun(stillOpen, Math.Max(stillOpen, durationMs), true));
            missingRemove = 1;
        }

        return new BuffRuns(firstStart, firstRefresh, runs, missingRemove);
    }

    private static bool IsPartyWide(BuffWork work)
    {
        foreach (var application in work.ToBard)
        {
            foreach (var other in work.ToOtherParty)
            {
                if (other.SourceId == application.SourceId
                    && Math.Abs(other.RelativeMs - application.RelativeMs) <= PartyWideWindowMs)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void AddIntervalOverlap(int[] counts, long startMs, long endMs, int bins)
    {
        if (endMs <= startMs)
            return;
        var firstBin = (int)Math.Max(0, FloorDiv(startMs, OverlapResolutionMs));
        var lastBin = (int)Math.Min(bins - 1, FloorDiv(endMs - 1, OverlapResolutionMs));
        for (var bin = firstBin; bin <= lastBin; bin++)
        {
            if (bin >= 0 && bin < counts.Length)
                counts[bin]++;
        }
    }

    private static long FloorDiv(long value, long divisor) =>
        value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);

    private static void Accumulate(
        Dictionary<string, ActorAccumulator> accumulator,
        long actorId,
        ParseFacts fact,
        string parseId)
    {
        var subType = fact.Actors.TryGetValue(actorId, out var actor) ? actor.SubType : string.Empty;
        // actor id 只在一份报告内唯一；跨 parse 汇总按职业分组，id 只留作回溯。
        if (!accumulator.TryGetValue(subType, out var entry))
        {
            entry = new ActorAccumulator(subType);
            accumulator[subType] = entry;
        }

        entry.ActorIds.Add(actorId);
        entry.Applications++;
        entry.Parses.Add(parseId);
    }

    private static IReadOnlyList<PartyBuffActorRef> BuildActorRefs(Dictionary<string, ActorAccumulator> accumulator) =>
        accumulator.Values
            .OrderBy(entry => entry.SubType, StringComparer.Ordinal)
            .Select(entry => new PartyBuffActorRef(
                entry.SubType,
                entry.ActorIds.ToArray(),
                entry.Applications,
                entry.Parses.Count))
            .ToArray();

    private static PartyBuffDurationDistribution DescribeDurations(IReadOnlyList<long> values, int missingRemove)
    {
        var distribution = PartyBuffQuantiles.Describe(values);
        return new PartyBuffDurationDistribution(
            distribution.N,
            distribution.Min,
            distribution.P10,
            distribution.P25,
            distribution.P50,
            distribution.P75,
            distribution.P90,
            distribution.Max,
            missingRemove);
    }

    private static BuffWork Add(Dictionary<int, BuffWork> works, int statusId, string abilityName)
    {
        if (!works.TryGetValue(statusId, out var work))
        {
            work = new BuffWork(statusId);
            works[statusId] = work;
        }

        if (work.Name.Length == 0 && abilityName.Length > 0)
            work.Name = abilityName;
        return work;
    }

    private static bool IsBuffEvent(string type) =>
        string.Equals(type, PartyBuffEventType.ApplyBuff, StringComparison.Ordinal)
        || string.Equals(type, PartyBuffEventType.RefreshBuff, StringComparison.Ordinal)
        || string.Equals(type, PartyBuffEventType.RemoveBuff, StringComparison.Ordinal);

    /// <summary>v2 的 buff / debuff `ability.guid` = status id + 1 000 000；保留无偏移的旧口径。</summary>
    private static int StatusIdOf(uint abilityId) =>
        abilityId >= 1_000_000u ? (int)(abilityId - 1_000_000u) : (int)abilityId;

    private sealed class BuffWork(int statusId)
    {
        public int StatusId { get; } = statusId;

        public string Name { get; set; } = string.Empty;

        public List<BuffApplication> ToBard { get; } = [];

        public List<BuffApplication> ToOtherParty { get; } = [];

        public List<BuffTermination> Removes { get; } = [];

        public Dictionary<long, List<BuffTermination>> RemovesByTarget { get; } = [];

        public void AddRemove(long targetId, BuffTermination termination)
        {
            if (!RemovesByTarget.TryGetValue(targetId, out var list))
            {
                list = [];
                RemovesByTarget[targetId] = list;
            }

            list.Add(termination);
        }
    }

    private readonly record struct BuffApplication(
        long RelativeMs,
        int Order,
        long SourceId,
        long TargetId,
        bool Refresh);

    private readonly record struct BuffTermination(long RelativeMs, int Order);

    private readonly record struct BuffRun(long StartMs, long EndMs, bool MissingRemove);

    private sealed record BuffRuns(
        long? FirstStart,
        bool FirstRefresh,
        IReadOnlyList<BuffRun> Runs,
        int MissingRemove);

    private sealed class UnknownWork(
        long sourceId,
        string name,
        string subType,
        string reason)
    {
        public long SourceId { get; } = sourceId;

        public string Name { get; } = name;

        public string SubType { get; } = subType;

        public string Reason { get; } = reason;

        public int Applications { get; private set; }

        public SortedDictionary<int, UnknownStatusWork> Statuses { get; } = new();

        public void Add(int statusId, string statusName)
        {
            Applications++;
            if (!Statuses.TryGetValue(statusId, out var status))
            {
                status = new UnknownStatusWork();
                Statuses[statusId] = status;
            }

            status.Applications++;
            if (status.Name.Length == 0 && statusName.Length > 0)
                status.Name = statusName;
        }
    }

    private sealed class UnknownStatusWork
    {
        public string Name { get; set; } = string.Empty;

        public int Applications { get; set; }
    }

    private sealed class UnknownAccumulator(
        long sourceId,
        string name,
        string subType,
        string reason)
    {
        public long SourceId { get; } = sourceId;

        public string Name { get; } = name;

        public string SubType { get; } = subType;

        public string Reason { get; } = reason;

        public int Applications { get; set; }

        public SortedDictionary<int, UnknownStatusWork> Statuses { get; } = new();

        public SortedSet<string> ParseIds { get; } = new(StringComparer.Ordinal);

        public void AddStatus(int statusId, string name, int applications)
        {
            if (!Statuses.TryGetValue(statusId, out var status))
            {
                status = new UnknownStatusWork();
                Statuses[statusId] = status;
            }

            status.Applications += applications;
            if (status.Name.Length == 0 && name.Length > 0)
                status.Name = name;
        }
    }

    private sealed class ActorAccumulator(string subType)
    {
        public string SubType { get; } = subType;

        public SortedSet<long> ActorIds { get; } = [];

        public int Applications { get; set; }

        public SortedSet<string> Parses { get; } = new(StringComparer.Ordinal);
    }

    private sealed record ParseFacts(
        BardAxesParseInput Input,
        IReadOnlyDictionary<long, BardAxesActor> Actors,
        IReadOnlyDictionary<int, BuffWork> Teammate,
        IReadOnlyDictionary<int, BuffWork> Own,
        IReadOnlyDictionary<long, UnknownWork> Unknown,
        int SkippedBuffEvents);

    private sealed record StatusEntry(ParseFacts Fact, BuffWork Work);
}
