namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// DoT 宽限探针结果。`Raw*` 以施放时刻 − 到期时刻折算，`Landing*` 以（施放 + 结算延迟）− 到期折算；
/// 下界 = 成功样本（到期后仍刷新成功）的最大 gap，上界 = 失败样本的最小 gap；只计 gap &gt; 0 的样本。
/// </summary>
public sealed record DotGraceProbe(
    int Casts,
    int Excluded,
    int Samples,
    int Successes,
    int Failures,
    int ActiveInconsistent,
    double? LatencyMs,
    int LatencySamples,
    double? RawLowerMs,
    double? RawUpperMs,
    double? LandingLowerMs,
    double? LandingUpperMs,
    IReadOnlyList<double> SuccessLandingGaps,
    IReadOnlyList<double> FailureLandingGaps,
    IReadOnlyList<double> SuccessRawGaps,
    IReadOnlyList<double> FailureRawGaps);
