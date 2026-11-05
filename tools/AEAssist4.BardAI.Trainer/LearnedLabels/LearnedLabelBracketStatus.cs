namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 括号判定结果：两种估值（0 与 1×）下候选排序一致则 <see cref="Kept"/>，否则 <see cref="BracketDisagree"/>（不入训练集）。
/// </summary>
public enum LearnedLabelBracketStatus
{
    /// <summary>两种估值下排序一致，保留标签。</summary>
    Kept = 0,

    /// <summary>两种估值下排序不一致，丢弃。</summary>
    BracketDisagree = 1,
}
