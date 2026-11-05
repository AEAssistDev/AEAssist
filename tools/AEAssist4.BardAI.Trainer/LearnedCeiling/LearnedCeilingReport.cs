namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval learned-ceiling` 的报告（写入 artifacts/reports/learned-ceiling/ceiling.json）。
/// 总和口径：<see cref="RegretSumPct"/> = Σ 状态 regret / Σ parse 参考整场威力 × 100（计划 §6 P0.5 的 "regret 总和占参考总威力"）。
/// </summary>
public sealed record LearnedCeilingReport(
    string Method,
    int CandidateKinds,
    int AlternativeKinds,
    int SeedsPerCandidate,
    string BaseSeedHex,
    double ThresholdPct,
    IReadOnlyList<string> Sets,
    int Parses,
    int States,
    double ReferencePowerTotal,
    double RegretSum,
    double RegretSumPct,
    double HoldoutRegretSum,
    double HoldoutRegretSumPct,
    LearnedCeilingReport.Distribution PerStateRelativePct,
    IReadOnlyList<LearnedCeilingReport.Group> ByMoment,
    IReadOnlyList<LearnedCeilingReport.Count> BestKindCounts,
    IReadOnlyList<LearnedCeilingReport.Count> AvailableKindCounts,
    string Verdict,
    string KRationale,
    string MRationale,
    IReadOnlyList<string> Deviations,
    IReadOnlyList<LearnedCeilingParseResult> PerParse)
{
    /// <summary>单状态相对 regret（占所在 parse 参考整场威力的 %）的分布。</summary>
    public sealed record Distribution(int Count, double Median, double P90, double Mean);

    /// <summary>按时刻类别分组：样本数、相对 regret 的中位/p90、组内 regret 总和占参考总威力的 %。</summary>
    public sealed record Group(string Moment, int Count, double MedianRelativePct, double P90RelativePct, double RegretSumPct);

    /// <summary>计数行（键 + 次数）。</summary>
    public sealed record Count(string Key, int N);
}
