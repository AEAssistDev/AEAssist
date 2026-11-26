namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze opportunity` 的 JSON 根：周期/窗长/分母/可测下限/池判据与全部行。
/// 不含时间戳与机器相关字段，所以同一份动作表连跑两次得到逐字节相同的文件。
/// </summary>
internal sealed record OpportunityReport(
    string GeneratedBy,
    long CycleMs,
    long WindowMs,
    decimal CyclePotency,
    decimal MeasurementFloorPermille,
    string PoolBasis,
    IReadOnlyList<OpportunityRow> Rows);
