namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>某候选类别在最优标签中的计数与占比（Q2）。</summary>
/// <param name="Kind">候选类别名（Reference / None / Delay / Target / Timing）。</param>
/// <param name="Count">最优为该类别的状态数。</param>
/// <param name="Share">占比（0..1）。</param>
public sealed record P2DiagKindShare(string Kind, int Count, double Share);

/// <summary>单个标签集的 Q2 读数：最优=参考占比、各类别占比、最优候选 regret 的中位与 p90。</summary>
/// <param name="Set">集名。</param>
/// <param name="Rows">全部标签行数（含括号丢弃）。</param>
/// <param name="Kept">括号保留行数。</param>
/// <param name="ReferenceBestShare">最优=参考（Reference 类）占全部行的比例。</param>
/// <param name="KeptReferenceBestShare">同上，仅括号保留行。</param>
/// <param name="BestKindShares">最优候选类别分布（全部行）。</param>
/// <param name="BestRegretMedian">最优候选 regret（相对参考，按 0 估值）的中位。</param>
/// <param name="BestRegretP90">同上 p90。</param>
/// <param name="ZeroBestRegretShare">最优 regret ≈ 0 的行占比（最优与参考并列或更差，即无学习信号）。</param>
public sealed record P2DiagLabelSummary(
    string Set,
    int Rows,
    int Kept,
    double ReferenceBestShare,
    double KeptReferenceBestShare,
    IReadOnlyList<P2DiagKindShare> BestKindShares,
    double BestRegretMedian,
    double BestRegretP90,
    double ZeroBestRegretShare);
