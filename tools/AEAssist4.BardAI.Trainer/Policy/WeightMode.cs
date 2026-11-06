namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2 样本权重模式（训练对照用）。<see cref="MaxRegretFloor1"/> 为默认：w = max(regret 最大值, WeightFloor)（P2-c 口径）；
/// <see cref="Uniform1"/> 为对照：每个样本权重恒为 1（不看 regret 大小）。
/// </summary>
public enum WeightMode
{
    /// <summary>默认：w = max(regret 向量最大值, WeightFloor)。</summary>
    MaxRegretFloor1 = 0,

    /// <summary>对照：每个样本权重恒为 1。</summary>
    Uniform1 = 1,
}
