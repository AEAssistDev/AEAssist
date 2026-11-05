using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>一次提交决策点（非 NONE）的记录：时刻、车道、探索时实时读出的 55 维快照特征、所选候选下标、是否为 ε 偏离。</summary>
/// <param name="TimeMs">决策时刻（毫秒）。</param>
/// <param name="Lane">车道。</param>
/// <param name="Features">探索时实时快照特征（审计用，标签仍由前缀重放读出）。</param>
/// <param name="CandidateIndex">所选词表下标。</param>
/// <param name="Explored">是否为 ε 随机偏离。</param>
public sealed record LearnedDaggerDecisionRecord(long TimeMs, Pi0Lane Lane, float[] Features, int CandidateIndex, bool Explored);
