namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>一份参考 parse 的索引条目：所属参考集、全局序号（0..59，按集顺序后按 Rank）、原始序列。</summary>
public sealed record Pi0ParseEntry(string Set, int Index, FflogsReferenceSequence Sequence);
