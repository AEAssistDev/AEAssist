namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>P2-d（一轮 DAgger）常量：种子家族、输出路径与缺省偏离参数。与 P2-c 常量分文件，不改 <see cref="LearnedPolicyConstants"/>。</summary>
public static class LearnedDaggerConstants
{
    /// <summary>DAgger 的 CRN 基础种子（与 P2-b 的 BaseSeed 不同，探索状态的续跑种子不与原标签共用种子族）。</summary>
    public const ulong BaseSeed = 0x5EED_DA66_2026_1106UL;

    /// <summary>探索 ε 偏离种子的 gcdIndex 键（与切点种子键 -20 不重叠）。</summary>
    public const int ExploreGcdIndex = -10;

    /// <summary>探索轨迹上切点采样种子的 gcdIndex 键。</summary>
    public const int CutGcdIndex = -20;

    /// <summary>ε-贪心的 ε，以整百分比表示（10 = ε 0.1）。</summary>
    public const int DefaultEpsilonPercent = 10;

    /// <summary>本命令当前只实现的轮次。</summary>
    public const int DefaultRound = 1;

    /// <summary>输出目录（artifacts 已 gitignore）。</summary>
    public const string OutputDirectory = "artifacts/reports/p2-dagger";

    /// <summary>P2-c 基线策略参数落盘路径（由本命令按 P2-c 同配置重训得到并断言）。</summary>
    public const string BaselineModelPath = "artifacts/reports/p2-policy/p2c-model.json";

    /// <summary>模型参数文件的 schema。</summary>
    public const string ModelSchema = "p2d-policy-model-v1";

    /// <summary>报告 schema。</summary>
    public const string Schema = "p2d-dagger-report-v1";

    /// <summary>与 P2-b 相同的集序号（决定 CRN 种子家族）。</summary>
    public static readonly string[] CanonicalSets = ["reference", "reference-101", "reference-102"];

    /// <summary>基线重训的 R 中位与 P2-c 报告的允许误差（应为逐位相等，容差只防浮点读写）。</summary>
    public const double BaselineTolerance = 1e-9;

    /// <summary>某轮某集的标签文件名。</summary>
    public static string RoundLabelsFile(int round, string set) => $"round{round}-{set}.jsonl";

    /// <summary>某轮的模型参数文件名。</summary>
    public static string RoundModelFile(int round) => $"round{round}-model.json";

    /// <summary>某轮的闭环复评报告文件名。</summary>
    public static string RoundReportFile(int round) => $"round{round}-report.json";
}
