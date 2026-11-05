namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个候选相对参考的平均差（M 个种子上取均值后，候选均值 − 参考均值）。
/// 不可用的候选 <see cref="Available"/> 为 false，<see cref="DeltaMean"/> 记 0。
/// </summary>
public sealed record LearnedCeilingDelta(LearnedCeilingCandidateKind Kind, bool Available, double DeltaMean);
