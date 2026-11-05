namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>一集一轮的结果：全部标签行（含括号丢弃的，写 JSONL 用）与计数。训练只取 Kept 行。</summary>
/// <param name="Rows">全部标签行。</param>
/// <param name="Stats">计数。</param>
public sealed record LearnedDaggerSetRun(IReadOnlyList<LearnedLabelRow> Rows, LearnedDaggerSetStats Stats);
