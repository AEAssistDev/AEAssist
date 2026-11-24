namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// beam 求解给出的一条决策：第几个 GCD 槽、落在什么时刻、打哪一发。
/// 计划按槽位序号对齐而不是按毫秒：真实回放与求解的绝对时刻会因动画锁与排队差几十毫秒。
/// </summary>
internal sealed record PriorityBeamDecision(
    int Epoch,
    // 求解时假设的落地时刻（毫秒）；回放不按它对齐，只用于报告。
    long AtMs,
    uint ActionId,
    // catalog key（报告里读的那一列）。
    string Key,
    // 决策那一刻的可观测状态桶（状态表按它索引）。
    PriorityStateBucket Bucket,
    bool IsGcd);

/// <summary>
/// 一次 beam 求解的结果：预测总额、逐槽位决策、搜索规模与状态索引表。
/// <see cref="PredictedTotal"/> 是模型口径的目标函数（整场期望伤害 + 期末 DoT 存量），
/// 与回放读数的 <c>PolicyExpectedDamage</c>（只含整场期望伤害）差一项期末存量。
/// </summary>
internal sealed record PriorityBeamResult(
    double PredictedTotal,
    double PredictedFightDamage,
    double PredictedDotStock,
    IReadOnlyList<PriorityBeamDecision> Decisions,
    // 桶 → 该桶下按模型边际期望排好序的 GCD 优先级。
    PriorityStateTable Table,
    int Width,
    int Epochs,
    int Branches);
