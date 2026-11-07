using System.Globalization;

namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// 共识轴分析器：把一批 parse 的 `targetabilityupdate` / 诗人活动折成逐秒事实，
/// 再投票成窗口，最后与人工轴 / 单 parse 草稿对比并判门。
///
/// 口径（也写进 `docs/contracts/brd-axes-v1.md`）：
/// * 1 秒格从战斗开始铺起，每格在 `startMs + 500` 处采样（即格内多数时间的那一侧）；
/// * 一个 boss actor 的第一条 targetabilityupdate 是一次切换，之前的状态取其反面；
///  没有事件的 actor 视为可选中；
/// * `stop` = 该秒没有诗人的 `cast` / `begincast` / `damage`；
/// * 置信度 = 胜方票数 / 覆盖该秒的 parse 数；低于阈值或覆盖不足进 `unresolved[]`；
/// * 窗口由已解析的秒合并，允许桥接 1 秒洞；边界落在网格边上。
/// </summary>
public static class BardAxesAnalyzer
{
    /// <summary>默认置信度：与 CLI `--confidence=0.8` 一致。</summary>
    public const double DefaultConfidence = 0.8d;

    /// <summary>窗口配对容差（起止各 1000 ms）。</summary>
    public const long MatchToleranceMs = 1_000;

