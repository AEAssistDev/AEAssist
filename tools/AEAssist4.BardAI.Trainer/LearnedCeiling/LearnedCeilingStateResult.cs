namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个结构性状态的读数。
/// <see cref="Regret"/> = max_候选 均值 − 参考均值（≥ 0）；<see cref="RegretStdError"/> 为最佳候选与参考的配对差标准误。
/// <see cref="RegretPctOfParse"/> = Regret / 该 parse 的参考整场威力 × 100。
/// <see cref="HoldoutRegret"/> 为交叉拟合增益（选择与评估种子分离，无向上偏置；可为负），路线停判定以它为准。
/// </summary>
public sealed record LearnedCeilingStateResult(
    string Set,
    int Rank,
    int GcdIndex,
    long TimeMs,
    uint ActionId,
    LearnedCeilingMomentKind Moment,
    double ReferenceMean,
    LearnedCeilingCandidateKind BestKind,
    double Regret,
    double RegretStdError,
    double RegretPctOfParse,
    IReadOnlyList<LearnedCeilingDelta> Deltas,
    double HoldoutRegret);
