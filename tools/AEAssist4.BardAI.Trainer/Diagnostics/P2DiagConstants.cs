namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>
/// P2 只读诊断（`eval p2-diag`）的常量：输出目录、报告 schema、特征消融维度。
/// 诊断只读取既有产物，不改任何生产路径常量。
/// </summary>
public static class P2DiagConstants
{
    /// <summary>报告输出目录（artifacts 已 gitignore）。</summary>
    public const string OutputDirectory = "artifacts/reports/p2-diag";

    /// <summary>JSON 报告 schema。</summary>
    public const string Schema = "p2-diag-report-v1";

    /// <summary>P2-d 轮次产物目录（只读）。</summary>
    public const string DaggerDirectory = "artifacts/reports/p2-dagger";

    /// <summary>P2-c 报告（只读，用于基线复现断言）。</summary>
    public const string P2cReportPath = "artifacts/reports/p2-policy/p2c-report.json";

    /// <summary>P2-d 一轮模型（只读，用于 Q1 对照与词表重建核对）。</summary>
    public const string Round1ModelPath = "artifacts/reports/p2-dagger/round1-model.json";

    /// <summary>被消融的窗口特征维：14–15 窗口起止距离，16–17 窗内 GCD 数相关量（维 17 实为 msToNextGcd，见偏差）。</summary>
    public static readonly int[] WindowDims = [14, 15, 16, 17];

    /// <summary>被消融的未读指示维（48–54）。</summary>
    public static readonly int[] UnreadDims = [48, 49, 50, 51, 52, 53, 54];

    /// <summary>P2-d 的轮次号（决定 round1-*.jsonl 与 round1-model.json 文件名）。</summary>
    public const int Round = 1;
}
