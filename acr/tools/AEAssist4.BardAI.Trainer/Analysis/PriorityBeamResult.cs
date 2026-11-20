namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// beam 求解给出的一条决策：第几个 GCD 槽、落在什么时刻、打哪一发。
///
/// <para>
/// 计划按**槽位序号**给（而不是按毫秒查表）：真实回放的第 n 发 GCD 与求解时的第 n 个槽位是同一件事，
/// 两边的绝对时刻会因动画锁与排队差几十毫秒，按序号对齐才不会把一次决策错配到别的槽位上。
/// </para>
/// </summary>
internal sealed record PriorityBeamDecision(
    // 第几个 GCD 槽（0 起）。
    int Epoch,
    // 求解时假设的落地时刻（毫秒）；回放不按它对齐，只用于报告。
    long AtMs,
    // 技能表 id。
    uint ActionId,
    // catalog key（报告里读的那一列）。
    string Key,
    // 决策那一刻的可观测状态桶（状态表就是按它索引的）。
    PriorityStateBucket Bucket,
    // 这条动作是不是 GCD 车道上的（状态表按车道分表）。
    bool IsGcd);

/// <summary>
/// 一次 beam 求解的结果：预测总额、逐槽位决策、以及这次搜索的规模（宽度/槽数/分支数）。
///
/// <para>
/// <see cref="PredictedTotal"/> 是模型口径的目标函数（整场期望伤害 + 期末 DoT 存量），
/// 与回放读数里的 <c>PolicyExpectedDamage</c> 不是同一个量：后者只含整场期望伤害。
/// 报告里两个数都列，差的那一项就是期末存量。
/// </para>
/// </summary>
internal sealed record PriorityBeamResult(
    double PredictedTotal,
    double PredictedFightDamage,
    double PredictedDotStock,
    IReadOnlyList<PriorityBeamDecision> Decisions,
    // 状态索引形态：桶 → 该桶下按模型边际期望排好序的 GCD 优先级。
    PriorityStateTable Table,
    int Width,
    int Epochs,
    int Branches);
