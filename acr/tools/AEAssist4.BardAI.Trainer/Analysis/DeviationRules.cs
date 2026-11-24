namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 单步后悔值的判定规则：一个类别判「需要精确解」须同时满足三条——① 超效应量下限（0.3%）的条数 ≥ 该类偏离次数的 5%；
/// ② 跨集同向（至少两集最大 delta 同号且都超线）；③ 样本量 ≥ 3 个决策点。只看 `max &gt; 0.3%` 会把单点偶然判成整类要搜索。
/// 0.3% 是单集/单点声称变好变差的效应量下限，不是统计显著性阈值（低于副本间中位半宽），也不是最小收益门槛。
/// 规则只放这一处，JSON、Markdown、控制台共用同一份判据。
/// </summary>
internal static class DeviationRules
{
    /// <summary>
    /// 单集 / 单点效应量下限（百分点）：不构成统计显著性，也不是收益门槛、不参与「三集合计为正」的判决。
    /// </summary>
    public const double NoiseLinePercent = 0.3;

    /// <summary>规则①：超效应量下限条数占该类偏离次数的比例下限（5%）；不是收益门槛。</summary>
    public const double MinimumAboveNoiseShare = 5d;

    /// <summary>规则③：每类最少决策点数。</summary>
    public const int MinimumPoints = 3;

    /// <summary>超噪声占比（百分点，0–100）；没有偏离时返回 0。</summary>
    public static double AboveNoiseShare(int aboveNoise, int deviationTests) =>
        deviationTests <= 0 ? 0d : aboveNoise * 100d / deviationTests;

    /// <summary>规则①：超噪声条数占该类偏离次数 ≥ 5%。</summary>
    public static bool PassesAboveNoiseShare(int aboveNoise, int deviationTests) =>
        deviationTests > 0 && AboveNoiseShare(aboveNoise, deviationTests) >= MinimumAboveNoiseShare;

    /// <summary>规则②：至少两集的最大 delta 超噪声，且这些最大 delta 同号。</summary>
    public static bool SameSignAcrossSets(IReadOnlyList<CategorySetMaxRow> maxima)
    {
        ArgumentNullException.ThrowIfNull(maxima);
        var significant = maxima.Where(max => max.AboveNoise).ToList();
        return significant.Count >= 2
            && significant.Select(max => Math.Sign(max.MaxDelta)).Distinct().Count() == 1;
    }

    /// <summary>三条规则同时满足才判「需要精确解」。</summary>
    public static bool NeedsSearch(int points, int aboveNoise, int deviationTests, bool crossSetSameSign) =>
        points >= MinimumPoints
        && PassesAboveNoiseShare(aboveNoise, deviationTests)
        && crossSetSameSign;

    /// <summary>判定文字：通过写「需要精确解」，否则列出未通过的规则代号。</summary>
    public static string Verdict(bool ruleOne, bool ruleTwo, bool ruleThree)
    {
        if (ruleOne && ruleTwo && ruleThree)
            return "需要精确解";

        var failed = string.Concat(
            ruleOne ? string.Empty : "①",
            ruleTwo ? string.Empty : "②",
            ruleThree ? string.Empty : "③");
        return $"不需要精确解（{failed}）";
    }
}
