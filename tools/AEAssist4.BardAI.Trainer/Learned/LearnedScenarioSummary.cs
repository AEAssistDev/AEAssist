namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 一批场景的统计摘要（写入 `artifacts/reports/scenarios/d6-summary.json`）。单位：毫秒，除非字段名另注。
/// </summary>
/// <param name="Generator">生成器标识与计划引用。</param>
/// <param name="Scenarios">场景数。</param>
/// <param name="FirstSeed">首个种子。</param>
/// <param name="LastSeed">末个种子（连续区间 FirstSeed..LastSeed）。</param>
/// <param name="FallbackRatio">fallback 场景占比（H5 目标 25%）。</param>
/// <param name="TargetCountHistogram">目标数直方图（键 "1"/"2"）。</param>
/// <param name="PrimarySpawnDelayedShare">主目标延迟出现的场景占比。</param>
/// <param name="PartialTargetableShare">带可选中区段的目标占全部目标的比例。</param>
/// <param name="TwoTargetBlacklistShare">双目标场景中带黑名单的比例。</param>
/// <param name="KnownHorizonFullShare">策略完整已知时间轴（无 permitUntil 截断）的场景占比。</param>
/// <param name="LengthMs">战斗长度分布。</param>
/// <param name="SecondaryLifetimeMs">小怪寿命分布（仅有消失时刻的目标）。</param>
/// <param name="TargetableIntervalMs">可选中区段长度分布。</param>
/// <param name="ForbiddenCount">每场 Forbidden 段数分布（直方图键即段数）。</param>
/// <param name="ForbiddenSegmentMs">Forbidden 段长度分布。</param>
/// <param name="WindowStartOffsetMs">窗口起点偏移分布。</param>
/// <param name="FallbackBurstCount">fallback 场景的爆发次数分布（仅 fallback 场景计入）。</param>
public sealed record LearnedScenarioSummary(
    string Generator,
    int Scenarios,
    ulong FirstSeed,
    ulong LastSeed,
    double FallbackRatio,
    IReadOnlyDictionary<string, int> TargetCountHistogram,
    double PrimarySpawnDelayedShare,
    double PartialTargetableShare,
    double TwoTargetBlacklistShare,
    double KnownHorizonFullShare,
    LearnedScenarioDistribution LengthMs,
    LearnedScenarioDistribution SecondaryLifetimeMs,
    LearnedScenarioDistribution TargetableIntervalMs,
    LearnedScenarioDistribution ForbiddenCount,
    LearnedScenarioDistribution ForbiddenSegmentMs,
    LearnedScenarioDistribution WindowStartOffsetMs,
    LearnedScenarioDistribution FallbackBurstCount);
