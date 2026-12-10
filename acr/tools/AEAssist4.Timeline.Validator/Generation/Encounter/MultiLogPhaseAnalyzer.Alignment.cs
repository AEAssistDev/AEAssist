using System.Globalization;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

// MultiLogPhaseAnalyzer 的跨日志对齐与统计：阶段切分、血量阈值、共识停手、目标、分桶与统计工具。
public static partial class MultiLogPhaseAnalyzer
{
    private static PhaseSplitCandidate? DetectPhaseSplit(
        List<AlignedEvent> backbone,
        List<NormalizedFight> fights,
        EncounterAnalysisOptions options)
    {
        if (fights.Count < 2 || backbone.Count < 2)
            return null;

        for (var i = 1; i < backbone.Count; i++)
        {
            var candidate = backbone[i];
            var absTimes = candidate.Observations.Select(static o => (double)o.Event.OffsetMs).ToList();
            var stdAbs = StdDev(absTimes);

            if (stdAbs <= options.DivergentTimeStdDevMs)
                continue;

            // 检查以候选事件 E* 重锚之后，后续骨干事件的时间标准差是否降到 < 1500ms。
            var subsequent = backbone.Skip(i + 1).ToList();
            if (subsequent.Count > 0)
            {
                var reanchoredConverged = true;
                foreach (var sub in subsequent)
                {
                    var deltas = new List<double>();
                    foreach (var obs in sub.Observations)
                    {
                        var anchorObs = candidate.Observations.FirstOrDefault(a => a.FightIndex == obs.FightIndex);
                        if (anchorObs is not null)
                            deltas.Add(obs.Event.OffsetMs - anchorObs.Event.OffsetMs);
                    }

                    if (deltas.Count >= 2 && StdDev(deltas) >= options.StableTimeStdDevMs)
                    {
                        reanchoredConverged = false;
                        break;
                    }
                }

                if (!reanchoredConverged)
                    continue;
            }

            // 计算 E* 之前 Boss 血量统计及 Fast/Slow 分桶收敛度。
            var hpAll = candidate.Observations
                .Where(static o => o.Event.BossHpPercentBefore is not null)
                .Select(static o => o.Event.BossHpPercentBefore!.Value)
                .ToList();

            var hpFast = candidate.Observations
                .Where(o => fights[o.FightIndex].Bucket == KillTimeBucket.Fast && o.Event.BossHpPercentBefore is not null)
                .Select(static o => o.Event.BossHpPercentBefore!.Value)
                .ToList();

            var timesSlow = candidate.Observations
                .Where(o => fights[o.FightIndex].Bucket == KillTimeBucket.Slow)
                .Select(static o => (double)o.Event.OffsetMs)
                .ToList();

            var hpSlow = candidate.Observations
                .Where(o => fights[o.FightIndex].Bucket == KillTimeBucket.Slow && o.Event.BossHpPercentBefore is not null)
                .Select(static o => o.Event.BossHpPercentBefore!.Value)
                .ToList();

            var stdHpAll = hpAll.Count >= 2 ? StdDev(hpAll) : double.MaxValue;
            var stdHpFast = hpFast.Count >= 2 ? StdDev(hpFast) : double.MaxValue;
            var stdTimeSlow = timesSlow.Count >= 2 ? StdDev(timesSlow) : double.MaxValue;
            var stdHpSlow = hpSlow.Count >= 2 ? StdDev(hpSlow) : double.MaxValue;

            var killTimes = candidate.Observations.Select(o => (double)fights[o.FightIndex].DurationMs).ToList();
            var corr = PearsonCorrelation(absTimes, killTimes);

            var hasUntargetable = fights.Any(f =>
                f.DowntimeWindows.Any(w => Math.Abs(w.StartMs - (candidate.Observations.FirstOrDefault()?.Event.OffsetMs ?? 0)) <= 5_000));

            if (stdHpAll < options.StableHpStdDevPercent)
            {
                var threshold = ComputeHpThreshold(hpAll);
                return new PhaseSplitCandidate(
                    i,
                    candidate,
                    candidate.Key.ActionId,
                    (long)Math.Round(Median(absTimes)),
                    threshold,
                    IsDualGated: false,
                    SlowTimeFallbackMs: 0,
                    hasUntargetable,
                    new EncounterEvidenceEntry(
                        "phase-split",
                        $"Split at E*={candidate.Representative.Name ?? candidate.Key.ActionId.ToString(CultureInfo.InvariantCulture)}: sigma_t={stdAbs:0}ms, sigma_hp={stdHpAll:0.00}%, hpThreshold={threshold:0.#}%.",
                        Metrics: new Dictionary<string, double>
                        {
                            ["sigmaTimeMs"] = stdAbs,
                            ["sigmaHpPercent"] = stdHpAll,
                            ["corrKillTime"] = corr,
                            ["hpThresholdPercent"] = threshold,
                        }));
            }

            if (stdHpFast < options.StableHpStdDevPercent
                && stdTimeSlow < options.StableTimeStdDevMs
                && stdHpSlow >= options.StableHpStdDevPercent)
            {
                var threshold = ComputeHpThreshold(hpFast);
                var slowTimeMs = (long)Math.Round(Median(timesSlow));
                return new PhaseSplitCandidate(
                    i,
                    candidate,
                    candidate.Key.ActionId,
                    (long)Math.Round(Median(absTimes)),
                    threshold,
                    IsDualGated: true,
                    SlowTimeFallbackMs: slowTimeMs,
                    hasUntargetable,
                    new EncounterEvidenceEntry(
                        "phase-split-dual",
                        $"Dual-gated split at E*: fast bucket converges on HP (sigma_hp_fast={stdHpFast:0.00}%, threshold={threshold:0.#}%), slow bucket converges on time (sigma_t_slow={stdTimeSlow:0}ms, time={slowTimeMs}ms).",
                        Metrics: new Dictionary<string, double>
                        {
                            ["sigmaHpFastPercent"] = stdHpFast,
                            ["sigmaTimeSlowMs"] = stdTimeSlow,
                            ["sigmaHpSlowPercent"] = stdHpSlow,
                            ["hpThresholdPercent"] = threshold,
                            ["slowTimeMs"] = slowTimeMs,
                        }));
            }
        }

        return null;
    }

