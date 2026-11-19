using AEAssist.ACR.BardAI.Decision;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 从一条基线轨迹里挑出要测的决策点与每个点的偏离候选。
///
/// <para>
/// 采样规则是确定性的：每类先按车道序号排序，再等距抽取 <c>maxPoints</c> 个（不取前 N 个——
/// 那只测开场）。偏离候选按 Gain 从高到低取前 <c>maxCandidates</c> 个不同于被选中的候选；
/// 并列时按目录序号、再按域内下标定序，保证任何一次运行挑中的都是同一批。
/// </para>
/// <para>
/// 只收 <c>[0, prefixMs)</c> 内的决策点；重放仍跑副本原长。
/// </para>
/// </summary>
internal static class DeviationSampling
{
    /// <summary>为一集生成待测偏离列表，按「偏离名次 → 类别 → 决策点」排序（预算截断时先保深度 0）。</summary>
    public static List<DeviationWorkItem> Plan(
        string set,
        int rank,
        IReadOnlyList<DecisionRecord> records,
        int maxPoints,
        int maxCandidates,
        long prefixMs)
    {
        ArgumentNullException.ThrowIfNull(records);

        var eligible = new Dictionary<string, List<DecisionRecord>>(StringComparer.Ordinal);
        foreach (var category in DeviationCategory.Order)
            eligible[category] = new List<DecisionRecord>();
        foreach (var record in records)
        {
            if (prefixMs > 0 && record.NowMs >= prefixMs)
                continue;
            var category = DeviationCategory.Classify(record);
            if (category is not null)
                eligible[category].Add(record);
        }

        var perCategory = new Dictionary<string, List<(DecisionRecord Point, List<GreedyCandidate> Deviations)>>(StringComparer.Ordinal);
        var maxDepth = 0;
        foreach (var category in DeviationCategory.Order)
        {
            var points = Evenly(eligible[category], maxPoints);
            var rows = new List<(DecisionRecord, List<GreedyCandidate>)>(points.Count);
            foreach (var point in points)
                rows.Add((point, Deviations(point, maxCandidates)));
            perCategory[category] = rows;
            foreach (var row in rows)
                maxDepth = Math.Max(maxDepth, row.Item2.Count);
        }

        var items = new List<DeviationWorkItem>();
        for (var depth = 0; depth < maxDepth; depth++)
        {
            foreach (var category in DeviationCategory.Order)
            {
                foreach (var (point, deviations) in perCategory[category])
                {
                    if (depth < deviations.Count)
                        items.Add(new DeviationWorkItem(set, rank, category, point, deviations[depth], depth));
                }
            }
        }

        return items;
    }

    /// <summary>等距抽取至多 <paramref name="max"/> 个点；不足时全取。</summary>
    private static List<DecisionRecord> Evenly(List<DecisionRecord> points, int max)
    {
        var count = Math.Min(Math.Max(max, 0), points.Count);
        var selected = new List<DecisionRecord>(count);
        for (var index = 0; index < count; index++)
        {
            // 用乘法而不是累加步长：整数运算没有累积误差，同一条轨迹永远挑同一批下标。
            var at = (int)((long)index * points.Count / count);
            selected.Add(points[at]);
        }

        return selected;
    }

    /// <summary>域里除被选中项之外、按 Gain 从高到低的前若干个候选。</summary>
    private static List<GreedyCandidate> Deviations(DecisionRecord record, int maxCandidates)
    {
        var ranked = new List<(int Index, GreedyCandidate Candidate)>(record.Candidates.Length);
        for (var index = 0; index < record.Candidates.Length; index++)
        {
            if (index == record.SelectedIndex)
                continue;
            ranked.Add((index, record.Candidates[index]));
        }

        ranked.Sort(static (left, right) =>
        {
            var byGain = right.Candidate.Gain.CompareTo(left.Candidate.Gain);
            if (byGain != 0)
                return byGain;
            var byOrdinal = left.Candidate.Ordinal.CompareTo(right.Candidate.Ordinal);
            return byOrdinal != 0 ? byOrdinal : left.Index.CompareTo(right.Index);
        });

        var count = Math.Min(Math.Max(maxCandidates, 0), ranked.Count);
        var deviations = new List<GreedyCandidate>(count);
        for (var index = 0; index < count; index++)
            deviations.Add(ranked[index].Candidate);
        return deviations;
    }
}
