namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>丢弃样本的一个分桶（按标签候选或集）：计数与该桶内 max-regret 的中位。</summary>
/// <param name="Label">分桶名。</param>
/// <param name="Count">行数。</param>
/// <param name="MedianMaxRegret">该桶内 max(regret) 的中位。</param>
public sealed record P2DiagBucket(string Label, int Count, double MedianMaxRegret);

/// <summary>Q4 词表重建读数：词表 base→aggregated 的增量、被丢样本的数量与分布、与 round1-model 词表的核对。</summary>
/// <param name="BaseVocabCount">P2-c 基础词表大小（由 ref+101 Kept 构成）。</param>
/// <param name="AggVocabCount">聚合后词表大小（P2-d 应为 62）。</param>
/// <param name="AddedKeys">聚合词表相对基础词表新增的键。</param>
/// <param name="AggRows">聚合训练行数（两训练集 Kept 之和）。</param>
/// <param name="Dropped">最优候选不在聚合词表内而丢弃的行数（P2-d 应为 127）。</param>
/// <param name="DroppedBySet">各集丢弃数。</param>
/// <param name="DroppedByBestLabel">丢弃行的最优候选分桶（按标签降序）。</param>
/// <param name="DroppedMaxRegretMedian">丢弃行 max(regret) 中位。</param>
/// <param name="DroppedMaxRegretP90">丢弃行 max(regret) p90。</param>
/// <param name="DroppedMaxRegretMean">丢弃行 max(regret) 均值。</param>
/// <param name="KeptMaxRegretMedian">保留行 max(regret) 中位（对照）。</param>
/// <param name="KeptMaxRegretP90">保留行 max(regret) p90（对照）。</param>
/// <param name="KeptMaxRegretMean">保留行 max(regret) 均值（对照）。</param>
/// <param name="VocabMatchesRound1">重建的聚合词表键序列是否与 round1-model.json 的 VocabularyKeys 逐项相同。</param>
public sealed record P2DiagDropSummary(
    int BaseVocabCount,
    int AggVocabCount,
    IReadOnlyList<string> AddedKeys,
    int AggRows,
    int Dropped,
    IReadOnlyList<P2DiagBucket> DroppedByBestSet,
    IReadOnlyList<P2DiagBucket> DroppedByBestLabel,
    double DroppedMaxRegretMedian,
    double DroppedMaxRegretP90,
    double DroppedMaxRegretMean,
    double KeptMaxRegretMedian,
    double KeptMaxRegretP90,
    double KeptMaxRegretMean,
    bool VocabMatchesRound1);
