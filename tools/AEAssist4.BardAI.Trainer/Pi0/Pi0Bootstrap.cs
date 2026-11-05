using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// 逐副本比值的分布摘要：中位数 + bootstrap（有放回重采样副本，<see cref="Pi0Constants.BootstrapResamples"/> 次，
/// 固定种子）对中位数的 5% / 95% 分位。样本少（≈20 副本）时只给分布与 bootstrap 区间，不给参数化假设。
/// </summary>
public static class Pi0Bootstrap
{
    /// <summary>摘要一组比值；空输入返回 NaN 字段（由报告显式标注，不补 0）。</summary>
    public static Pi0RatioSummary Summarize(IReadOnlyList<double> values, ulong seed, int resamples)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            return new Pi0RatioSummary(0, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
        if (resamples <= 0)
            throw new ArgumentOutOfRangeException(nameof(resamples));

        var sorted = values.OrderBy(static value => value).ToArray();
        var median = Median(sorted);
        var mean = sorted.Average();

        var rng = new LearnedScenarioRandom(seed);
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
        return new Pi0RatioSummary(values.Count, sorted[0], sorted[^1], median, mean, lower, upper, below);
    }

    private static double Median(double[] sorted)
    {
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
