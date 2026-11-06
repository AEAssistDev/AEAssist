namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>P2 诊断报告根（`artifacts/reports/p2-diag/p2-diag-report.json`）：只给读数，不给验收结论。</summary>
/// <param name="Schema">报告 schema。</param>
/// <param name="Q2Labels">Q2 标签质量（各集）。</param>
/// <param name="Q4Drop">Q4 词表重建丢弃统计。</param>
/// <param name="Variants">Q1（baseline 的按动作表）、Q3 消融、Q5 权重的变体读数。</param>
/// <param name="Deviations">偏差与未做项。</param>
/// <param name="P2cReportMedian">P2-c 报告中的闭环中位（复现基准）。</param>
/// <param name="BaselineMedian">本次复现的 baseline 闭环中位。</param>
public sealed record P2DiagReport(
    string Schema,
    IReadOnlyList<P2DiagLabelSummary> Q2Labels,
    P2DiagDropSummary Q4Drop,
    IReadOnlyList<P2DiagVariantResult> Variants,
    IReadOnlyList<string> Deviations,
    double P2cReportMedian,
    double BaselineMedian);
