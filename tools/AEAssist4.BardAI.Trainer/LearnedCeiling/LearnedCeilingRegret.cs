namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 单个状态的 regret 计算结果。
/// <see cref="ReferenceMean"/> 参考候选在 M 个种子上的均值；<see cref="BestMean"/> 与 <see cref="BestCandidateIndex"/> 为
/// 候选均值的最大者（平手取靠前，参考优先）；<see cref="Regret"/> = BestMean − ReferenceMean；
/// <see cref="RegretStdError"/> 为最佳候选与参考在同一种子上的配对差的标准误（最佳即参考时为 0）。
/// </summary>
public sealed record LearnedCeilingRegret(
    double ReferenceMean,
    double BestMean,
    int BestCandidateIndex,
    double Regret,
    double RegretStdError);
