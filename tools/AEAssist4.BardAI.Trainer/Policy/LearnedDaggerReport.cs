using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>P2-d 一轮报告根（`artifacts/reports/p2-dagger/round1-report.json`）。只给读数，不给验收结论。</summary>
/// <param name="Schema">报告 schema。</param>
/// <param name="Round">轮次。</param>
/// <param name="Options">探索/标签参数快照。</param>
/// <param name="ExploreRule">探索规则文字（ε-贪心、固定种子派生方式）。</param>
/// <param name="Baseline">基线复现断言结果。</param>
/// <param name="ExploreSets">各训练集探索与打标计数。</param>
/// <param name="Aggregation">各训练集的聚合行数（P2-b 原标签 + 本轮新标签）。</param>
/// <param name="VocabularyBase">P2-c 基线词表大小。</param>
/// <param name="VocabularyAggregated">聚合后重建的词表大小。</param>
/// <param name="AggregatedSamples">聚合训练样本数（进入训练）。</param>
/// <param name="DroppedLabelOutOfVocab">标签不在聚合词表内而丢弃的行数。</param>
/// <param name="ParameterCount">新模型参数量。</param>
/// <param name="EpochLoss">每轮 regret 加权平均 NLL。</param>
/// <param name="TrainMetrics">训练样本上的 top-1 / 平均 NLL（读数）。</param>
/// <param name="ClosedLoopRatio">reference-102 闭环 R 分布摘要。</param>
/// <param name="Replicas">逐副本读数。</param>
/// <param name="ControlViolations">违规合计（应为 0）。</param>
/// <param name="Completed">完赛副本数（应为副本数）。</param>
/// <param name="P2cReferenceMedianRatio">P2-c 闭环 R 中位（对比用，取自 p2c-report.json）。</param>
/// <param name="Deviations">已知偏差与未实现项。</param>
public sealed record LearnedDaggerReport(
    string Schema,
    int Round,
    LearnedDaggerRoundOptions Options,
    string ExploreRule,
    LearnedDaggerBaselineCheck Baseline,
    IReadOnlyList<LearnedDaggerSetStats> ExploreSets,
    IReadOnlyList<LearnedDaggerAggregateCount> Aggregation,
    int VocabularyBase,
    int VocabularyAggregated,
    int AggregatedSamples,
    int DroppedLabelOutOfVocab,
    int ParameterCount,
    IReadOnlyList<double> EpochLoss,
    LearnedPolicyMetrics TrainMetrics,
    Pi0RatioSummary ClosedLoopRatio,
    IReadOnlyList<LearnedPolicyReplicaReading> Replicas,
    int ControlViolations,
    int Completed,
    double P2cReferenceMedianRatio,
    IReadOnlyList<string> Deviations);
