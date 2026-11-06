using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>一个变体（或载入模型）的完整读数：训练/留出开环指标 + ref-102 闭环 R 分布 + 逐副本 + 按动作表。</summary>
/// <param name="Name">变体名。</param>
/// <param name="Description">变体说明。</param>
/// <param name="MaskDims">置零的特征维。</param>
/// <param name="UniformWeight">是否权重恒为 1。</param>
/// <param name="FinalLoss">末轮加权 NLL（载入模型为 null）。</param>
/// <param name="TrainMetrics">训练集开环读数（载入模型为 null）。</param>
/// <param name="HeldMetrics">留出集开环读数。</param>
/// <param name="Ratio">闭环 R 分布（bootstrap 口径同 P2-c）。</param>
/// <param name="Replicas">逐副本读数（P2-c 口径）。</param>
/// <param name="ControlViolations">违规合计（诊断路径恒 0）。</param>
/// <param name="Completed">完赛副本数。</param>
/// <param name="ActionRows">Q1 按动作表（20 副本合计）。</param>
/// <param name="WorldSubmissions">世界成功提交总数。</param>
/// <param name="HostDecisions">宿主意图总数（用于与世界提交数对账）。</param>
public sealed record P2DiagVariantResult(
    string Name,
    string Description,
    IReadOnlyList<int> MaskDims,
    bool UniformWeight,
    double? FinalLoss,
    LearnedPolicyMetrics? TrainMetrics,
    LearnedPolicyMetrics HeldMetrics,
    Pi0RatioSummary Ratio,
    IReadOnlyList<LearnedPolicyReplicaReading> Replicas,
    int ControlViolations,
    int Completed,
    IReadOnlyList<P2DiagActionRow> ActionRows,
    long WorldSubmissions,
    long HostDecisions);
