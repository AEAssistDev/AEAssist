namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 保真门的一条逐项对比：同一个来源（一个动作或一条 DoT）上，模型账与世界伤害账各记了多少发、多少威力、多少期望伤害。
/// 发行数与威力对不上说明模型漏了（或多算了）这个来源的规则；两者都对而 <see cref="ModelExpected"/> 仍有差，
/// 差就落在乘区（增伤/发动率/队伍窗）上。
/// </summary>
internal sealed record PriorityFidelityRow(
    // 来源的名字（动作 key 或 `status:1200` 这类状态名）。
    string Source,
    int ModelCount,
    int WorldCount,
    double ModelPotency,
    // 世界记的是 DoT 速度修正后的威力。
    double WorldPotency,
    double ModelExpected);

/// <summary>
/// 保真门的结果：模型加权威力对世界 <c>TotalWeightedPotency</c> 的相对误差，加上逐来源的账。
/// <see cref="RelativeError"/> 是验收判据本身（≤ 1 %）；达不到时看 <see cref="Rows"/> 里差得最大的那几行。
/// </summary>
internal sealed record PriorityFidelityComparison(
    // 模型算出来的整场加权威力（ledger Σ Potency × Multiplier）。
    double ModelTotal,
    // 世界的 `TotalWeightedPotency`。
    double WorldTotal,
    // (模型 − 世界) / 世界，口径是加权威力。
    double RelativeError,
    int ModelRows,
    int WorldRows,
    // 按 (时刻, 来源, 是否 DoT) 配对成功的行数。
    int PairedRows,
    IReadOnlyList<PriorityFidelityRow> Rows)
{
    /// <summary>1 % 的保真门。</summary>
    public const double Tolerance = 0.01d;

    /// <summary>这条读数过没过保真门。</summary>
    public bool Passed => Math.Abs(RelativeError) <= Tolerance;
}
