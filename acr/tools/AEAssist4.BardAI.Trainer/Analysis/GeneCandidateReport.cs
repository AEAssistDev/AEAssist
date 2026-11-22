namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个候选与它的配对验证结果（报告里的一节：参数、触发、依据、逐场数字、判定）。
///
/// <para>
/// 编号由调用方给（主档 `C01…`、强制档 `D01…`）：两档的候选会重名于参数面，
/// 编号把"这是验收档还是诊断档"直接写进每一行的第一列。
/// </para>
/// </summary>
internal sealed record GeneCandidateReport(string Id, GeneCandidate Candidate, GenePairResult Pair);
