namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 括号判定（计划 §5 第 5 步）：对每个候选的 M 个续跑结果，分别按遗留资源 0 与 1× 估值，
/// 取均值后比较两种估值下的候选排序（均值降序，平手取靠前下标）；排序完全一致才保留标签。
/// 1× 估值：遗留 = (SV/100 + Repertoire/5) × 该续跑的平均每 GCD 伤害（<see cref="LearnedLabelConstants.LeftoverUnitRule"/>）。
/// </summary>
public static class LearnedLabelBracketJudge
{
    /// <summary>
    /// <paramref name="outcomes"/>[c][m]：候选 c 在种子 m 上的续跑结果；<paramref name="gcdCount"/> 为续跑覆盖的 GCD 数（≥ 1）。
    /// </summary>
    public static LearnedLabelBracketResult Evaluate(LearnedLabelRolloutOutcome[][] outcomes, double gcdCount)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        if (outcomes.Length == 0)
            throw new ArgumentException("the matrix must contain at least the reference candidate", nameof(outcomes));
        if (gcdCount < 1d)
            throw new ArgumentOutOfRangeException(nameof(gcdCount), gcdCount, "gcdCount must be at least 1");

        var value0 = new double[outcomes.Length];
        var value1 = new double[outcomes.Length];
        for (var candidate = 0; candidate < outcomes.Length; candidate++)
        {
            var seeds = outcomes[candidate];
            var sum0 = 0d;
            var sum1 = 0d;
            foreach (var outcome in seeds)
            {
                // 1× 估值：遗留资源按"一个资源单位 = 一个平均 GCD"折算成伤害。
                var unit = outcome.Damage / gcdCount;
                var leftoverUnits = outcome.SoulVoice / LearnedLabelConstants.SoulVoiceCap
                                    + outcome.Repertoire / LearnedLabelConstants.RepertoireCap;
                sum0 += outcome.Damage;
                sum1 += outcome.Damage + leftoverUnits * unit;
            }

            value0[candidate] = sum0 / seeds.Length;
            value1[candidate] = sum1 / seeds.Length;
        }

        var status = Ranking(value0).SequenceEqual(Ranking(value1))
            ? LearnedLabelBracketStatus.Kept
            : LearnedLabelBracketStatus.BracketDisagree;
        return new LearnedLabelBracketResult(status, value0, value1);
    }

    // 候选下标按均值降序排列；平手取靠前下标（参考优先）。
    private static int[] Ranking(double[] means) =>
        Enumerable.Range(0, means.Length).OrderByDescending(index => means[index]).ThenBy(index => index).ToArray();
}
