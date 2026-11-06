namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// 把标签行转成策略样本：特征直接取标签行已存的 55 维（与 <see cref="Learned.LearnedFeatureVector"/> 同源），
/// 候选映射到全局词表下标（词表外的候选略去），标签 = BestIndex 候选的词表下标，权重 = max(regret 最大值, floor)。
/// </summary>
public static class LearnedPolicySampleBuilder
{
    /// <summary>构建一个集的样本。标签不在词表内的行计入 <see cref="LearnedPolicySampleBatch.DroppedLabelOutOfVocab"/>。
    /// <paramref name="mode"/> 缺省为 <see cref="WeightMode.MaxRegretFloor1"/>（既有调用点不变）；<see cref="WeightMode.Uniform1"/> 时权重恒为 1。</summary>
    public static LearnedPolicySampleBatch Build(
        string set,
        IEnumerable<LearnedLabelRow> rows,
        LearnedPolicyCandidateVocabulary vocabulary,
        double weightFloor,
        WeightMode mode = WeightMode.MaxRegretFloor1)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(vocabulary);
        var samples = new List<LearnedPolicySample>();
        var rowCount = 0;
        var dropped = 0;
        foreach (var row in rows)
        {
            rowCount++;
            var features = row.Sample.Features;
            if (features.Length != Learned.LearnedFeatureVector.FeatureCount)
                throw new InvalidDataException($"label row feature length {features.Length} != {Learned.LearnedFeatureVector.FeatureCount}");
            if (row.BestIndex < 0 || row.BestIndex >= row.Candidates.Count)
                throw new InvalidDataException($"label row best index {row.BestIndex} out of range (candidates {row.Candidates.Count})");

            if (!vocabulary.TryIndexOf(row.Candidates[row.BestIndex], out var label))
            {
                dropped++;
                continue;
            }

            var candidates = new List<int>();
            foreach (var candidate in row.Candidates)
            {
                if (vocabulary.TryIndexOf(candidate, out var index) && !candidates.Contains(index))
                    candidates.Add(index);
            }

            var maxRegret = row.Regret.Length == 0 ? 0d : row.Regret.Max();
            // 对照模式 Uniform1：权重恒为 1；默认模式：max(regret 最大值, floor)。
            var weight = mode == WeightMode.Uniform1 ? 1d : Math.Max(maxRegret, weightFloor);
            var hasUnread = false;
            for (var i = LearnedPolicyConstants.UnreadFirstIndex; i <= LearnedPolicyConstants.UnreadLastIndex; i++)
            {
                if (features[i] > 0.5f)
                {
                    hasUnread = true;
                    break;
                }
            }

            samples.Add(new LearnedPolicySample(
                row.Sample.Set,
                row.Sample.Rank,
                row.Sample.RowIndex,
                features,
                candidates.ToArray(),
                label,
                weight,
                hasUnread));
        }

        return new LearnedPolicySampleBatch(set, rowCount, samples, dropped);
    }
}
