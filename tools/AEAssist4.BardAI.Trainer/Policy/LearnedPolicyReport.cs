using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>闭环一副本读数：策略威力 / 同副本参考威力，外加合法性计数（完赛、控制违规、NONE 次数）。</summary>
/// <param name="Set">集名。</param>
/// <param name="Rank">parse 排名。</param>
/// <param name="DurationMs">parse 时长（毫秒）。</param>
/// <param name="ReferencePotency">参考重放威力。</param>
/// <param name="PolicyPotency">策略威力。</param>
/// <param name="Ratio">R = 策略 / 参考。</param>
/// <param name="GcdSubmissions">GCD 提交次数。</param>
/// <param name="OgcdSubmissions">其它提交次数。</param>
/// <param name="ControlViolations">落在禁用判据内的提交次数（应为 0）。</param>
/// <param name="NoneChoices">oGCD 车道选 NONE 次数。</param>
/// <param name="Completed">是否完赛（跑满时长且玩家未死亡）。</param>
/// <param name="Error">异常信息（无则 null）。</param>
public sealed record LearnedPolicyReplicaReading(
    string Set,
    int Rank,
    long DurationMs,
    double ReferencePotency,
    double PolicyPotency,
    double Ratio,
    int GcdSubmissions,
    int OgcdSubmissions,
    int ControlViolations,
    int NoneChoices,
    bool Completed,
    string? Error,
    double ReferenceNonAoePotency = double.NaN,
    double PolicyNonAoePotency = double.NaN,
    double NonAoeRatio = double.NaN);

/// <summary>每个集在训练管线中的样本计数。</summary>
/// <param name="Set">集名。</param>
/// <param name="Rows">Kept 标签行数。</param>
/// <param name="Samples">进入样本的行数。</param>
/// <param name="DroppedLabelOutOfVocab">最优标签不在词表内而丢弃的行数（Target 换目标或 AoE）。</param>
/// <param name="UnreadSamples">含未读指示为 1 的样本数。</param>
public sealed record LearnedPolicySetStats(string Set, int Rows, int Samples, int DroppedLabelOutOfVocab, int UnreadSamples);

/// <summary>训练超参快照（写进报告，便于复现）。种子以十六进制字符串记录。</summary>
/// <param name="Epochs">轮数。</param>
/// <param name="BatchSize">批大小。</param>
/// <param name="LearningRate">学习率。</param>
/// <param name="L2">L2 系数（仅 W）。</param>
/// <param name="Seed">初始化种子。</param>
/// <param name="ShuffleSeed">打乱种子（= Seed ^ ShuffleSalt）。</param>
/// <param name="WeightFloor">regret 权重下限。</param>
/// <param name="WeightRule">权重定义文字说明。</param>
public sealed record LearnedPolicyConfigSnapshot(
    int Epochs,
    int BatchSize,
    double LearningRate,
    double L2,
    string Seed,
    string ShuffleSeed,
    double WeightFloor,
    string WeightRule);

/// <summary>P2-c 报告根（`artifacts/reports/p2-policy/p2c-report.json`）。只给读数，不给验收结论。</summary>
/// <param name="Schema">报告 schema。</param>
/// <param name="Config">训练超参快照。</param>
/// <param name="CandidateCount">词表大小（策略类数）。</param>
/// <param name="Features">特征维数（55）。</param>
/// <param name="ParameterCount">参数量（W + bias）。</param>
/// <param name="TrainSets">训练集。</param>
/// <param name="HeldOutSet">留出集（只验证 + 闭环）。</param>
/// <param name="Datasets">各集样本计数。</param>
/// <param name="EpochLoss">每轮的 regret 加权平均 NLL。</param>
/// <param name="TrainMetrics">训练集上的 top-1 / 平均 NLL（读数）。</param>
/// <param name="HeldOutMetrics">reference-102 上的 top-1 / 平均 NLL（读数）。</param>
/// <param name="ClosedLoopRatio">闭环 R 的分布摘要（中位、lower95、upper95 为 bootstrap 中位数的 5%/95% 分位，与 π₀ 口径相同）。</param>
/// <param name="Replicas">闭环逐副本读数。</param>
/// <param name="ControlViolations">闭环违规合计（应为 0）。</param>
/// <param name="Completed">完赛副本数。</param>
/// <param name="Pi0ReferenceMedianRatio">π₀ 闭环 R 中位（brief 的 P1 读数，仅作对比）。</param>
/// <param name="Deviations">已知偏差与未实现项。</param>
public sealed record LearnedPolicyReport(
    string Schema,
    LearnedPolicyConfigSnapshot Config,
    int CandidateCount,
    int Features,
    int ParameterCount,
    IReadOnlyList<string> TrainSets,
    string HeldOutSet,
    IReadOnlyList<LearnedPolicySetStats> Datasets,
    IReadOnlyList<double> EpochLoss,
    LearnedPolicyMetrics TrainMetrics,
    LearnedPolicyMetrics HeldOutMetrics,
    Pi0RatioSummary ClosedLoopRatio,
    IReadOnlyList<LearnedPolicyReplicaReading> Replicas,
    int ControlViolations,
    int Completed,
    double Pi0ReferenceMedianRatio,
    IReadOnlyList<string> Deviations,
    string AoeMode = "SingleTargetUniform",
    Pi0RatioSummary? NonAoeClosedLoopRatio = null);
