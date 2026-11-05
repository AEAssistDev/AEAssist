namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 切点上下文：所属窗口、parse 时长、窗内剩余 GCD 决策数；由评估器算好后交给快照读取器。
/// </summary>
public readonly record struct LearnedLabelCutContext(LearnedLabelWindow Window, long DurationMs, int GcdsInWindow);
