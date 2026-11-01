namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **场景集合的加权结果**：同一道题在若干条独立世界线上各求一次最优，再按权重合并。
///
/// <para>
/// 它替代的是 `floor(n·p)` 那条单轨迹：那条轨迹给的是"14 次 80% 恰好 11 次"，
/// 而真期望是 11.2。线性收益下两者恰好一致，所以这个偏差在任何一次单点读数上都看不见；
/// 但资源上限、阈值档位、连击长度这些非线性处，一条确定轨迹冒充期望会给出**系统性**的偏差。
/// </para>
/// <para>
/// **权重之和必须是 1**，且这一点要靠构造保证而不是靠事后四舍五入：
/// 前 <c>n-1</c> 条各取 <c>1/n</c>，最后一条取**余量** <c>1 − (n−1)/n</c>。
/// 均分 + 逐项累加会在浮点上差几个 ulp，而"概率和为 1"一旦不成立，
/// 后面所有加权平均都不再是平均。
/// </para>
/// </summary>
public sealed class PlanScenarioEnsembleResult
{
    internal PlanScenarioEnsembleResult(
        IReadOnlyList<PlanScenarioOutcome> scenarios,
        float weightSum,
        int scoredCount,
        float meanScore,
        float variance,
        bool allProven)
    {
        Scenarios = scenarios;
        WeightSum = weightSum;
        ScoredCount = scoredCount;
        MeanScore = meanScore;
        Variance = variance;
        AllProven = allProven;
    }

    /// <summary>每条世界线的结果，按传入顺序。</summary>
    public IReadOnlyList<PlanScenarioOutcome> Scenarios { get; }

    /// <summary>权重之和。**必须是 1**（容差 1e-6 之内）。</summary>
    public float WeightSum { get; }

    /// <summary>分数读得出来的世界线条数。</summary>
    public int ScoredCount { get; }

    /// <summary>加权平均分。**没有可读分时是 <see cref="float.NaN"/>**，不是 0。</summary>
    public float MeanScore { get; }

    /// <summary>样本方差；可读分少于两条时是 <see cref="float.NaN"/>。</summary>
    public float Variance { get; }

    /// <summary>是否每一条都拿到了"已被证明最优"的方案。</summary>
    public bool AllProven { get; }

    /// <summary>诊断串（英文，符合 AEAS0001）。</summary>
    public override string ToString() =>
        $"scenarios={Scenarios.Count} scored={ScoredCount} weightSum={WeightSum:R} mean={MeanScore:R} variance={Variance:R} proven={AllProven}";
}

/// <summary>一条世界线上的结果：它的 seed、权重与那份方案。</summary>
/// <param name="Seed">这条世界线的种子。</param>
/// <param name="Weight">它在加权平均里的权重。</param>
/// <param name="Plan">这条世界线上的求解结果。</param>
public readonly record struct PlanScenarioOutcome(ulong Seed, float Weight, PlanResult Plan)
{
    /// <summary>这条世界线的分数是否有意义（可行且读得出分）。</summary>
    public bool HasScore =>
        Plan.Status == PlanResultStatus.Feasible && Plan.Reward.HasScore;
}

/// <summary>
/// **场景集合采样**：把 <see cref="PlanOracle.Solve"/> 在多条独立世界线上各跑一次，再合并。
///
/// <para>
/// 为什么必须多跑几次，而不是在搜索里对每个机会节点加权：一次搜索只能走完整条轨迹，
/// 而"动作 → 世界裁决 → 再决策"是一条链；在链的每一环都分叉，等于把搜索树换成
/// 一棵带期望回传的树——那是 MDP 求解，不是本轮的增量。**采样 N 条世界线再平均**
/// 只需要 <see cref="IPlanRandomSource"/> 这一个接缝，且它的误差会随 N 收敛、
/// 可以如实报方差。这是计划 §8 第 3 条允许的第二条路（"独立场景采样"）。
/// </para>
/// <para>
/// <b>它算出来的是"这 N 条世界线的平均"，不是期望。</b>区别在于 N：单条样本方差极大时，
/// 平均值只是个估计，而 <see cref="PlanScenarioEnsembleResult.Variance"/> 就是它的误差读数。
/// 声称"这就是 V*"需要 N→∞ 的论证，本类型不做那个声称。
/// </para>
/// <para>
/// <b>种子必须由调用方给。</b>这里不生成随机种子——一个内部 `new Random()` 会让
/// 同一份输入换一次运行就换一批世界线，于是"这次比上次好"变成不可复现的噪声。
/// </para>
/// </summary>
public static class PlanScenarioEnsemble
{
    /// <summary>在给定的每条世界线上各求一次最优，并按权重合并。</summary>
    /// <param name="kernel">机制内核（必须纯：同一输入必须同一输出）。</param>
    /// <param name="start">起点状态。</param>
    /// <param name="horizonMs">视界终点（绝对时刻）。</param>
    /// <param name="limits">搜索上限。</param>
    /// <param name="candidateBuffer">候选缓冲；每条世界线都要一份可写的。</param>
    /// <param name="seeds">世界线种子；至少一条。</param>
    public static PlanScenarioEnsembleResult Run(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        IReadOnlyList<ulong> seeds)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(seeds);
        if (seeds.Count == 0)
            throw new ArgumentException("At least one scenario seed is required.", nameof(seeds));
        if (candidateBuffer.Length == 0)
            throw new ArgumentException("Oracle needs a candidate buffer.", nameof(candidateBuffer));

        var outcomes = new PlanScenarioOutcome[seeds.Count];
        var weightSum = 0f;
        var scoredCount = 0;
        var scoreSum = 0f;
        var squareSum = 0f;
        var allProven = true;

        for (var index = 0; index < seeds.Count; index++)
        {
            // **最后一条吸收余量**，于是权重之和按构造恰好是 1（见结果类型的说明）。
            var weight = index == seeds.Count - 1
                ? 1f - weightSum
                : 1f / seeds.Count;

            weightSum += weight;

            var source = new ScenarioRandomSource(seeds[index]);
            var plan = PlanOracle.Solve(kernel, start, horizonMs, limits, candidateBuffer, source);
            outcomes[index] = new PlanScenarioOutcome(seeds[index], weight, plan);

            if (plan.Status != PlanResultStatus.Feasible || !plan.OptimalityProven)
                allProven = false;

            if (plan.Status != PlanResultStatus.Feasible || !plan.Reward.HasScore)
                continue;

            scoredCount++;
            scoreSum += weight * plan.Reward.Score;
            squareSum += weight * plan.Reward.Score * plan.Reward.Score;
        }

        var mean = scoredCount == 0 ? float.NaN : scoreSum;
        // 样本方差用**加权**的 (Σwx² − mean²)·n/(n−1)：权重之和是 1，所以不必再除。
        // 少于两条可读分时给 `NaN`——一个点的"方差"是 0，而 0 会被读成"稳定"。
        var variance = scoredCount < 2
            ? float.NaN
            : MathF.Max(0f, (squareSum - (mean * mean)) * (scoredCount / (scoredCount - 1f)));

        return new PlanScenarioEnsembleResult(outcomes, weightSum, scoredCount, mean, variance, allProven);
    }
}
