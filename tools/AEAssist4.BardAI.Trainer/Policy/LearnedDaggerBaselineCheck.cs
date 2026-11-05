namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>基线复现断言：同配置重训的 P2-c 模型在留出集闭环 R 中位 / 末轮损失，与 P2-c 报告的对应读数逐位比较。</summary>
/// <param name="ReproducedMedian">复现的闭环 R 中位。</param>
/// <param name="ReportMedian">p2c-report.json 的 ClosedLoopRatio.Median。</param>
/// <param name="ReproducedLastLoss">复现的末轮 regret 加权 NLL。</param>
/// <param name="ReportLastLoss">p2c-report.json 的 EpochLoss 末项。</param>
/// <param name="ReproducedViolations">复现闭环的违规合计。</param>
/// <param name="Pass">是否通过（两个差值均 ≤ <see cref="LearnedDaggerConstants.BaselineTolerance"/> 且违规为 0）。</param>
public sealed record LearnedDaggerBaselineCheck(
    double ReproducedMedian,
    double ReportMedian,
    double ReproducedLastLoss,
    double ReportLastLoss,
    int ReproducedViolations,
    bool Pass);
