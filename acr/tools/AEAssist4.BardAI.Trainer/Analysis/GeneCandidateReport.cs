namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个候选与它的配对验证结果（报告里的一节：参数、触发、依据、逐场数字、判定）。编号由调用方给
/// （主档 `C01…`、强制档 `D01…`），把「验收档还是诊断档」写进每一行的第一列。
/// </summary>
internal sealed record GeneCandidateReport(string Id, GeneCandidate Candidate, GenePairResult Pair);
