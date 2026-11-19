namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// GCD 间隔读数：诗人自己相邻两次 GCD 施放（`cast`，动作 id 取自参考集 kind=gcd）的间隔；间隔超过 6 s 视为战斗暂停不计。
/// 按起点时刻军神（2218）与 Army's Muse（1001932）是否活跃分四组。无歌组中位数对 2500 ms 的偏差是主读数；
/// 歌窗组中位偏离 2500 ±25 ms 也判偏差（军神加速主张）。
/// </summary>
public static class GcdIntervalReading
{
    private const long MaxGapMs = 6_000;
    private const double ToleranceMs = 25;
    private const string NoSong = "none";
    private const string PaeonOnly = "paeon-only";
    private const string MuseOnly = "muse-only";
    private const string PaeonAndMuse = "paeon+muse";

    /// <summary>读数：`parses` 为 60 条参考 parse；`gcdIds` 为参考集里 kind=gcd 的动作 id 并集。</summary>
    public static FactReading Read(IReadOnlyList<AlignmentParse> parses, ISet<uint> gcdIds)
    {
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(gcdIds);
        var buckets = new Dictionary<string, List<double>>(StringComparer.Ordinal)
        {
            [NoSong] = new List<double>(),
            [PaeonOnly] = new List<double>(),
            [MuseOnly] = new List<double>(),
            [PaeonAndMuse] = new List<double>(),
        };

        foreach (var parse in parses)
        {
            var casts = parse.Events
                .Where(item => item.Type == "cast" && item.Source == parse.BardActorId && gcdIds.Contains(item.Guid))
                .OrderBy(item => item.Timestamp)
                .ThenBy(item => item.Order)
                .ToArray();
            var paeon = BuffTimeline.Build(parse.Events, AlignmentIds.ArmysPaeon, parse.BardActorId, parse.EndTime);
            var muse = BuffTimeline.Build(parse.Events, AlignmentIds.Muse, parse.BardActorId, parse.EndTime);
            for (var index = 0; index + 1 < casts.Length; index++)
            {
                var from = casts[index].Timestamp;
                var gap = casts[index + 1].Timestamp - from;
                if (gap <= 0 || gap > MaxGapMs)
                    continue;
                var key = (paeon.ActiveAt(from), muse.ActiveAt(from)) switch
                {
                    (false, false) => NoSong,
                    (true, false) => PaeonOnly,
                    (false, true) => MuseOnly,
                    _ => PaeonAndMuse,
                };
                buckets[key].Add(gap);
            }
        }

        var nominal = AlignmentIds.GcdNominalMs;
        var stats = new List<FactStat>();
        foreach (var key in new[] { NoSong, PaeonOnly, MuseOnly, PaeonAndMuse })
        {
            stats.Add(AlignmentStats.Describe(key, buckets[key], AlignmentStats.Share(buckets[key], nominal, 50)));
        }

        var noSong = buckets[NoSong];
        var noSongMedian = AlignmentStats.Median(noSong);
        var windowDeviates = false;
        foreach (var key in new[] { PaeonOnly, MuseOnly, PaeonAndMuse })
        {
            var median = AlignmentStats.Median(buckets[key]);
            if (buckets[key].Count >= AlignmentIds.MinSamples && median is { } value
                && Math.Abs(value - nominal) > ToleranceMs)
            {
                windowDeviates = true;
            }
        }

        string verdict;
        if (noSong.Count < AlignmentIds.MinSamples || noSongMedian is null)
            verdict = "无法判定";
        else if (Math.Abs(noSongMedian.Value - nominal) > ToleranceMs || windowDeviates)
            verdict = "偏差";
        else
            verdict = "对齐";

        double? deviation = noSongMedian is { } center ? center - nominal : null;
        var total = buckets.Values.Sum(list => list.Count);
        return new FactReading(
            "gcd-interval",
            "诗人相邻 GCD 施放间隔（brief §1.1 固定 2500 ms；§1.3 称军神唱中每层诗心 −4% 复唱）",
            nominal,
            "ms",
            total,
            stats,
            deviation,
            verdict,
            $"parses={parses.Count}；间隔 ≤{MaxGapMs} ms 计入；分组按起点时刻军神 2218 / Army's Muse 1001932 是否活跃；" +
            $"无歌组中位偏差 {AlignmentStats.Format(deviation)} ms，容差 ±{ToleranceMs} ms。");
    }
}
