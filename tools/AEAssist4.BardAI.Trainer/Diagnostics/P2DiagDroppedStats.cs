namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>
/// Q4 计算：P2-d 聚合后重建词表（54→62），统计被丢样本（最优候选不在聚合词表内）的分桶与 max-regret 分布。
/// 丢弃规则与 <see cref="Policy.LearnedPolicySampleBuilder"/> 一致：标签 = Candidates[BestIndex]，不在词表内即丢。
/// </summary>
public static class P2DiagDroppedStats
{
    /// <summary>计算 Q4 读数。<paramref name="round1Keys"/> 为 round1-model.json 的 VocabularyKeys，用于核对重建词表。</summary>
    public static P2DiagDropSummary Compute(
        IReadOnlyList<LearnedLabelRow> aggRows,
        Policy.LearnedPolicyCandidateVocabulary baseVocab,
        Policy.LearnedPolicyCandidateVocabulary aggVocab,
        IReadOnlyList<string> round1Keys)
    {
        ArgumentNullException.ThrowIfNull(aggRows);
        var baseKeys = baseVocab.Keys.ToHashSet(StringComparer.Ordinal);
        var added = aggVocab.Keys.Where(key => !baseKeys.Contains(key)).ToList();

        var dropped = new List<LearnedLabelRow>();
        var kept = new List<LearnedLabelRow>();
        foreach (var row in aggRows)
        {
            if (aggVocab.TryIndexOf(row.Candidates[row.BestIndex], out _))
                kept.Add(row);
            else
                dropped.Add(row);
        }

        var droppedRegret = dropped.Select(MaxRegret).ToList();
        var keptRegret = kept.Select(MaxRegret).ToList();
        var bySet = dropped
            .GroupBy(r => r.Sample.Set, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new P2DiagBucket(g.Key, g.Count(), P2DiagStats.Percentile(g.Select(MaxRegret), 0.5)))
            .ToList();
        var byLabel = dropped
            .GroupBy(r => P2DiagLabelStats.Label(r.Candidates[r.BestIndex]), StringComparer.Ordinal)
            .Select(g => new P2DiagBucket(g.Key, g.Count(), P2DiagStats.Percentile(g.Select(MaxRegret), 0.5)))
            .OrderByDescending(b => b.Count)
            .ThenBy(b => b.Label, StringComparer.Ordinal)
            .ToList();

        return new P2DiagDropSummary(
            baseVocab.Count,
            aggVocab.Count,
            added,
            aggRows.Count,
            dropped.Count,
            bySet,
            byLabel,
            P2DiagStats.Percentile(droppedRegret, 0.5),
            P2DiagStats.Percentile(droppedRegret, 0.9),
            P2DiagStats.Mean(droppedRegret),
            P2DiagStats.Percentile(keptRegret, 0.5),
            P2DiagStats.Percentile(keptRegret, 0.9),
            P2DiagStats.Mean(keptRegret),
            aggVocab.Keys.SequenceEqual(round1Keys, StringComparer.Ordinal));
    }

    /// <summary>行的 max(regret)（即 P2-c 权重在下限前的取值；空向量为 0）。</summary>
    public static double MaxRegret(LearnedLabelRow row) =>
        row.Regret.Length == 0 ? 0d : row.Regret.Max();
}
