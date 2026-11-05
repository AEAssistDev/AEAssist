namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的统计小工具：均值与最近秩分位数（nearest-rank）。
/// 分位数不做插值：q 取 0.5 时返回排序后第 ceil(0.5·n) 个值（偶数个样本时取下中位数）。
/// </summary>
public static class LearnedCeilingStatistics
{
    /// <summary>算术均值；空序列返回 0。</summary>
    public static double Mean(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            return 0d;
        var sum = 0d;
        foreach (var value in values)
            sum += value;
        return sum / values.Count;
    }

    /// <summary>最近秩分位数：<paramref name="q"/> ∈ (0, 1]，返回排序后第 ceil(q·n) 个值；空序列返回 0。</summary>
    public static double Quantile(IReadOnlyList<double> values, double q)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(q);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(q, 1d);
        if (values.Count == 0)
            return 0d;
        var sorted = values.OrderBy(value => value).ToArray();
        var rank = (int)Math.Ceiling(q * sorted.Length);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Length - 1)];
    }
}
