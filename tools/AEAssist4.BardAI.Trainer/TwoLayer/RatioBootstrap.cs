namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>逐副本比值的分布摘要：中位数 + 固定种子 bootstrap 给出的单侧 95% 区间。</summary>
internal static class RatioBootstrap
{
    /// <summary>摘要一组比值；空输入返回 NaN 字段，不补 0。</summary>
    public static RatioSummary Summarize(IReadOnlyList<double> values, ulong seed, int resamples)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            return new RatioSummary(0, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
        if (resamples <= 0)
            throw new ArgumentOutOfRangeException(nameof(resamples));

        var sorted = values.OrderBy(static value => value).ToArray();
        var median = Median(sorted);
        var mean = sorted.Average();

        var rng = new DeterministicRandom(seed);
        var medians = new double[resamples];
        var sample = new double[values.Count];
        for (var r = 0; r < resamples; r++)
        {
            for (var i = 0; i < sample.Length; i++)
                sample[i] = values[rng.Next(values.Count)];
            Array.Sort(sample);
            medians[r] = Median(sample);
        }

        Array.Sort(medians);
        var lower = medians[(int)Math.Floor(0.05 * (resamples - 1))];
        var upper = medians[(int)Math.Ceiling(0.95 * (resamples - 1))];
        var below = values.Count(static value => value < 1.0) / (double)values.Count;
        return new RatioSummary(values.Count, sorted[0], sorted[^1], median, mean, lower, upper, below);
    }

    private static double Median(double[] sorted)
    {
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
