namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 从参考序列里读"A 这一场该用多长的 GCD 复唱"。
///
/// 世界只有一份固定复唱，而参考序列里每一拍的间隔并不相同（有开花、有停顿），所以单副本重放
/// 取间隔的中位数当世界复唱。这条口径原本长在 `DecisionDatasetRunner` 里，但它的消费者是
/// 全部离线重放（Pi0 / P2 / 贪心 / 两层），与决策点数据集无关，故搬到这里。
/// </summary>
internal static class ReferenceCadence
{
    /// <summary>GCD 复唱中位数的接受区间（与 `FidelityFightRunner.MedianGcd` 同一口径）。</summary>
    private const long MinGcdIntervalMs = 1_500;

    /// <summary>同上，上限：超过这个间隔的是停顿，不是复唱。</summary>
    private const long MaxGcdIntervalMs = 3_500;

    /// <summary>样本少于这个数就不下结论（返回 null，调用方退回世界的默认复唱）。</summary>
    private const int MinGcdIntervalSamples = 10;

    /// <summary>
    /// 日志 GCD 间隔的中位数（毫秒），只在 [1 500, 3 500] 里取样、少于 10 个样本返回 null。
    /// 与 `FidelityFightRunner.MedianGcd` 同一口径：世界只有一份固定复唱，中位数是最不坏的近似。
    /// </summary>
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
