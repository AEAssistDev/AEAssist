namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// 策略训练的一个样本：状态特征（55 维，含未读指示）、合法候选（全局词表下标，已去重）、标签（全局词表下标）、
/// regret 权重（= max(regret 最大值, WeightFloor)），以及是否含未读指示为 1 的维（报告计数用）。
/// </summary>
public sealed record LearnedPolicySample(
    string Set,
    int Rank,
    int RowIndex,
    float[] Features,
    int[] Candidates,
    int Label,
    double Weight,
    bool HasUnread);

/// <summary>一个数据集（一集）的样本构建结果与计数。</summary>
/// <param name="Set">集名。</param>
/// <param name="Rows">输入的已保留（Kept）标签行数。</param>
/// <param name="Samples">构建出的样本。</param>
/// <param name="DroppedLabelOutOfVocab">标签候选不在词表内（如 Target 或 AoE）而丢弃的行数。</param>
public sealed record LearnedPolicySampleBatch(
    string Set,
    int Rows,
    IReadOnlyList<LearnedPolicySample> Samples,
    int DroppedLabelOutOfVocab);
