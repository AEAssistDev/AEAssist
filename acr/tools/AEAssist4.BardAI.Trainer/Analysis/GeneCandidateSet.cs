namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 分类结果：可执行的基因候选（已排序、已去重、编号从 1 起）、只等 M4 机制的模式、
/// 贪心与重解选了同一个动作的零差异模式、以及因为 `--max-candidates` 被截掉的候选数。
/// </summary>
internal sealed record GeneCandidateSet(
    IReadOnlyList<GeneCandidate> Candidates,
    IReadOnlyList<GeneCandidate> Mechanisms,
    int NoDifference,
    int Dropped);
