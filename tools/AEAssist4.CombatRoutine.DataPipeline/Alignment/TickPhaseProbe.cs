namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// 3 s 全局跳伤相位探针结果：`PhaseDiffsMs` 为同一目标上烈毒咬与狂风蚀箭的圆均值相位差（0–1500 ms）；
/// `Resultants` 为每条 DoT 在每个目标上的圆集中度 R；`CadenceOnGrid/CadenceTotal` 为相邻跳伤间隔落在 3000 ms 整数倍 ±50 ms 的比例；
/// `FirstTickDelaysMs` 为施加/刷新到第一跳的间隔（≤ 6 s 才计）。
/// </summary>
public sealed record TickPhaseProbe(
    IReadOnlyList<double> PhaseDiffsMs,
    IReadOnlyList<double> Resultants,
    int CadenceTotal,
    int CadenceOnGrid,
    IReadOnlyList<double> FirstTickDelaysMs);
