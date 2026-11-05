namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-c 学习策略的固定常量（种子、路径、留出划分、bootstrap）。报告与测试读同一份。
/// </summary>
public static class LearnedPolicyConstants
{
    /// <summary>初始化 W 的固定种子（与 π₀ 的训练种子区分）。</summary>
    public const ulong InitSeed = 0x5EED_0003_2026_1106UL;

    /// <summary>打乱序列的盐：打乱用 <c>seed ^ ShuffleSalt</c>，与初始化序列不同。</summary>
    public const ulong ShuffleSalt = 0x0BAD_C0DE_0002UL;

    /// <summary>闭环中位数区间的 bootstrap 种子。</summary>
    public const ulong BootstrapSeed = 0x0B00_7511_0004UL;

    /// <summary>bootstrap 重采样次数（与 π₀ 一致）。</summary>
    public const int BootstrapResamples = 2000;

    /// <summary>闭环步长（毫秒），与 π₀ 闭环和参考重放一致。</summary>
    public const int StepMs = 10;

    /// <summary>报告输出路径（相对仓库根，artifacts 已 gitignore）。</summary>
    public const string ReportPath = "artifacts/reports/p2-policy/p2c-report.json";

    /// <summary>P2-b 标签目录（相对仓库根）。</summary>
    public const string LabelsDirectory = "artifacts/reports/p2-labels";

    /// <summary>报告 schema 标识。</summary>
    public const string Schema = "p2c-policy-report-v1";

    /// <summary>训练集（标签与词表、权重只由它们决定）。</summary>
    public static readonly string[] TrainSets = ["reference", "reference-101"];

    /// <summary>留出集（只做验证与闭环，不参与训练）。</summary>
    public const string HeldOutSet = "reference-102";

    /// <summary>未读指示维的起始下标（<see cref="Learned.LearnedFeatureVector"/> 的 48）。</summary>
    public const int UnreadFirstIndex = 48;

    /// <summary>未读指示维的末尾下标（含，54）。</summary>
    public const int UnreadLastIndex = 54;

    /// <summary>π₀ 闭环 R 中位数（brief 的 P1 读数，仅用于报告对比，不参与任何计算）。</summary>
    public const double Pi0ReferenceMedianRatio = 0.4558d;
}
