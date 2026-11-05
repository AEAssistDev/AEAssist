namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>单副本探索的结果：探索轨迹（合成的 parse，行为探索策略实际提交的动作）与计数。</summary>
/// <param name="Trajectory">探索轨迹：与原 parse 同字段，Actions 换成本副本实际提交的动作，DurationMs 同 parse。</param>
/// <param name="EpsilonPicks">ε 随机偏离次数。</param>
/// <param name="GreedyPicks">argmax 次数。</param>
/// <param name="NoneChoices">NONE 次数。</param>
/// <param name="DecisionRecords">提交决策点记录数（每个都带快照特征）。</param>
/// <param name="MissedSubmissions">同帧多次提交中无法单独记录的次数（应为 0）。</param>
public sealed record LearnedDaggerExplorationResult(
    FflogsReferenceSequence Trajectory,
    int EpsilonPicks,
    int GreedyPicks,
    int NoneChoices,
    int DecisionRecords,
    int MissedSubmissions);
