namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>聚合计数：某训练集在聚合中来自 P2-b 原标签与本轮新标签的 Kept 行数与合计。</summary>
/// <param name="Set">训练集名。</param>
/// <param name="BaseKept">P2-b 原标签 Kept 行数。</param>
/// <param name="RoundKept">本轮新标签 Kept 行数。</param>
/// <param name="Total">聚合后该集行数（= BaseKept + RoundKept）。</param>
public sealed record LearnedDaggerAggregateCount(string Set, int BaseKept, int RoundKept, int Total);
