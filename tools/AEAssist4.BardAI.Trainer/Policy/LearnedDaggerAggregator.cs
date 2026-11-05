namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-d 聚合：把 P2-b 原标签（Kept）与本轮新标签（Kept）按集拼接成训练集。权重不在这里改（沿用 <see cref="LearnedPolicySampleBuilder"/> 的 regret 权重，对新旧行一视同仁，不做时间加权）。
/// 来源集必须是训练集（reference / reference-101）；reference-102 作为留出集，传入即抛错。
/// </summary>
public static class LearnedDaggerAggregator
{
    /// <summary>拼接来源。每个来源给出集名与该集的 Kept 行；返回的行顺序 = 来源顺序，行内顺序保持。</summary>
    public static IReadOnlyList<LearnedLabelRow> Aggregate(IEnumerable<(string Set, IReadOnlyList<LearnedLabelRow> KeptRows)> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var result = new List<LearnedLabelRow>();
        foreach (var (set, keptRows) in sources)
        {
            if (set == LearnedPolicyConstants.HeldOutSet)
                throw new ArgumentException($"held-out set '{set}' must not enter the DAgger training aggregation.", nameof(sources));
            if (!LearnedPolicyConstants.TrainSets.Contains(set))
                throw new ArgumentException($"set '{set}' is not a training set (expected one of {string.Join(',', LearnedPolicyConstants.TrainSets)}).", nameof(sources));
            foreach (var row in keptRows)
            {
                if (row.Sample.Set != set)
                    throw new InvalidDataException($"row from set '{row.Sample.Set}' found under source '{set}'.");
                result.Add(row);
            }
        }

        return result;
    }
}
