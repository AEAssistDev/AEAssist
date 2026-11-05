namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 标签的 regret 向量：每个候选的种子均值减去参考（第 0 行）的种子均值。参考位恒为 0；最佳候选位即 regret 最大值。
/// 纯函数，无 IO；最佳下标与 regret 标量由 <see cref="LearnedCeilingRegretCalculator"/> 给出，这里只补向量。
/// </summary>
public static class LearnedLabelRegretVector
{
    /// <summary><paramref name="valuesByCandidate"/>[c][m]：第 0 行是参考；返回长度 = 候选数的 regret 向量。</summary>
    public static double[] Of(IReadOnlyList<IReadOnlyList<double>> valuesByCandidate)
    {
        ArgumentNullException.ThrowIfNull(valuesByCandidate);
        if (valuesByCandidate.Count == 0)
            throw new ArgumentException("the matrix must contain at least the reference candidate", nameof(valuesByCandidate));

        var reference = LearnedCeilingStatistics.Mean(valuesByCandidate[0]);
        var vector = new double[valuesByCandidate.Count];
        for (var candidate = 0; candidate < vector.Length; candidate++)
            vector[candidate] = LearnedCeilingStatistics.Mean(valuesByCandidate[candidate]) - reference;
        return vector;
    }
}
