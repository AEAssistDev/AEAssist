using System.Globalization;

namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>一组整数的分布摘要（最小/最大/均值/中位数与直方图）；直方图键为桶下界（与数值同单位的十进制字符串）。</summary>
/// <param name="Count">样本数。</param>
/// <param name="Min">最小值。</param>
/// <param name="Max">最大值。</param>
/// <param name="Mean">均值。</param>
/// <param name="Median">中位数（偶数个样本取中间两数均值）。</param>
/// <param name="Histogram">按桶宽分桶的计数（键为桶下界，升序插入）。</param>
public sealed record LearnedScenarioDistribution(
    int Count,
    long Min,
    long Max,
    double Mean,
    double Median,
    IReadOnlyDictionary<string, int> Histogram)
{
    /// <summary>对样本做摘要；<paramref name="binWidth"/> 为直方图桶宽（与样本同单位，必须为正）。</summary>
    public static LearnedScenarioDistribution Of(IReadOnlyList<long> values, long binWidth)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(binWidth);

        if (values.Count == 0)
            return new LearnedScenarioDistribution(0, 0, 0, 0, 0, new Dictionary<string, int>(StringComparer.Ordinal));

        var sorted = values.OrderBy(static value => value).ToArray();
        var sum = 0L;
        foreach (var value in sorted)
            sum += value;

        var middle = sorted.Length / 2;
        var median = sorted.Length % 2 == 1
            ? sorted[middle]
            : (sorted[middle - 1] + sorted[middle]) / 2.0;

        var bins = new SortedDictionary<long, int>();
        foreach (var value in sorted)
        {
            var lower = (long)Math.Floor((double)value / binWidth) * binWidth;
            bins.TryGetValue(lower, out var count);
            bins[lower] = count + 1;
        }

        var histogram = new Dictionary<string, int>(bins.Count, StringComparer.Ordinal);
        foreach (var (lower, count) in bins)
            histogram[lower.ToString(CultureInfo.InvariantCulture)] = count;

        return new LearnedScenarioDistribution(
            sorted.Length,
            sorted[0],
            sorted[^1],
            (double)sum / sorted.Length,
            median,
            histogram);
    }
}
