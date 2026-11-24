namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条悔值模式：同一 `(车道, 贪心族→重解族, 相位桶, 具体动作对)` 上所有 ledger 条目的聚合。
/// 可评条数（= 支持度）只数两侧期望都可评的条目；平均/总悔值只在可评条目上算，不可评的记 0 等于伪造读数。
/// 出现时刻范围取全部条目（含不可评），用于判断模式是开场一次性还是整场反复出现。
/// </summary>
internal sealed record GenePattern(
    string Lane,
    GeneFamily GreedyFamily,
    GeneFamily BestFamily,
    string Phase,
    string GreedyKey,
    string BestKey,
    int Count,
    int ScoredCount,
    double TotalRegret,
    double MeanRegret,
    long MinAtMs,
    long MaxAtMs)
{
    /// <summary>模式键：车道 + 族对 + 相位桶 + 动作对（报告里的第一列）。</summary>
    public string Key => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{Lane} {GeneFamilies.Name(GreedyFamily)}>{GeneFamilies.Name(BestFamily)} {Phase} {GreedyKey}>{BestKey}");

    /// <summary>动作对：`贪心动作→重解动作`。</summary>
    public string ActionPair => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{GreedyKey}>{BestKey}");

    /// <summary>车道是不是 oGCD（织入顺序偏好只在这条车道上成立）。</summary>
    public bool IsOgcd => string.Equals(Lane, "ogcd", StringComparison.Ordinal);

    /// <summary>这条模式是否通过门槛（平均悔值门是严格大于：默认 0 只放正的进来）。</summary>
    public bool Passes(int minSupport, double minMeanRegret) =>
        ScoredCount >= minSupport && ScoredCount > 0 && MeanRegret > minMeanRegret;
}
