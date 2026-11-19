namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// 单个倍率因子的分层探针结果：`Implied` 为层内 开/关 中位比的加权中位，`Strata` 为参与的层数，
/// `OnMedian`/`OffMedian` 为未分层的开/关中位（只作参考）。
/// </summary>
public sealed record MultiplierProbe(
    string Id,
    string Factor,
    double? Expected,
    double? Implied,
    int Strata,
    int OnSamples,
    int OffSamples,
    double? OnMedian,
    double? OffMedian);
