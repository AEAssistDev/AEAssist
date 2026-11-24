namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 分类结果：可执行的基因候选（已排序、已去重、编号从 1 起）、过了门但缺机制的模式、
/// 零差异模式数、被 `--max-candidates` 截掉的候选数。
/// </summary>
internal sealed record GeneCandidateSet(
    IReadOnlyList<GeneCandidate> Candidates,
    IReadOnlyList<GeneCandidate> Mechanisms,
    int NoDifference,
    int Dropped);
