namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>场景重放与评估共用的固定参数：数据集划分、重放步长、bootstrap 口径与数据根。</summary>
public static class ScenarioConstants
{
    /// <summary>重放世界的 proc 种子，同 seed 逐位一致。</summary>
    public const ulong ProcSeed = 0x5EED_0001UL;

    /// <summary>世界推进步长（毫秒）。</summary>
    public const int StepMs = 10;

    /// <summary>FFLogs 参考序列的数据根。</summary>
    public const string DataRoot = "artifacts/fflogs";

    /// <summary>共享应对轴目录（相对仓库根）：轴文件旁没有 `responses/` 时从这里找。</summary>
    public static readonly string SharedResponseDirectory = Path.Combine("acr", "config", "responses");

    /// <summary>训练集。</summary>
    public static readonly string[] TrainSets = ["reference", "reference-101"];

    /// <summary>
    /// m2s 轴上的开发集：`reference-102` 是留出集、任何 fit/select 都不许碰，所以 m2s 此前
    /// 完全没有可调集的副本。这一批取的是榜单 ranks 22–60 里未占用的 20 份（与 top-20 不同一批人，
    /// 水平更弱，因此 R 的绝对值不可与 `reference-102` 直接比，只用于配对 Δ）。
    /// </summary>
    public const string M2sDevSet = "reference-102-dev";

    /// <summary>可以进 fit / select 的集（三个轴各有一份开发集）。</summary>
    public static readonly string[] SolvableSets = ["reference", "reference-101", M2sDevSet];

    /// <summary>留出集，只做验证不参与训练。</summary>
    public const string HeldOutSet = "reference-102";

    /// <summary>闭环中位数区间的 bootstrap 种子。</summary>
    public const ulong BootstrapSeed = 0x0B00_7511_0004UL;

    /// <summary>bootstrap 重采样次数。</summary>
    public const int BootstrapResamples = 2000;

    /// <summary>
    /// 参考序列重放的提交率下限（objective-v2 §6）：低于它时 `aiRatio` 不能直接读，
    /// 只能当"重放没把参考打出来"的证据。90 % 这个数出自契约，不从读数反推。
    /// </summary>
    public const double ReferenceSubmissionFloor = 0.90;
}
