using AEAssist.ACR.BardAI.Decision;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个待测的单点偏离：某条轨迹上的某一格，换成域里的另一个候选。`Depth` 是它在「这一格按 Gain 排序的偏离候选」
/// 里的名次（0 = 最划算的替代）；预算不够时先保 depth 0 再保 depth 1，使每个被测点至少有一条读数。
/// </summary>
internal sealed record DeviationWorkItem(
    string Set,
    int Rank,
    string Category,
    DecisionRecord Point,
    GreedyCandidate Forced,
    int Depth);
