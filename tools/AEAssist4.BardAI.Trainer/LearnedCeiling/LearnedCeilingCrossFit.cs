namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P0.5 天花板的交叉拟合（held-out）regret：种子分两半 A/B，在一半上选最佳候选、在另一半上计它相对参考的增益，再两半对调取平均。
/// 选择与评估用的种子不重叠，因此消除"取 max 把噪声当增益"的向上偏置；代价是每半只用 M/2 个种子，结果偏保守。
/// 结果可能为负（选择噪声反向选中了差候选），负值不截断，原样计入总和。
/// </summary>
public static class LearnedCeilingCrossFit
{
    /// <summary>
    /// <paramref name="valuesByCandidate"/>[c][m]：候选 c 在种子 m 上的价值，第 0 行是参考。
    /// 种子数必须为偶数且 ≥ 2。返回两半交叉拟合的平均增益。
    /// </summary>
    public static double HoldoutRegret(IReadOnlyList<double[]> valuesByCandidate)
    {
        ArgumentNullException.ThrowIfNull(valuesByCandidate);
        if (valuesByCandidate.Count == 0)
            throw new ArgumentException("the matrix must contain at least the reference candidate", nameof(valuesByCandidate));
        var seeds = valuesByCandidate[0].Length;
        if (seeds < 2 || seeds % 2 != 0)
            throw new ArgumentException("cross-fit needs an even seed count of at least 2", nameof(valuesByCandidate));

        var half = seeds / 2;
        var firstHalf = Enumerable.Range(0, half).ToArray();
        var secondHalf = Enumerable.Range(half, half).ToArray();

        // 在 A 上选、在 B 上评；再在 B 上选、在 A 上评；平均。
        var gainOnB = EvaluationGain(valuesByCandidate, firstHalf, secondHalf);
        var gainOnA = EvaluationGain(valuesByCandidate, secondHalf, firstHalf);
        return (gainOnB + gainOnA) / 2d;
    }

    // 在 selectSeeds 上均值最大的候选（平手取靠前、参考优先），在 evalSeeds 上相对参考的均值差。
    private static double EvaluationGain(
        IReadOnlyList<double[]> valuesByCandidate,
        IReadOnlyList<int> selectSeeds,
        IReadOnlyList<int> evalSeeds)
    {
        var best = 0;
        var bestSelectMean = MeanOver(valuesByCandidate[0], selectSeeds);
        for (var candidate = 1; candidate < valuesByCandidate.Count; candidate++)
        {
            var mean = MeanOver(valuesByCandidate[candidate], selectSeeds);
            if (mean > bestSelectMean)
            {
                best = candidate;
                bestSelectMean = mean;
            }
        }

        return MeanOver(valuesByCandidate[best], evalSeeds) - MeanOver(valuesByCandidate[0], evalSeeds);
    }

    private static double MeanOver(double[] values, IReadOnlyList<int> seeds)
    {
        var sum = 0d;
        foreach (var seed in seeds)
            sum += values[seed];
        return sum / seeds.Count;
    }
}
