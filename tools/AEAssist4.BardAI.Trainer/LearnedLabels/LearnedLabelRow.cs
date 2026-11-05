namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 标签数据集的一行（JSONL 一行一个状态）：采样状态、候选列表、两种估值下的候选均值、最优候选下标、
/// regret 向量（相对参考，按 0 估值）与括号判定。候选顺序与 <see cref="Values0"/> / <see cref="Regret"/> 一一对应。
/// </summary>
public sealed record LearnedLabelRow(
    LearnedLabelStateSample Sample,
    IReadOnlyList<LearnedLabelCandidate> Candidates,
    double[] Values0,
    double[] Values1,
    int BestIndex,
    double[] Regret,
    LearnedLabelBracketStatus Bracket);