    private static float ComputeHpThreshold(List<double> observedHp)
    {
        if (observedHp.Count == 0)
            return 70f;
        var mean = observedHp.Average();
        var max = observedHp.Max();
        var rounded = Math.Round(mean);
        if (Math.Abs(mean - rounded) <= 0.6 && max < rounded)
            return (float)Math.Clamp(rounded, 1.0, 99.9);
        return (float)Math.Clamp(Math.Round(max + 0.5, 1), 1.0, 99.9);
    }

    private static List<NormalizedFight> ShiftFightsFromAnchor(
        List<NormalizedFight> fights,
        Dictionary<int, long> anchorByFight)
    {
        var shifted = new List<NormalizedFight>(fights.Count);
        for (var i = 0; i < fights.Count; i++)
        {
            var f = fights[i];
            var anchor = anchorByFight[i];
            var shiftedEvents = f.Events
                .Where(e => e.OffsetMs >= anchor)
                .Select(e => e with { OffsetMs = e.OffsetMs - anchor })
                .ToList();
            var shiftedDowntime = f.DowntimeWindows
                .Where(w => w.EndMs > anchor)
                .Select(w => new TimelineInterval(Math.Max(0L, w.StartMs - anchor), w.EndMs - anchor))
                .ToList();

            shifted.Add(new NormalizedFight
            {
                ReportCode = f.ReportCode,
                FightId = f.FightId,
                EncounterId = f.EncounterId,
                EncounterName = f.EncounterName,
                ZoneId = f.ZoneId,
                DurationMs = Math.Max(1_000L, f.DurationMs - anchor),
                Bucket = f.Bucket,
                PrimaryBoss = f.PrimaryBoss,
                DowntimeWindows = shiftedDowntime,
                DowntimeInferredFromPartyGap = f.DowntimeInferredFromPartyGap,
                Events = shiftedEvents,
                HpSamples = f.HpSamples,
            });
        }
        return shifted;
    }