    /// <summary>生成一份 `brd-axes-v1` 报告。`manual` / `draft` 为 null 时对应状态写 `absent`。</summary>
    public static BardAxesReport Analyze(
        IReadOnlyList<BardAxesParseInput> parses,
        string fight,
        string set,
        string generatedOn,
        double confidence,
        BardAxesScheduleAxis? manual,
        BardAxesScheduleAxis? draft)
    {
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(fight);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(generatedOn);
        if (parses.Count == 0)
            throw new ArgumentException("at least one parse is required.", nameof(parses));
        if (confidence <= 0d || confidence > 1d)
            throw new ArgumentOutOfRangeException(nameof(confidence), "confidence must be in (0, 1].");

        var facts = parses
            .OrderBy(parse => parse.Rank)
            .ThenBy(parse => parse.Id, StringComparer.Ordinal)
            .Select(BuildFacts)
            .ToArray();
        var parsesCount = facts.Length;
        var maxBins = facts.Max(fact => fact.BinCount);
        var minVoters = Math.Max(2, (parsesCount + 1) / 2);

        var seconds = new List<BardAxesSecond>(maxBins);
        var unresolved = new List<BardAxesUnresolved>();
        for (var bin = 0; bin < maxBins; bin++)
        {
            var voters = facts.Where(fact => bin < fact.BinCount).ToArray();
            var voterCount = voters.Length;
            var targetableYes = voters.Count(fact => fact.TargetCounts[bin] > 0);
            var targetableNo = voterCount - targetableYes;
            var targetable = targetableYes > targetableNo;
            var targetableVotes = Math.Max(targetableYes, targetableNo);
            var targetableConfidence = (double)targetableVotes / voterCount;
            var targetableResolved = voterCount >= minVoters && targetableConfidence >= confidence;

            var countVotes = new SortedDictionary<int, int>();
            foreach (var voter in voters)
            {
                var count = voter.TargetCounts[bin];
                countVotes[count] = countVotes.GetValueOrDefault(count) + 1;
            }

            var targetCount = 0;
            var targetCountVotes = -1;
            foreach (var pair in countVotes)
            {
                if (pair.Value > targetCountVotes)
                {
                    targetCount = pair.Key;
                    targetCountVotes = pair.Value;
                }
            }

            var targetCountConfidence = (double)targetCountVotes / voterCount;
            var targetCountResolved = voterCount >= minVoters && targetCountConfidence >= confidence;

            var stopYes = voters.Count(fact => fact.Stop[bin]);
            var stopNo = voterCount - stopYes;
            var stop = stopYes > stopNo;
            var stopVotes = Math.Max(stopYes, stopNo);
            var stopConfidence = (double)stopVotes / voterCount;
            var stopResolved = voterCount >= minVoters && stopConfidence >= confidence;

            seconds.Add(new BardAxesSecond(
                bin * 1_000L,
                voterCount,
                targetable,
                targetableVotes,
                targetableConfidence,
                targetableResolved,
                targetCount,
                targetCountVotes,
                targetCountConfidence,
                targetCountResolved,
                stop,
                stopVotes,
                stopConfidence,
                stopResolved,
                targetableResolved && targetCountResolved && stopResolved));

            var startMs = bin * 1_000L;
            if (voterCount < minVoters)
            {
                unresolved.Add(new BardAxesUnresolved(
                    startMs,
                    "coverage",
                    0,
                    voterCount,
                    parsesCount - voterCount,
                    voterCount,
                    (double)voterCount / parsesCount,
                    "insufficient-coverage"));
                continue;
            }

            if (!targetableResolved)
            {
                unresolved.Add(new BardAxesUnresolved(
                    startMs,
                    "targetable",
                    targetable ? 1 : 0,
                    targetableVotes,
                    voterCount - targetableVotes,
                    voterCount,
                    targetableConfidence,
                    "below-confidence"));
            }

            if (!targetCountResolved)
            {
                unresolved.Add(new BardAxesUnresolved(
                    startMs,
                    "targetCount",
                    targetCount,
                    targetCountVotes,
                    voterCount - targetCountVotes,
                    voterCount,
                    targetCountConfidence,
                    "below-confidence"));
            }

            if (!stopResolved)
            {
                unresolved.Add(new BardAxesUnresolved(
                    startMs,
                    "stop",
                    stop ? 1 : 0,
                    stopVotes,
                    voterCount - stopVotes,
                    voterCount,
                    stopConfidence,
                    "below-confidence"));
            }
        }

        var consensus = new BardAxesConsensus(
            BuildBooleanWindows(seconds, static second => second.TargetableResolved && !second.Targetable,
                static second => second.TargetableConfidence, static second => second.Voters),
            BuildTargetCountWindows(seconds),
            BuildBooleanWindows(seconds, static second => second.StopResolved && second.Stop,
                static second => second.StopConfidence, static second => second.Voters));

        var comparison = BuildComparison(consensus, seconds, facts, manual, draft);
        var gate = BuildGate(comparison, consensus, manual);
        var parseSummary = BuildParseSummary(facts);
        var method = BuildMethod(facts);

        return new BardAxesReport(
            "brd-axes-v1",
            fight,
            set,
            generatedOn,
            1_000,
            confidence,
            parseSummary,
            method,
            seconds,
            consensus,
            unresolved,
            comparison,
            gate);
    }

