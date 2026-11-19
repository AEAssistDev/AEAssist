namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// DoT 宽限探针（伶牙俐齿 3560，RefreshOnly）：对每次 3560 施放，取目标上两条 DoT 的到期时刻，
/// 看随后 3 s 内 bard 是否有施加/刷新事件（成功）。到期时刻 = 该目标上施加/刷新之后的第一条 removedebuff，
/// 没有则 = 最后一次施加 + 45 000 ms。结算延迟 = 无歧义的 7406/7407 施放到其施加事件的中位数。
/// 歧义排除：同一目标 ±3 s 内还有别的 DoT 施放（7406/7407/3560）的施放不计。
/// </summary>
public static class DotGraceReading
{
    private const long AttributionWindowMs = 3_000;
    private static readonly uint[] DotCastIds = [AlignmentIds.CausticBiteCast, AlignmentIds.StormbiteCast, AlignmentIds.IronJawsCast];

    private readonly record struct GraceSample(long Raw, long? Landing, bool Success);

    private sealed record ParseIndex(
        Dictionary<(ulong Target, uint Guid), List<long>> Applies,
        Dictionary<(ulong Target, uint Guid), List<long>> Removals,
        List<AlignmentEvent> DotCasts);

    /// <summary>对 `parses` 出 DoT 宽限探针。</summary>
    public static DotGraceProbe Probe(IReadOnlyList<AlignmentParse> parses)
    {
        ArgumentNullException.ThrowIfNull(parses);
        var indexes = parses.Select(Index).ToArray();

        var latencies = new List<double>();
        foreach (var index in indexes)
            latencies.AddRange(Latencies(index));
        var latency = AlignmentStats.Median(latencies);

        var casts = 0;
        var excluded = 0;
        var samples = new List<GraceSample>();
        foreach (var index in indexes)
        {
            var (count, skipped, collected) = CollectSamples(index, latency);
            casts += count;
            excluded += skipped;
            samples.AddRange(collected);
        }

        var successes = samples.Count(sample => sample.Success);
        var inconsistent = samples.Count(sample => sample.Raw <= 0 && !sample.Success);
        var successRaw = samples.Where(sample => sample.Success && sample.Raw > 0).Select(sample => sample.Raw).ToArray();
        var failRaw = samples.Where(sample => !sample.Success && sample.Raw > 0).Select(sample => sample.Raw).ToArray();
        var successLanding = samples
            .Where(sample => sample.Success && sample.Landing is > 0)
            .Select(sample => (double)sample.Landing!.Value)
            .ToArray();
        var failLanding = samples
            .Where(sample => !sample.Success && sample.Landing is > 0)
            .Select(sample => (double)sample.Landing!.Value)
            .ToArray();

        return new DotGraceProbe(
            casts,
            excluded,
            samples.Count,
            successes,
            samples.Count - successes,
            inconsistent,
            latency,
            latencies.Count,
            successRaw.Length == 0 ? null : (double?)successRaw.Max(),
            failRaw.Length == 0 ? null : (double?)failRaw.Min(),
            successLanding.Length == 0 ? null : successLanding.Max(),
            failLanding.Length == 0 ? null : failLanding.Min(),
            successLanding,
            failLanding,
            samples.Where(sample => sample.Success && sample.Raw > 0).Select(sample => (double)sample.Raw).ToArray(),
            samples.Where(sample => !sample.Success && sample.Raw > 0).Select(sample => (double)sample.Raw).ToArray());
    }

    /// <summary>
    /// 把探针转成事实读数。判据只用施放时刻的 gap（施放 − 到期，不引入结算延迟模型）：
    /// 下界 = 到期之后仍刷新成功的最大 gap；上界 = 到期之后失败的最小 gap。
    /// 下界缺失 → 无法判定（没有任何到期后的成功观测）；下界 &gt; 设定 → 偏差；上界缺失 → 无法判定（只有下界，与设定相容）；
    /// 下界 ≤ 设定 &lt; 上界 → 对齐；设定 ≥ 上界 → 偏差。
    /// </summary>
    public static FactReading ToReading(DotGraceProbe probe, long configuredGraceMs)
    {
        ArgumentNullException.ThrowIfNull(probe);
        var lower = probe.RawLowerMs;
        var upper = probe.RawUpperMs;
        string verdict;
        double? deviation = null;
        if (lower is null)
        {
            verdict = "无法判定";
        }
        else if (lower.Value > configuredGraceMs)
        {
            verdict = "偏差";
            deviation = configuredGraceMs - lower.Value;
        }
        else if (upper is null)
        {
            verdict = "无法判定";
        }
        else
        {
            verdict = configuredGraceMs < upper.Value ? "对齐" : "偏差";
            deviation = configuredGraceMs - upper.Value;
        }

        return new FactReading(
            "dot-grace-1900",
            "DoT 宽限（伶牙俐齿 RefreshOnly 到期后仍可刷新的窗口；非官方，设定 1900 ms）",
            configuredGraceMs,
            "ms",
            probe.Samples,
            [
                AlignmentStats.Describe("到期后成功 施放−到期 ms", probe.SuccessRawGaps, null),
                AlignmentStats.Describe("到期后失败 施放−到期 ms", probe.FailureRawGaps, null),
            ],
            deviation,
            verdict,
            $"施放 {probe.Casts}，歧义排除 {probe.Excluded}，样本 {probe.Samples}（成功 {probe.Successes}，失败 {probe.Failures}）；" +
            $"到期后（施放−到期 &gt;0）成功 {probe.SuccessRawGaps.Count}、失败 {probe.FailureRawGaps.Count}；" +
            $"到期时仍活跃却失败 {probe.ActiveInconsistent}（不计入上界）；" +
            $"施放帧 下界 {AlignmentStats.Format(lower)} / 上界 {AlignmentStats.Format(upper)} ms；" +
            $"诊断（仅供参考，依赖结算延迟中位 {AlignmentStats.Format(probe.LatencyMs)} ms，样本 {probe.LatencySamples}）：" +
            $"结算帧成功 gap>0 {probe.SuccessLandingGaps.Count} 条、中位 {AlignmentStats.Format(AlignmentStats.Median(probe.SuccessLandingGaps))} ms，" +
            $"失败 gap>0 {probe.FailureLandingGaps.Count} 条。");
    }

