namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条悔值模式：同一 `(车道, 贪心族→重解族, 相位桶, 具体动作对)` 上所有 ledger 条目的聚合。
///
/// <para>
/// 条数 = 落进这条模式的 ledger 条目数；可评条数 = 其中两侧期望都可评的条目数（支持度就是它）。
/// 平均 / 总悔值只在可评条目上算——不可评的条目没有 regret，记成 0 等于伪造读数。
/// </para>
/// <para>
/// 出现时刻范围是所有条目（含不可评）的最早/最晚决策时刻，用来判断"这条模式是开场一次性的
/// 还是整场反复出现的"。
/// </para>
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

    /// <summary>族对：`贪心族→重解族`（候选基因的触发条件就是它 + 相位桶）。</summary>
    public string FamilyPair =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{GeneFamilies.Name(GreedyFamily)}>{GeneFamilies.Name(BestFamily)}");

    /// <summary>动作对：`贪心动作→重解动作`。</summary>
    public string ActionPair => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{GreedyKey}>{BestKey}");

    /// <summary>车道是不是 oGCD（织入顺序偏好只在这条车道上成立）。</summary>
    public bool IsOgcd => string.Equals(Lane, "ogcd", StringComparison.Ordinal);

    /// <summary>这条模式是否通过门槛（平均悔值门是**严格**大于：默认 0 只放正的进来）。</summary>
    public bool Passes(int minSupport, double minMeanRegret) =>
        ScoredCount >= minSupport && ScoredCount > 0 && MeanRegret > minMeanRegret;
}