    private static ParseFacts BuildFacts(BardAxesParseInput input)
    {
        var bossIds = input.BossActorIds
            .Where(id => id > 0)
            .Distinct()
            .Order()
            .ToArray();
        var bossSet = bossIds.ToHashSet();
        var duration = input.DurationMs;
        if (duration <= 0)
            throw new InvalidDataException($"{input.Id}: duration must be positive.");

        var binCount = (int)((duration + 999L) / 1_000L);
        if (binCount < 1)
            binCount = 1;

        var transitions = new List<BossTransition>();
        foreach (var item in input.Events)
        {
            if (!string.Equals(item.Type, BardAxesEventType.TargetabilityUpdate, StringComparison.Ordinal)
                || item.Targetable is not { } flag)
            {
                continue;
            }

            var actor = item.TargetId ?? item.SourceId;
            if (actor is not { } actorId || !bossSet.Contains(actorId))
                continue;

            transitions.Add(new BossTransition(
                item.Timestamp - input.StartTime,
                actorId,
                flag != 0,
                item.Order));
        }

        transitions.Sort(static (left, right) =>
        {
            var time = left.RelativeMs.CompareTo(right.RelativeMs);
            return time != 0 ? time : left.Order.CompareTo(right.Order);
        });

        var firstFlag = new Dictionary<long, bool>();
        foreach (var transition in transitions)
            firstFlag.TryAdd(transition.ActorId, transition.Targetable);

        // 第一条事件是切换，所以它之前的状态取反面；没有事件的 actor 视为可选中。
        var states = bossIds
            .Select(actorId => firstFlag.TryGetValue(actorId, out var flag) ? !flag : true)
            .ToArray();
        var initialCount = states.Count(static state => state);
        var targetableCount = initialCount;
        var changes = new List<CountChange>();
        foreach (var transition in transitions)
        {
            var index = Array.IndexOf(bossIds, transition.ActorId);
            if (index < 0 || states[index] == transition.Targetable)
                continue;
            states[index] = transition.Targetable;
            targetableCount += transition.Targetable ? 1 : -1;
            changes.Add(new CountChange(transition.RelativeMs, targetableCount));
        }

        var openEnded = states.Count(static state => !state);
        var counts = new int[binCount];
        for (var bin = 0; bin < binCount; bin++)
        {
            var sampleMs = Math.Min((bin * 1_000L) + 500L, duration);
            counts[bin] = SampleCount(changes, initialCount, sampleMs);
        }

        var activeBins = new HashSet<int>();
        var damageTargets = new List<BardDamageTarget>();
        foreach (var item in input.Events)
        {
            var relativeMs = item.Timestamp - input.StartTime;
            if (item.SourceId == input.BardActorId)
            {
                if (item.Type is BardAxesEventType.Cast or BardAxesEventType.BeginCast or BardAxesEventType.Damage
                    && relativeMs >= 0
                    && relativeMs < duration)
                {
                    activeBins.Add((int)(relativeMs / 1_000L));
                }

                if (string.Equals(item.Type, BardAxesEventType.Damage, StringComparison.Ordinal)
                    && item.TargetId is { } target
                    && target > 0
                    && !bossSet.Contains(target)
                    && relativeMs >= 0
                    && relativeMs < duration)
                {
                    damageTargets.Add(new BardDamageTarget(relativeMs, target));
                }
            }
        }

        var nonBossIntervals = BuildNonBossIntervals(input.Events, bossSet, input.StartTime, duration)
            .ToArray();

        var stop = new bool[binCount];
        for (var bin = 0; bin < binCount; bin++)
            stop[bin] = !activeBins.Contains(bin);

        return new ParseFacts(input, binCount, counts, stop, transitions, openEnded, damageTargets, nonBossIntervals);
    }

    private static IEnumerable<NonBossTargetableInterval> BuildNonBossIntervals(
        IReadOnlyList<BardAxesEvent> events,
        HashSet<long> bossSet,
        long startTime,
        long duration)
    {
        var byActor = new Dictionary<long, List<(long RelativeMs, bool Targetable, int Order)>>();
        foreach (var item in events)
        {
            if (!string.Equals(item.Type, BardAxesEventType.TargetabilityUpdate, StringComparison.Ordinal)
                || item.Targetable is not { } flag)
            {
                continue;
            }

            var actor = item.TargetId ?? item.SourceId;
            if (actor is not { } actorId || actorId <= 0 || bossSet.Contains(actorId))
                continue;
            if (!byActor.TryGetValue(actorId, out var list))
            {
                list = [];
                byActor[actorId] = list;
            }

            list.Add((item.Timestamp - startTime, flag != 0, item.Order));
        }

        foreach (var pair in byActor.OrderBy(entry => entry.Key))
        {
            var list = pair.Value;
            list.Sort(static (left, right) =>
            {
                var time = left.RelativeMs.CompareTo(right.RelativeMs);
                return time != 0 ? time : left.Order.CompareTo(right.Order);
            });

            var state = !list[0].Targetable;
            var startedAt = state ? 0L : -1L;
            foreach (var item in list)
            {
                var at = Math.Clamp(item.RelativeMs, 0L, duration);
                if (state && startedAt >= 0 && at > startedAt)
                    yield return new NonBossTargetableInterval(startedAt, at, pair.Key);
                state = item.Targetable;
                startedAt = state ? at : -1L;
            }

            if (state && startedAt >= 0 && duration > startedAt)
                yield return new NonBossTargetableInterval(startedAt, duration, pair.Key);
        }
    }