    private static ParseIndex Index(AlignmentParse parse)
    {
        var applies = new Dictionary<(ulong Target, uint Guid), List<long>>();
        var removals = new Dictionary<(ulong Target, uint Guid), List<long>>();
        var dotCasts = new List<AlignmentEvent>();
        foreach (var item in parse.Events.OrderBy(e => e.Timestamp).ThenBy(e => e.Order))
        {
            if (item.Target is not { } target)
                continue;
            if (item.Type == "cast" && item.Source == parse.BardActorId && DotCastIds.Contains(item.Guid))
            {
                dotCasts.Add(item);
            }
            else if (AlignmentIds.IsDot(item.Guid) && item.Source == parse.BardActorId
                && (item.Type == "applydebuff" || item.Type == "refreshdebuff"))
            {
                Append(applies, (target, item.Guid), item.Timestamp, distinct: false);
            }
            else if (AlignmentIds.IsDot(item.Guid) && item.Type == "removedebuff")
            {
                Append(removals, (target, item.Guid), item.Timestamp, distinct: false);
            }
        }

        return new ParseIndex(applies, removals, dotCasts);
    }

    private static IEnumerable<double> Latencies(ParseIndex index)
    {
        for (var i = 0; i < index.DotCasts.Count; i++)
        {
            var cast = index.DotCasts[i];
            if (cast.Guid != AlignmentIds.CausticBiteCast && cast.Guid != AlignmentIds.StormbiteCast)
                continue;
            if (HasOtherDotCast(index.DotCasts, i))
                continue;
            var status = cast.Guid == AlignmentIds.CausticBiteCast ? AlignmentIds.CausticBiteDot : AlignmentIds.StormbiteDot;
            if (!index.Applies.TryGetValue((cast.Target!.Value, status), out var starts))
                continue;
            var landed = starts
                .Where(t => t > cast.Timestamp && t <= cast.Timestamp + AttributionWindowMs)
                .Cast<long?>()
                .FirstOrDefault();
            if (landed is { } moment)
                yield return moment - cast.Timestamp;
        }
    }

    private static (int Casts, int Excluded, List<GraceSample> Samples) CollectSamples(ParseIndex index, double? latency)
    {
        var casts = 0;
        var excluded = 0;
        var samples = new List<GraceSample>();
        for (var i = 0; i < index.DotCasts.Count; i++)
        {
            var cast = index.DotCasts[i];
            if (cast.Guid != AlignmentIds.IronJawsCast)
                continue;
            casts++;
            if (HasOtherDotCast(index.DotCasts, i))
            {
                excluded++;
                continue;
            }

            foreach (var status in new[] { AlignmentIds.CausticBiteDot, AlignmentIds.StormbiteDot })
            {
                var key = (cast.Target!.Value, status);
                if (!index.Applies.TryGetValue(key, out var starts))
                    continue;
                long? previous = null;
                foreach (var start in starts)
                {
                    if (start < cast.Timestamp)
                        previous = start;
                    else
                        break;
                }

                if (previous is not { } last)
                    continue;
                var expiry = last + AlignmentIds.DotDurationMs;
                if (index.Removals.TryGetValue(key, out var removed))
                {
                    foreach (var removal in removed)
                    {
                        if (removal > last)
                        {
                            expiry = removal;
                            break;
                        }
                    }
                }

                var success = starts.Any(t => t >= cast.Timestamp && t <= cast.Timestamp + AttributionWindowMs);
                var raw = cast.Timestamp - expiry;
                long? landing = latency is { } delay ? cast.Timestamp + (long)Math.Round(delay) - expiry : null;
                samples.Add(new GraceSample(raw, landing, success));
            }
        }

        return (casts, excluded, samples);
    }

    private static bool HasOtherDotCast(List<AlignmentEvent> casts, int index)
    {
        for (var j = 0; j < casts.Count; j++)
        {
            if (j == index)
                continue;
            if (casts[j].Target == casts[index].Target
                && Math.Abs(casts[j].Timestamp - casts[index].Timestamp) <= AttributionWindowMs)
            {
                return true;
            }
        }

        return false;
    }

    private static void Append(Dictionary<(ulong Target, uint Guid), List<long>> map, (ulong Target, uint Guid) key, long timestamp, bool distinct)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<long>();
            map[key] = list;
        }

        if (distinct && list.Count > 0 && list[^1] == timestamp)
            return;
        list.Add(timestamp);
    }
}
