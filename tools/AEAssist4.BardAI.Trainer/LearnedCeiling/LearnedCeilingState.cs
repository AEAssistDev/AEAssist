namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个结构性状态：参考序列（按时刻排序后）中的一个 GCD 决策位。
/// <see cref="GcdIndex"/> 是排序后序列里的行下标，<see cref="TimeMs"/> 与 <see cref="ActionId"/> 是该行的参考时刻与参考动作。
/// </summary>
public sealed record LearnedCeilingState(int GcdIndex, long TimeMs, uint ActionId, LearnedCeilingMomentKind Moment);
