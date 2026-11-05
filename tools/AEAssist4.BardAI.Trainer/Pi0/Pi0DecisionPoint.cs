namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 的一个决策点：时间轴派生特征、合法候选掩码（位 = 类下标）、标签（类下标，NONE = <see cref="Pi0Candidates.NoneIndex"/>）。
/// <see cref="LabelForced"/> = 标签动作在重放时刻不在掩码里（世界就绪判据与日志时刻不一致），此时把标签位并入掩码并计数。
/// </summary>
public sealed record Pi0DecisionPoint(
    string Set,
    int ParseIndex,
    Pi0Lane Lane,
    long AtMs,
    float[] Features,
    ulong Mask,
    int Label,
    bool LabelForced);
