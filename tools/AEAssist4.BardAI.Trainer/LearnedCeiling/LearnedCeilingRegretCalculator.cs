namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的 regret 纯计算：输入"候选 × 种子"的价值矩阵（第 0 行是参考），输出 max_候选 均值 − 参考均值。
/// 选择用的是候选在全部种子上的均值（策略事先不知道种子），不是每种子取 max（那会把噪声当成可学的增益）。
/// 无 IO、无世界，可以手算验证。
/// </summary>
public static class LearnedCeilingRegretCalculator
{
    /// <summary>
    /// <paramref name="valuesByCandidate"/>[c][m]：候选 c 在种子 m 上的价值；第 0 行必须是参考。
    /// 所有候选的种子数必须相同。
    /// </summary>
    public static LearnedCeilingRegret Compute(IReadOnlyList<IReadOnlyList<double>> valuesByCandidate)
    {
        ArgumentNullException.ThrowIfNull(valuesByCandidate);
        if (valuesByCandidate.Count == 0)
            throw new ArgumentException("the matrix must contain at least the reference candidate", nameof(valuesByCandidate));

        var seeds = valuesByCandidate[0].Count;
        if (seeds == 0)
            throw new ArgumentException("every candidate needs at least one seed", nameof(valuesByCandidate));
        foreach (var row in valuesByCandidate)
        {
            if (row.Count != seeds)
                throw new ArgumentException("every candidate must be evaluated on the same seed count", nameof(valuesByCandidate));
        }

        var means = new double[valuesByCandidate.Count];
        for (var candidate = 0; candidate < means.Length; candidate++)
            means[candidate] = LearnedCeilingStatistics.Mean(valuesByCandidate[candidate]);

        // 平手取靠前：参考排第 0，所以"与参考一样好"的候选不会被当成增益。
        var best = 0;
        for (var candidate = 1; candidate < means.Length; candidate++)
        {
            if (means[candidate] > means[best])
                best = candidate;
        }

        var reference = means[0];
        var regret = means[best] - reference;
        var standardError = 0d;
        if (best != 0 && seeds > 1)
        {
            // 配对差：同一种子上 最佳 − 参考，样本方差（除以 M−1），标准误 = sqrt(方差 / M)。
            var differences = new double[seeds];
            for (var seed = 0; seed < seeds; seed++)
                differences[seed] = valuesByCandidate[best][seed] - valuesByCandidate[0][seed];
            var meanDifference = LearnedCeilingStatistics.Mean(differences);
            var sumSquares = 0d;
            foreach (var difference in differences)
                sumSquares += (difference - meanDifference) * (difference - meanDifference);
            standardError = Math.Sqrt(sumSquares / (seeds - 1) / seeds);
        }

        return new LearnedCeilingRegret(reference, means[best], best, regret, standardError);
    }
}