    private static List<AlignedEvent> AlignEventsAcrossLogs(List<NormalizedFight> fights)
    {
        var map = new Dictionary<(uint ActionId, int Occurrence), AlignedEvent>();
        for (var fIdx = 0; fIdx < fights.Count; fIdx++)
        {
            var occ = new Dictionary<uint, int>();
            var events = fights[fIdx].Events;
            for (var eIdx = 0; eIdx < events.Count; eIdx++)
            {
                var ev = events[eIdx];
                var count = occ.GetValueOrDefault(ev.ActionId) + 1;
                occ[ev.ActionId] = count;

                var key = (ev.ActionId, count);
                if (!map.TryGetValue(key, out var aligned))
                {
                    aligned = new AlignedEvent(key, ev, []);
                    map[key] = aligned;
                }
                aligned.Observations.Add(new EventObservation(fIdx, ev));
            }
        }

        var list = map.Values.ToList();
        list.Sort(static (left, right) =>
        {
            var lm = left.Observations.Average(static o => (double)o.Event.OffsetMs);
            var rm = right.Observations.Average(static o => (double)o.Event.OffsetMs);
            var cmp = lm.CompareTo(rm);
            if (cmp != 0) return cmp;
            cmp = left.Key.ActionId.CompareTo(right.Key.ActionId);
            return cmp != 0 ? cmp : left.Key.Occurrence.CompareTo(right.Key.Occurrence);
        });
        return list;
    }

    private static IReadOnlyList<TimelineSegment> ComputeConsensusDowntime(
        List<NormalizedFight> fights,
        long lengthMs)
    {
        if (fights.Count == 0)
            return [];

        var first = fights[0].DowntimeWindows;
        if (first.Count == 0)
            return [];

        var consensus = new List<TimelineInterval>();
        var minSupport = Math.Max(1, (int)Math.Ceiling(fights.Count * 0.70));

        foreach (var candidate in first)
        {
            var matched = new List<TimelineInterval> { candidate };
            for (var f = 1; f < fights.Count; f++)
            {
                foreach (var other in fights[f].DowntimeWindows)
                {
                    if (Math.Min(candidate.EndMs, other.EndMs) > Math.Max(candidate.StartMs, other.StartMs)
                        || Math.Abs(candidate.StartMs - other.StartMs) <= 4_000)
                    {
                        matched.Add(other);
                        break;
                    }
                }
            }

            if (matched.Count < minSupport)
                continue;

            var startMs = Math.Clamp((long)Math.Round(Median(matched.Select(static m => (double)m.StartMs))), 0L, lengthMs - 1);
            var endMs = Math.Clamp((long)Math.Round(Median(matched.Select(static m => (double)m.EndMs))), startMs + 1, lengthMs);
            consensus.Add(new TimelineInterval(startMs, endMs));
        }

        return MergeIntervals(consensus)
            .Where(i => i.EndMs <= lengthMs && i.EndMs > i.StartMs)
            .Select(static i => new TimelineSegment(i.StartMs, i.EndMs, TimelineWindowFlags.Untargetable))
            .ToArray();
    }

    private static IReadOnlyList<TimelinePhaseScript> ProjectWindowsIntoPhase(
        long phaseStartMs,
        long phaseEndMs,
        IReadOnlyList<TimelineSegment> segments)
    {
        var result = new List<TimelinePhaseScript>();
        foreach (var seg in segments)
        {
            var start = Math.Max(seg.StartMs, phaseStartMs);
            var end = Math.Min(seg.EndMs, phaseEndMs);
            if (end > start)
                result.Add(new TimelinePhaseScript(start - phaseStartMs, end - start, seg.Window));
        }
        return result;
    }

    private static IReadOnlyList<TimelineTarget> BuildTargets(
        List<NormalizedFight> fights,
        LuminaLookupAdapter lumina,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var boss = fights.Select(static f => f.PrimaryBoss).FirstOrDefault(static b => b is not null);
        if (boss is null)
        {
            unresolved.Add(new EncounterUnresolvedEntry(
                "missing-boss-actor",
                "missing-data-id",
                "No primary Boss actor was identified in the sample logs.",
                "Omitted schedule.targets; runtime uses default primary target."));
            return [];
        }

        if (!lumina.TryGetBnpc(boss.GameId, boss.Name, out var bnpcInfo))
        {
            unresolved.Add(new EncounterUnresolvedEntry(
                $"missing-data-id-{boss.GameId}",
                "missing-data-id",
                $"Boss '{boss.Name ?? "Unknown"}' (gameID={boss.GameId}) has no Lumina DataId mapping.",
                "Omitted from schedule.targets rather than guessing DataId=0."));
            return [];
        }

        return
        [
            new TimelineTarget(
                "boss",
                bnpcInfo.DataId,
                TimelineTargetRole.Focus,
                0,
                null,
                [],
                bnpcInfo.BnpcNameId,
                bnpcInfo.Name ?? boss.Name),
        ];
    }

