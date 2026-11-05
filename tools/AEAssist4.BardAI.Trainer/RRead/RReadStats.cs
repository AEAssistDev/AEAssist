using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>R 读数的分布统计：样本数、缺失数、中位数与四分位（线性插值）。</summary>
public static class RReadStats
{
    /// <summary>对一组可空样本求分布；null 计入缺失数，不参与分位。</summary>
    public static RReadMetricSummary Summarize(string name, string unit, IReadOnlyList<double?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var present = new List<double>(values.Count);
        var missing = 0;
        for (var index = 0; index < values.Count; index++)
        {
            if (values[index] is { } value && double.IsFinite(value))
                present.Add(value);
            else
                missing++;
        }

        present.Sort();
        if (present.Count == 0)
        {
            return new RReadMetricSummary { Name = name, Unit = unit, N = 0, Missing = missing };
        }

        return new RReadMetricSummary
        {
            Name = name,
            Unit = unit,
            N = present.Count,
            Missing = missing,
            Min = present[0],
            P25 = Quantile(present, 0.25),
            Median = Quantile(present, 0.5),
            P75 = Quantile(present, 0.75),
            Max = present[^1],
        };
    }

    /// <summary>线性插值分位数；输入须已升序且非空，<paramref name="p"/> ∈ [0, 1]。</summary>
    public static double Quantile(IReadOnlyList<double> sorted, double p)
    {
        ArgumentNullException.ThrowIfNull(sorted);
        if (sorted.Count == 0)
            throw new ArgumentException("quantile of an empty sample is undefined", nameof(sorted));
        if (p is < 0d or > 1d)
            throw new ArgumentOutOfRangeException(nameof(p), p.ToString(CultureInfo.InvariantCulture));
        if (sorted.Count == 1)
            return sorted[0];
        var position = p * (sorted.Count - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(lower + 1, sorted.Count - 1);
        var fraction = position - lower;
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * fraction);
    }
}
