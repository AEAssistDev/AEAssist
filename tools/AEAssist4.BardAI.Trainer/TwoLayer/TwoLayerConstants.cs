namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>两层训练与评估共用的固定参数：数据集划分、重放步长、bootstrap 口径与数据根。</summary>
public static class TwoLayerConstants
{
    /// <summary>重放世界的 proc 种子，同 seed 逐位一致。</summary>
    public const ulong ProcSeed = 0x5EED_0001UL;

    /// <summary>世界推进步长（毫秒）。</summary>
    public const int StepMs = 10;

    /// <summary>FFLogs 参考序列的数据根。</summary>
    public const string DataRoot = "artifacts/fflogs";

    /// <summary>训练集。</summary>
    public static readonly string[] TrainSets = ["reference", "reference-101"];

    /// <summary>留出集，只做验证不参与训练。</summary>
    public const string HeldOutSet = "reference-102";

    /// <summary>闭环中位数区间的 bootstrap 种子。</summary>
    public const ulong BootstrapSeed = 0x0B00_7511_0004UL;

    /// <summary>bootstrap 重采样次数。</summary>
    public const int BootstrapResamples = 2000;
}