    private static int SampleCount(List<CountChange> changes, int initialCount, long atMs)
    {
        var low = 0;
        var high = changes.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (changes[middle].RelativeMs <= atMs)
                low = middle + 1;
            else
                high = middle;
        }

        return low == 0 ? initialCount : changes[low - 1].Count;
    }

    private static IReadOnlyList<BardAxesWindow> BuildBooleanWindows(
        IReadOnlyList<BardAxesSecond> seconds,
        Func<BardAxesSecond, bool> selected,
        Func<BardAxesSecond, double> confidence,
        Func<BardAxesSecond, int> voters)
    {
        var indices = new List<int>();
        for (var index = 0; index < seconds.Count; index++)
        {
            if (selected(seconds[index]))
                indices.Add(index);
        }

        var windows = new List<BardAxesWindow>();
        foreach (var run in MergeIndices(indices))
        {
            var minimumVoters = int.MaxValue;
            var minimumConfidence = double.MaxValue;
            for (var index = run.Start; index <= run.End; index++)
            {
                minimumVoters = Math.Min(minimumVoters, voters(seconds[index]));
                minimumConfidence = Math.Min(minimumConfidence, confidence(seconds[index]));
            }

            windows.Add(new BardAxesWindow(
                run.Start * 1_000L,
                (run.End + 1) * 1_000L,
                run.End - run.Start + 1,
                minimumVoters,
                minimumConfidence));
        }

        return windows;
    }

    private static IReadOnlyList<BardAxesTargetCountWindow> BuildTargetCountWindows(
        IReadOnlyList<BardAxesSecond> seconds)
    {
        var indices = new List<int>();
        for (var index = 0; index < seconds.Count; index++)
        {
            if (seconds[index].TargetCountResolved && seconds[index].TargetCount >= 2)
                indices.Add(index);
        }

        var windows = new List<BardAxesTargetCountWindow>();
        foreach (var run in MergeIndices(indices))
        {
            var minimumVoters = int.MaxValue;
            var minimumConfidence = double.MaxValue;
            var targetCount = 0;
            for (var index = run.Start; index <= run.End; index++)
            {
                var second = seconds[index];
                minimumVoters = Math.Min(minimumVoters, second.Voters);
                minimumConfidence = Math.Min(minimumConfidence, second.TargetCountConfidence);
                targetCount = Math.Max(targetCount, second.TargetCount);
            }

            windows.Add(new BardAxesTargetCountWindow(
                run.Start * 1_000L,
                (run.End + 1) * 1_000L,
                run.End - run.Start + 1,
                targetCount,
                minimumVoters,
                minimumConfidence));
        }

        return windows;
    }

    // 连续秒合并；两个真段之间只隔 1 秒时桥接（低置信度或 1 秒可选中抖动不切窗）。
    private static List<(int Start, int End)> MergeIndices(IReadOnlyList<int> indices)
    {
        var runs = new List<(int Start, int End)>();
        var selected = indices.ToHashSet();
        foreach (var index in indices)
        {
            if (runs.Count == 0)
            {
                runs.Add((index, index));
                continue;
            }

            var last = runs[^1];
            if (index == last.End + 1 || (index == last.End + 2 && !selected.Contains(last.End + 1)))
                runs[^1] = (last.Start, index);
            else
                runs.Add((index, index));
        }

        return runs;
    }

    private static BardAxesComparison BuildComparison(
        BardAxesConsensus consensus,
        IReadOnlyList<BardAxesSecond> seconds,
        IReadOnlyList<ParseFacts> facts,
        BardAxesScheduleAxis? manual,
        BardAxesScheduleAxis? draft)
    {
        var machine = consensus.UntargetableWindows;
        var manualSpans = manual?.Untargetable ?? [];
        var matched = new List<BardAxesWindowMatch>();
        var unmatched = new List<BardAxesUnmatched>();
        var used = new bool[machine.Count];

        foreach (var span in manualSpans)
        {
            var candidate = -1;
            var bestKey = (Distance: long.MaxValue, EndDistance: long.MaxValue, Start: long.MaxValue);
            for (var index = 0; index < machine.Count; index++)
            {
                if (used[index])
                    continue;
                var dStart = machine[index].StartMs - span.StartMs;
                if (Math.Abs(dStart) > MatchToleranceMs)
                    continue;
                var dEnd = machine[index].EndMs - span.EndMs;
                var key = (Math.Abs(dStart), Math.Abs(dEnd), machine[index].StartMs);
                if (key.CompareTo(bestKey) < 0)
                {
                    bestKey = key;
                    candidate = index;
                }
            }

            if (candidate < 0)
            {
                matched.Add(new BardAxesWindowMatch(
                    span.StartMs, span.EndMs, null, null, null, null, false, "manual-only"));
                unmatched.Add(new BardAxesUnmatched(
                    "manual",
                    span.StartMs,
                    span.EndMs,
                    "manual-from-cast-gaps",
                    false,
                    "the manual axis derives this window from bard GCD gaps; the targetability feed has no matching boss-untargetable interval."));
                continue;
            }

            used[candidate] = true;
            var window = machine[candidate];
            var startDelta = window.StartMs - span.StartMs;
            var endDelta = window.EndMs - span.EndMs;
            var within = Math.Abs(startDelta) <= MatchToleranceMs && Math.Abs(endDelta) <= MatchToleranceMs;
            matched.Add(new BardAxesWindowMatch(
                span.StartMs,
                span.EndMs,
                window.StartMs,
                window.EndMs,
                startDelta,
                endDelta,
                within,
                within ? "within-tolerance" : "boundary-mismatch"));
        }

        for (var index = 0; index < machine.Count; index++)
        {
            if (used[index])
                continue;
            var window = machine[index];
            unmatched.Add(ClassifyMachineWindow(window, seconds, facts));
        }

        unmatched.Sort(static (left, right) =>
        {
            var side = string.CompareOrdinal(left.Side, right.Side);
            if (side != 0)
                return side;
            var start = left.StartMs.CompareTo(right.StartMs);
            return start != 0 ? start : left.EndMs.CompareTo(right.EndMs);
        });

        var draftComparison = BuildDraftComparison(draft, consensus, unmatched, matched);
        var manualStatus = manual is null
            ? "absent"
            : manual.Untargetable.Count == 0
                ? "no-untargetable-windows"
                : "present";

        return new BardAxesComparison(
            manual?.Source ?? string.Empty,
            manualStatus,
            manual?.LengthMs ?? 0,
            manualSpans,
            manual?.Targetable ?? [],
            matched,
            unmatched,
            draftComparison);
    }

    private static BardAxesUnmatched ClassifyMachineWindow(
        BardAxesWindow window,
        IReadOnlyList<BardAxesSecond> seconds,
        IReadOnlyList<ParseFacts> facts)
    {
        var resolvedStops = seconds
            .Where(second => second.StopResolved
                && second.StartMs >= window.StartMs
                && second.StartMs < window.EndMs)
            .ToArray();
        var activeSeconds = resolvedStops.Count(second => !second.Stop);
        var stoppedSeconds = resolvedStops.Count(second => second.Stop);
        var bardActive = activeSeconds > stoppedSeconds;

        var nonBossActors = new SortedSet<long>();
        var nonBossDamage = 0;
        var nearStart = false;
        var nearEnd = false;
        foreach (var fact in facts)
        {
            foreach (var interval in fact.NonBossIntervals)
            {
                if (interval.StartMs < window.EndMs && interval.EndMs > window.StartMs)
                    nonBossActors.Add(interval.ActorId);
            }

            foreach (var damage in fact.DamageTargets)
            {
                if (damage.RelativeMs >= window.StartMs && damage.RelativeMs < window.EndMs)
                {
                    nonBossDamage++;
                    nonBossActors.Add(damage.TargetId);
                }
            }

            foreach (var transition in fact.Transitions)
            {
                if (Math.Abs(transition.RelativeMs - window.StartMs) <= 2_000L)
                    nearStart = true;
                if (Math.Abs(transition.RelativeMs - window.EndMs) <= 2_000L)
                    nearEnd = true;
            }
        }

        var actors = string.Join(",", nonBossActors.Select(id => id.ToString(CultureInfo.InvariantCulture)));
        var duration = window.EndMs - window.StartMs;
        if (duration <= 5_000L && nearStart && nearEnd)
        {
            return new BardAxesUnmatched(
                "machine",
                window.StartMs,
                window.EndMs,
                "phase-change-actor-swap",
                true,
                FormattableString.Invariant(
                    $"short boss-absent gap bounded by targetability transitions (start event within 2000 ms of {window.StartMs} ms, end event within 2000 ms of {window.EndMs} ms); the manual axis only keeps player-downtime windows, not actor swaps."));
        }

        if (bardActive && (nonBossActors.Count > 0 || nonBossDamage > 0))
        {
            return new BardAxesUnmatched(
                "machine",
                window.StartMs,
                window.EndMs,
                "add-phase-boss-away",
                true,
                FormattableString.Invariant(
                    $"boss actors were untargetable while non-boss actor(s) [{actors}] remained targetable ({nonBossDamage} bard damage events at those targets) and the bard kept casting; the manual axis records player-downtime gaps, not boss-absent add phases."));
        }

        if (bardActive)
        {
            return new BardAxesUnmatched(
                "machine",
                window.StartMs,
                window.EndMs,
                "machine-untargetable-bard-active",
                false,
                "targetabilityupdate says the bosses were untargetable while the bard kept casting; v2 cannot distinguish untargetable from invulnerable without a damage-landing probe, so the difference stays unexplained.");
        }

        if (stoppedSeconds > activeSeconds)
        {
            return new BardAxesUnmatched(
                "machine",
                window.StartMs,
                window.EndMs,
                "machine-only-stop-confirmed",
                false,
                "the consensus stop fact covers this window, but the manual axis has no matching untargetable window; the manual axis needs review before this can be treated as explained.");
        }

        return new BardAxesUnmatched(
            "machine",
            window.StartMs,
            window.EndMs,
            "machine-only-window",
            false,
            "the machine consensus has an untargetable window with no manual counterpart and no stop/add evidence to classify it.");
    }

    private static BardAxesDraftComparison BuildDraftComparison(
        BardAxesScheduleAxis? draft,
        BardAxesConsensus consensus,
        IReadOnlyList<BardAxesUnmatched> unmatched,
        IReadOnlyList<BardAxesWindowMatch> matchedManual)
    {
        if (draft is null)
            return new BardAxesDraftComparison(null, "absent", [], []);

        var machine = consensus.UntargetableWindows;
        var used = new bool[machine.Count];
        var diffs = new List<BardAxesDraftDiff>();
        foreach (var span in draft.Untargetable)
        {
            var candidate = -1;
            var bestKey = (Distance: long.MaxValue, EndDistance: long.MaxValue, Start: long.MaxValue);
            for (var index = 0; index < machine.Count; index++)
            {
                if (used[index])
                    continue;
                var dStart = machine[index].StartMs - span.StartMs;
                if (Math.Abs(dStart) > MatchToleranceMs)
                    continue;
                var dEnd = machine[index].EndMs - span.EndMs;
                var key = (Math.Abs(dStart), Math.Abs(dEnd), machine[index].StartMs);
                if (key.CompareTo(bestKey) < 0)
                {
                    bestKey = key;
                    candidate = index;
                }
            }

            if (candidate < 0)
            {
                diffs.Add(new BardAxesDraftDiff(
                    span.StartMs,
                    span.EndMs,
                    null,
                    null,
                    null,
                    null,
                    "draft-only-window",
                    true,
                    "the draft has a window with no consensus counterpart; the draft is a single aligned-downtime pass, so this is the expected outlier case."));
                continue;
            }

            used[candidate] = true;
            var window = machine[candidate];
            var startDelta = window.StartMs - span.StartMs;
            var endDelta = window.EndMs - span.EndMs;
            var within = Math.Abs(startDelta) <= MatchToleranceMs && Math.Abs(endDelta) <= MatchToleranceMs;
            diffs.Add(new BardAxesDraftDiff(
                span.StartMs,
                span.EndMs,
                window.StartMs,
                window.EndMs,
                startDelta,
                endDelta,
                within ? "within-tolerance" : "draft-boundary-outside-consensus",
                true,
                within
                    ? "both edges are within the 1000 ms gate; no explanation is needed."
                    : FormattableString.Invariant(
                        $"the single-parse draft differs from the 20-parse consensus by {startDelta} ms at start and {endDelta} ms at end; the consensus majority wins.")));
        }

        for (var index = 0; index < machine.Count; index++)
        {
            if (used[index])
                continue;
            var window = machine[index];
            var classification = unmatched.FirstOrDefault(item =>
                string.Equals(item.Side, "machine", StringComparison.Ordinal)
                && item.StartMs == window.StartMs
                && item.EndMs == window.EndMs);
            var manualConfirmed = matchedManual.Any(item =>
                item.Matched
                && item.MachineStart == window.StartMs
                && item.MachineEnd == window.EndMs);
            var explained = manualConfirmed || (classification?.Explained ?? false);
            var detail = manualConfirmed
                ? "the draft missed a window that the manual axis and the 20-parse consensus both confirm."
                : classification is null
                    ? "the consensus window has no draft counterpart."
                    : FormattableString.Invariant(
                        $"the consensus window has no draft counterpart: {classification.Category} — {classification.Detail}");
            diffs.Add(new BardAxesDraftDiff(
                null,
                null,
                window.StartMs,
                window.EndMs,
                null,
                null,
                "consensus-only-window",
                explained,
                detail));
        }

        diffs.Sort(static (left, right) =>
        {
            var draftSort = (left.DraftStart ?? long.MaxValue).CompareTo(right.DraftStart ?? long.MaxValue);
            if (draftSort != 0)
                return draftSort;
            return (left.ConsensusStart ?? long.MaxValue).CompareTo(right.ConsensusStart ?? long.MaxValue);
        });

        var status = diffs.All(diff => diff.Explained) ? "explained" : "unexplained";
        return new BardAxesDraftComparison(draft.Source, status, draft.Untargetable, diffs);
    }

    private static BardAxesGate BuildGate(
        BardAxesComparison comparison,
        BardAxesConsensus consensus,
        BardAxesScheduleAxis? manual)
    {
        var machine = consensus.UntargetableWindows;
        var matchedWithin = comparison.Matched.Count(item => item.Matched);
        var matchedTotal = comparison.Matched.Count(item => item.MachineStart is not null);
        var unexplained = comparison.Unmatched.Count(item => !item.Explained);
        var explained = comparison.Unmatched.Count(item => item.Explained);

        string c1Status;
        string c1Reason;
        if (manual is null || manual.Untargetable.Count == 0)
        {
            if (machine.Count == 0)
            {
                c1Status = "pass";
                c1Reason = "manual axis has no untargetable windows and the machine consensus has none (empty-vs-empty).";
            }
            else
            {
                c1Status = "no-baseline";
                c1Reason = FormattableString.Invariant(
                    $"manual axis has no untargetable windows; the machine consensus found {machine.Count} (listed in comparison.unmatched[]), so there is no manual baseline to reproduce.");
            }
        }
        else if (matchedWithin == comparison.Matched.Count && unexplained == 0)
        {
            c1Status = "pass";
            c1Reason = FormattableString.Invariant(
                $"all {comparison.Matched.Count} manual window(s) matched within 1000 ms on both edges; {explained} unmatched machine window(s) classified as explained.");
        }
        else
        {
            c1Status = "fail";
            c1Reason = FormattableString.Invariant(
                $"{matchedWithin}/{comparison.Matched.Count} manual window(s) within 1000 ms on both edges; {unexplained} unmatched window(s) unexplained, {explained} explained.");
        }

        var draftStatus = comparison.Draft.Status;
        var status = string.Equals(c1Status, "fail", StringComparison.Ordinal)
            || string.Equals(draftStatus, "unexplained", StringComparison.Ordinal)
                ? "fail"
                : c1Status;
        var exitCode = string.Equals(status, "fail", StringComparison.Ordinal) ? 1 : 0;
        var reason = c1Reason + FormattableString.Invariant($" draft={draftStatus}.");
        return new BardAxesGate(
            status,
            exitCode,
            c1Status,
            draftStatus,
            reason,
            matchedTotal,
            matchedWithin,
            unexplained,
            explained);
    }

    private static BardAxesParseSummary BuildParseSummary(IReadOnlyList<ParseFacts> facts)
    {
        var ids = facts
            .Select(fact => fact.Input.Id)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var sources = facts
            .OrderBy(fact => fact.Input.Rank)
            .ThenBy(fact => fact.Input.Id, StringComparer.Ordinal)
            .Select(fact => new BardAxesParseSource(
                fact.Input.Id,
                fact.Input.Rank,
                fact.Input.CacheRelativePath,
                fact.Input.BardActorId,
                fact.Input.BossActorIds.Order().ToArray(),
                fact.Input.DurationMs,
                fact.Input.IdentityHitRate,
                fact.Input.Events.Count(item =>
                    string.Equals(item.Type, BardAxesEventType.TargetabilityUpdate, StringComparison.Ordinal)),
                fact.OpenEndedTargetability))
            .ToArray();
        return new BardAxesParseSummary(facts.Count, ids, sources);
    }

    private static BardAxesMethod BuildMethod(IReadOnlyList<ParseFacts> facts)
    {
        var usedDamageFallback = facts.Any(fact =>
            string.Equals(fact.Input.BossActorSource, "damage-targets", StringComparison.Ordinal));
        return new BardAxesMethod(
            usedDamageFallback
                ? "bard hostile damage targets (actors.json had no Boss actor observed in the fight)"
                : "actors.json subType == Boss filtered to actors that appear in this fight's events",
            "1 s bins from fight start; each bin is sampled at startMs + 500 ms (clamped to fight end); windows are reported on the bin grid.",
            "the first targetabilityupdate for an actor is a transition, so the state before it is the opposite; an actor with no event is targetable.",
            "no bard cast, begincast or damage event in the bin; the bard actor is the sequence bardActorId, validated against the sequence actions (identity hit rate >= 0.99).",
            "consensus is the value with the most votes; confidence is winning votes / parses covering that second; a second is unresolved below --confidence or below majority coverage.",
            "consecutive resolved seconds merge; a single 1 s hole is bridged; boundaries are the first/last bin edges.");
    }

    private sealed record ParseFacts(
        BardAxesParseInput Input,
        int BinCount,
        int[] TargetCounts,
        bool[] Stop,
        IReadOnlyList<BossTransition> Transitions,
        int OpenEndedTargetability,
        IReadOnlyList<BardDamageTarget> DamageTargets,
        IReadOnlyList<NonBossTargetableInterval> NonBossIntervals);

    private readonly record struct BossTransition(long RelativeMs, long ActorId, bool Targetable, int Order);

    private readonly record struct CountChange(long RelativeMs, int Count);

    private readonly record struct NonBossTargetableInterval(long StartMs, long EndMs, long ActorId);

    private readonly record struct BardDamageTarget(long RelativeMs, long TargetId);
}
