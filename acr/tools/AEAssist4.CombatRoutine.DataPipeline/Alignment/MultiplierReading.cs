namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// 倍率读数：诗人造成的每次伤害事件（直伤与 DoT 分开）的 `multiplier` 字段，按身上同一时刻的增益集合分层。
/// 因子读数 = 其余增益相同的层内，因子开启组中位 ÷ 关闭组中位；层间按样本权重取加权中位。
/// 分层控制项：战斗连祷、义结金兰、强化药、其余歌与 buff（位序见 `Flags`）。
/// </summary>
public static class MultiplierReading
{
    /// <summary>位序：0 贤者 2217，1 猛者强击，2 光明神 2964，3 战斗连祷，4 义结金兰·攻击，5 强化药。</summary>
    private static readonly uint[] Flags =
    [
        AlignmentIds.MagesBallad,
        AlignmentIds.RagingStrikes,
        AlignmentIds.RadiantFinale,
        AlignmentIds.BattleLitany,
        AlignmentIds.Brotherhood,
        AlignmentIds.Potion,
    ];

    private const int MinSide = 5;
    private const double Tolerance = 0.01;

    private readonly record struct Sample(bool Dot, int Mask, double Multiplier);

    /// <summary>对 `parses` 求三个因子的分层探针。</summary>
    public static IReadOnlyList<MultiplierProbe> Probe(IReadOnlyList<AlignmentParse> parses)
    {
        ArgumentNullException.ThrowIfNull(parses);
        var samples = new List<Sample>();
        foreach (var parse in parses)
        {
            var timelines = Flags
                .Select(flag => BuffTimeline.Build(parse.Events, flag, parse.BardActorId, parse.EndTime))
                .ToArray();
            foreach (var item in parse.Events)
            {
                if (item.Type != "damage" || item.Source != parse.BardActorId || item.Multiplier is not { } multiplier)
                    continue;
                var mask = 0;
                for (var bit = 0; bit < timelines.Length; bit++)
                {
                    if (timelines[bit].ActiveAt(item.Timestamp))
                        mask |= 1 << bit;
                }

                samples.Add(new Sample(AlignmentIds.IsDot(item.Guid), mask, multiplier));
            }
        }

        return
        [
            Factor(samples, "2217", "贤者的叙事谣 2217 ×1.01", 0, 1.01),
            Factor(samples, "1000125", "猛者强击 ×1.15", 1, 1.15),
            Factor(samples, "2964", "光明神 2964（每层 +2%；层数不在 applybuff 里，只能报 开/关 比）", 2, null),
        ];
    }

    /// <summary>把探针转成事实读数。</summary>
    public static IReadOnlyList<FactReading> ToReadings(IReadOnlyList<MultiplierProbe> probes)
    {
        ArgumentNullException.ThrowIfNull(probes);
        var readings = new List<FactReading>(probes.Count);
        foreach (var probe in probes)
        {
            string verdict;
            if (probe.Expected is null || probe.Implied is null)
                verdict = "无法判定";
            else
                verdict = Math.Abs(probe.Implied.Value - probe.Expected.Value) <= Tolerance ? "对齐" : "偏差";

            double? deviation = probe.Implied - probe.Expected;
            readings.Add(new FactReading(
                "mult-" + probe.Id,
                "倍率因子：" + probe.Factor,
                probe.Expected,
                "×",
                probe.OnSamples + probe.OffSamples,
                [
                    new FactStat("开", probe.OnSamples, probe.OnMedian, null, null, null),
                    new FactStat("关", probe.OffSamples, probe.OffMedian, null, null, null),
                ],
                deviation,
                verdict,
                $"分层数 {probe.Strata}；层内加权中位比 {AlignmentStats.Format(probe.Implied)}；" +
                $"期望 {AlignmentStats.Format(probe.Expected)}；容差 ±{Tolerance}。"));
        }

        return readings;
    }

    private static MultiplierProbe Factor(IReadOnlyList<Sample> samples, string id, string name, int bit, double? expected)
    {
        var mask = 1 << bit;
        var ratios = new List<(double Ratio, int Weight)>();
        var onAll = new List<double>();
        var offAll = new List<double>();
        foreach (var stratum in samples.GroupBy(sample => (sample.Dot, sample.Mask & ~mask)))
        {
            var on = stratum.Where(sample => (sample.Mask & mask) != 0).Select(sample => sample.Multiplier).ToArray();
            var off = stratum.Where(sample => (sample.Mask & mask) == 0).Select(sample => sample.Multiplier).ToArray();
            if (on.Length < MinSide || off.Length < MinSide)
                continue;
            var ratio = AlignmentStats.Median(on)!.Value / AlignmentStats.Median(off)!.Value;
            ratios.Add((ratio, Math.Min(on.Length, off.Length)));
            onAll.AddRange(on);
            offAll.AddRange(off);
        }

        return new MultiplierProbe(
            id,
            name,
            expected,
            WeightedMedian(ratios),
            ratios.Count,
            onAll.Count,
            offAll.Count,
            AlignmentStats.Median(onAll),
            AlignmentStats.Median(offAll));
    }

    private static double? WeightedMedian(List<(double Ratio, int Weight)> items)
    {
        if (items.Count == 0)
            return null;
        var ordered = items.OrderBy(item => item.Ratio).ToArray();
        var total = ordered.Sum(item => (long)item.Weight);
        long running = 0;
        foreach (var item in ordered)
        {
            running += item.Weight;
            if (running * 2 >= total)
                return item.Ratio;
        }

        return ordered[^1].Ratio;
    }
}
