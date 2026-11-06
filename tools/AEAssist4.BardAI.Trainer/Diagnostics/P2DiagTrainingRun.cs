using AEAssist4.BardAI.Trainer.Policy;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>一次训练（或载入）的结果：模型、末轮加权 NLL（载入时为 null）、训练/留出的开环读数（top-1、平均 NLL）。</summary>
/// <param name="Model">策略模型。</param>
/// <param name="FinalLoss">末轮 regret 加权 NLL；载入时为 null。</param>
/// <param name="TrainMetrics">训练集开环读数（变体已应用）；载入时为 null。</param>
/// <param name="HeldMetrics">留出集（ref-102）开环读数（变体已应用）。</param>
public sealed record P2DiagTrainingRun(
    LearnedPolicyModel Model,
    double? FinalLoss,
    LearnedPolicyMetrics? TrainMetrics,
    LearnedPolicyMetrics? HeldMetrics);
