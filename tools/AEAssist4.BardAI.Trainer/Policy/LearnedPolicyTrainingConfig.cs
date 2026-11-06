namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-c 训练超参（全部可配置，并原样写进报告）。默认值即计划/任务口径：epochs=12、batch=64、lr=0.01、L2=1e-4。
/// <see cref="WeightFloor"/>：regret 权重 = max(该状态 regret 向量的最大值, WeightFloor)；参考即最优的状态最大 regret = 0，
/// 取下限避免权重为 0 而被整体丢弃（单位为潜在威力）。
/// </summary>
public sealed record LearnedPolicyTrainingConfig
{
    /// <summary>训练轮数。</summary>
    public int Epochs { get; init; } = 12;

    /// <summary>小批量大小。</summary>
    public int BatchSize { get; init; } = 64;

    /// <summary>Adam 学习率。</summary>
    public double LearningRate { get; init; } = 0.01d;

    /// <summary>L2 系数，只作用于权重 W（不作用于 bias）。</summary>
    public double L2 { get; init; } = 1e-4d;

    /// <summary>初始化种子；打乱种子 = Seed ^ <see cref="LearnedPolicyConstants.ShuffleSalt"/>。</summary>
    public ulong Seed { get; init; } = LearnedPolicyConstants.InitSeed;

    /// <summary>regret 权重下限（潜在威力单位，须 &gt; 0）。</summary>
    public double WeightFloor { get; init; } = 1.0d;

    /// <summary>样本权重模式；默认 <see cref="WeightMode.MaxRegretFloor1"/>（P2-c 口径），<see cref="WeightMode.Uniform1"/> 为恒 1 对照。</summary>
    public WeightMode WeightMode { get; init; } = WeightMode.MaxRegretFloor1;

    /// <summary>校验超参合法性；非法抛 <see cref="ArgumentOutOfRangeException"/>。</summary>
    public void Validate()
    {
        if (Epochs < 0)
            throw new ArgumentOutOfRangeException(nameof(Epochs), Epochs, "epochs must be non-negative.");
        if (BatchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(BatchSize), BatchSize, "batch must be positive.");
        if (!(LearningRate > 0d) || !double.IsFinite(LearningRate))
            throw new ArgumentOutOfRangeException(nameof(LearningRate), LearningRate, "learning rate must be positive and finite.");
        if (!(L2 >= 0d) || !double.IsFinite(L2))
            throw new ArgumentOutOfRangeException(nameof(L2), L2, "L2 must be non-negative and finite.");
        if (!(WeightFloor > 0d) || !double.IsFinite(WeightFloor))
            throw new ArgumentOutOfRangeException(nameof(WeightFloor), WeightFloor, "weight floor must be positive and finite.");
    }
}