    private static void CollectUnknownDamageUnresolved(
        IReadOnlyList<TimelineEncounterEvent> globalEvents,
        TimelinePhaseGraph graph,
        List<EncounterUnresolvedEntry> unresolved)
    {
        var all = new List<TimelineEncounterEvent>(globalEvents);
        foreach (var phase in graph.Phases)
            all.AddRange(phase.Events);

        var unknownIds = new HashSet<uint>();
        foreach (var ev in all)
        {
            if (ev.Kind is TimelineEncounterEventKind.Raidwide or TimelineEncounterEventKind.TankBuster
                or TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed
                && ev.DamageType == TimelineDamageType.Unknown
                && unknownIds.Add(ev.ActionId))
            {
                unresolved.Add(new EncounterUnresolvedEntry(
                    $"unknown-damage-type-{ev.ActionId}",
                    "unknown-damage-type",
                    $"Action {ev.Name ?? ev.ActionId.ToString(CultureInfo.InvariantCulture)} ({ev.ActionId}) has Unknown damageType without Lumina lookup.",
                    "Marked damageType=Unknown."));
            }
        }
    }

    private static void AssignBuckets(List<NormalizedFight> fights)
    {
        if (fights.Count == 0)
            return;

        // 若调用方已在缓存中标注 Bucket，尊重之。
        if (fights.All(static f => Enum.TryParse<KillTimeBucket>(f.BucketString, ignoreCase: true, out _)))
        {
            foreach (var f in fights)
                f.Bucket = Enum.Parse<KillTimeBucket>(f.BucketString!, ignoreCase: true);
            return;
        }

        if (fights.Count == 1)
        {
            fights[0].Bucket = KillTimeBucket.Median;
            return;
        }

        if (fights.Count == 2)
        {
            fights[0].Bucket = KillTimeBucket.Fast;
            fights[1].Bucket = KillTimeBucket.Slow;
            return;
        }

        for (var i = 0; i < fights.Count; i++)
        {
            var ratio = i / (double)(fights.Count - 1);
            fights[i].Bucket = ratio <= 0.34
                ? KillTimeBucket.Fast
                : ratio >= 0.66
                    ? KillTimeBucket.Slow
                    : KillTimeBucket.Median;
        }
    }

    private static void AddBucketEvidence(List<NormalizedFight> fights, List<EncounterEvidenceEntry> evidence)
    {
        var fast = fights.Where(static f => f.Bucket == KillTimeBucket.Fast).ToList();
        var median = fights.Where(static f => f.Bucket == KillTimeBucket.Median).ToList();
        var slow = fights.Where(static f => f.Bucket == KillTimeBucket.Slow).ToList();

        var metrics = new Dictionary<string, double>
        {
            ["totalFights"] = fights.Count,
            ["fastCount"] = fast.Count,
            ["medianCount"] = median.Count,
            ["slowCount"] = slow.Count,
            ["minDurationMs"] = fights.Min(static f => f.DurationMs),
            ["medianDurationMs"] = Median(fights.Select(static f => (double)f.DurationMs)),
            ["maxDurationMs"] = fights.Max(static f => f.DurationMs),
        };

        evidence.Add(new EncounterEvidenceEntry(
            "fflogs-kill-buckets",
            $"Analyzed {fights.Count} fight logs across kill-time buckets (fast={fast.Count}, median={median.Count}, slow={slow.Count}).",
            fights.Select(static f => $"{f.ReportCode}:{f.FightId}").ToArray(),
            metrics));
    }

    private static long ComputeConsensusLengthMs(List<NormalizedFight> fights)
    {
        var maxKill = fights.Max(static f => f.DurationMs);
        // 向上取整到 1000ms，确保所有事件与段在 lengthMs 范围内。
        return Math.Max(1_000L, ((maxKill + 999L) / 1_000L) * 1_000L);
    }

