namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 保真门的一条逐项对比：同一个来源（一个动作或一条 DoT）上，模型账与世界伤害账各记了多少发、多少威力、多少期望伤害。
///
/// <para>
/// 发行数与威力对不上，说明模型漏了（或多算了）这个来源的某条施加/取档规则；
/// 两者都对而 <see cref="ModelExpected"/> 仍有差，差就落在乘区（增伤/发动率/队伍窗）上。
/// </para>
/// </summary>
internal sealed record PriorityFidelityRow(
    // 来源的名字（动作 key 或 `status:1200` 这类状态名）。
    string Source,
    // 模型账里的行数。
    int ModelCount,
    // 世界伤害账里的行数。
    int WorldCount,
    // 模型账里这些行的威力和。
    double ModelPotency,
    // 世界伤害账里这些行的威力和（世界记的是 DoT 速度修正后的威力）。
    double WorldPotency,
    // 模型账里这些行的期望伤害和。
    double ModelExpected);

/// <summary>
/// 保真门的结果：模型加权威力对世界 <c>TotalWeightedPotency</c> 的相对误差，加上逐来源的账。
///
/// <para>
/// <see cref="RelativeError"/> 是验收判据本身（≤ 1 %），不许用"基本一致"代替；
/// 达不到时看 <see cref="Rows"/> 里差得最大的那几行，那就是模型缺的机制。
/// </para>
/// </summary>
internal sealed record PriorityFidelityComparison(
    // 模型算出来的整场加权威力（ledger Σ Potency × Multiplier）。
    double ModelTotal,
    // 世界的 `TotalWeightedPotency`。
    double WorldTotal,
    // (模型 − 世界) / 世界，口径是加权威力。
    double RelativeError,
    // 模型账的行数。
    int ModelRows,
    // 世界伤害账的行数。
    int WorldRows,
    // 按 (时刻, 来源, 是否 DoT) 配对成功的行数。
    int PairedRows,
    // 逐来源的账（按模型期望伤害降序）。
    IReadOnlyList<PriorityFidelityRow> Rows)
{
    /// <summary>1 % 的保真门。</summary>
    public const double Tolerance = 0.01d;

    /// <summary>这条读数过没过保真门。</summary>
    public bool Passed => Math.Abs(RelativeError) <= Tolerance;
}
