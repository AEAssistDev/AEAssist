namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从参考序列里读这一场该用的 GCD 复唱：取 GCD 间隔的中位数（有开花有停顿，单副本重放只能取中位）。
/// 消费者是全部离线重放，与决策点数据集无关。
/// </summary>
internal static class ReferenceCadence
{
    // 取样区间 [1500, 3500]ms（与 `FidelityFightRunner.MedianGcd` 同一口径）；超过上限的是停顿。
    private const long MinGcdIntervalMs = 1_500;

    private const long MaxGcdIntervalMs = 3_500;

    // 样本少于这个数就不下结论（返回 null，调用方退回世界的默认复唱）。
    private const int MinGcdIntervalSamples = 10;

    /// <summary>日志 GCD 间隔的中位数（毫秒）；只在 [1500, 3500] 取样，少于 10 个样本返回 null。</summary>
    internal static long? MedianGcd(IReadOnlyList<FflogsReferenceSequence.ActionRow> actions)
    {
        var previous = long.MinValue;
        var intervals = new List<long>();
        foreach (var row in actions)
        {
            if (!string.Equals(row.Kind, "gcd", StringComparison.Ordinal))
                continue;
            if (previous != long.MinValue)
            {
                var interval = row.T - previous;
                if (interval is >= MinGcdIntervalMs and <= MaxGcdIntervalMs)
                    intervals.Add(interval);
            }

            previous = row.T;
        }

        if (intervals.Count < MinGcdIntervalSamples)
            return null;
        intervals.Sort();
        var middle = intervals.Count / 2;
        return intervals.Count % 2 == 1
            ? intervals[middle]
            : (intervals[middle - 1] + intervals[middle]) / 2;
    }
}