    private static double? GetBossHpBefore(List<(long OffsetMs, double HpPercent)> samples, long offsetMs)
    {
        double? best = null;
        var bestDist = long.MaxValue;
        for (var i = 0; i < samples.Count; i++)
        {
            var (t, hp) = samples[i];
            if (t <= offsetMs)
            {
                var dist = offsetMs - t;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = hp;
                }
            }
        }

        if (best is not null)
            return best;

        for (var i = 0; i < samples.Count; i++)
        {
            var (t, hp) = samples[i];
            var dist = Math.Abs(t - offsetMs);
            if (dist <= 500 && dist < bestDist)
            {
                bestDist = dist;
                best = hp;
            }
        }

        return best;
    }

    private static bool IsKnownPlayerSubType(string? subType) => subType is not null &&
        (TankSubTypes.Contains(subType)
         || subType.Equals("Bard", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Machinist", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Dancer", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("WhiteMage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Scholar", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Astrologian", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Sage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Dragoon", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Monk", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Ninja", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Samurai", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Reaper", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Viper", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("BlackMage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Summoner", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("RedMage", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Pictomancer", StringComparison.OrdinalIgnoreCase)
         || subType.Equals("Player", StringComparison.OrdinalIgnoreCase));

    private static bool IsAutoAttack(string? name, List<FflogsEncounterEvent> hits)
    {
        if (string.Equals(name, "attack", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "melee", StringComparison.OrdinalIgnoreCase))
        {
            return hits.Count <= 1;
        }
        return false;
    }

    private static TimelineDamageType ParseAbilityDamageType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return TimelineDamageType.Unknown;
        if (raw.Equals("Physical", StringComparison.OrdinalIgnoreCase) || raw == "1" || raw == "128")
            return TimelineDamageType.Physical;
        if (raw.Equals("Magical", StringComparison.OrdinalIgnoreCase) || raw == "64" || raw == "1024")
            return TimelineDamageType.Magical;
        if (raw.Equals("Darkness", StringComparison.OrdinalIgnoreCase) || raw == "32")
            return TimelineDamageType.Darkness;
        return TimelineDamageType.Unknown;
    }

    private static List<TimelineInterval> MergeIntervals(List<TimelineInterval> intervals)
    {
        if (intervals.Count <= 1)
            return intervals;
        intervals.Sort(static (a, b) => a.StartMs.CompareTo(b.StartMs));
        var merged = new List<TimelineInterval>(intervals.Count) { intervals[0] };
        for (var i = 1; i < intervals.Count; i++)
        {
            var prev = merged[^1];
            var cur = intervals[i];
            if (cur.StartMs <= prev.EndMs)
                merged[^1] = new TimelineInterval(prev.StartMs, Math.Max(prev.EndMs, cur.EndMs));
            else
                merged.Add(cur);
        }
        return merged;
    }

    private static double Median(IEnumerable<double> values)
    {
        var arr = values.OrderBy(static v => v).ToArray();
        if (arr.Length == 0) return 0;
        var mid = arr.Length / 2;
        return arr.Length % 2 == 1 ? arr[mid] : (arr[mid - 1] + arr[mid]) * 0.5;
    }

    private static double StdDev(IReadOnlyList<double> values)
    {
        if (values.Count < 2)
            return 0.0;
        var mean = values.Average();
        var sumSq = 0.0;
        for (var i = 0; i < values.Count; i++)
        {
            var d = values[i] - mean;
            sumSq += d * d;
        }
        return Math.Sqrt(sumSq / values.Count);
    }

    private static double PearsonCorrelation(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        if (x.Count < 2 || x.Count != y.Count)
            return 0.0;
        var mx = x.Average();
        var my = y.Average();
        double num = 0, dx2 = 0, dy2 = 0;
        for (var i = 0; i < x.Count; i++)
        {
            var dx = x[i] - mx;
            var dy = y[i] - my;
            num += dx * dy;
            dx2 += dx * dx;
            dy2 += dy * dy;
        }
        var den = Math.Sqrt(dx2 * dy2);
        return den > 1e-9 ? num / den : 0.0;
    }
}
