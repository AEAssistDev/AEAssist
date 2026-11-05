namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 单个状态的括号结果：两种估值下每个候选的 M 种子均值，以及判定状态。
/// <see cref="Value0"/> 为遗留资源记 0（仅伤害）；<see cref="Value1"/> 为遗留资源按 1× 计入。
/// </summary>
public sealed record LearnedLabelBracketResult(
    LearnedLabelBracketStatus Status,
    double[] Value0,
    double[] Value1);
