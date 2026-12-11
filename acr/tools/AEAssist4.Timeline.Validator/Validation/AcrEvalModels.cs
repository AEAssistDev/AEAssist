namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>单个职业评测场景跨种子聚合后的指标快照。</summary>
public sealed record AcrScenarioMetrics(
    string Job,
    string ScenarioId,
    string Mode,
    long DurationMs,
    long ActiveMs,
    IReadOnlyList<ulong> Seeds,
    double TotalPotency,
    double PotencyPerSec,
    double TotalRatedPotency,
    double RatedPotencyPerSec,
    double TotalExpectedDamage,
    double PartyBuffDamage,
    double TotalContribution,
    double ContributionPerSec,
    double SupportWindowShare,
    double GcdCastsPerMin,
    double GcdUptime,
    int FailedActionCount,
    IReadOnlyDictionary<string, double> JobMetrics,
    IReadOnlyDictionary<string, double> CastsPerMin);

/// <summary>全部评测场景的总均值汇总。</summary>
public sealed record AcrEvalAggregate(
    double MeanPotencyPerSec,
    double MeanRatedPotencyPerSec,
    double MeanContribution,
    double MeanContributionPerSec,
    double MeanSupportWindowShare,
    int TotalFailedActions,
    IReadOnlyDictionary<string, double> MeanJobMetrics);

/// <summary>相对基线报告的场景增量明细。</summary>
public sealed record AcrScenarioDelta(
    string ScenarioId,
    string Mode,
    double DeltaRatedPotencyPerSec,
    double DeltaContribution,
    double DeltaSupportWindowShare,
    IReadOnlyDictionary<string, double> DeltaJobMetrics);

/// <summary>相对基线报告的整体增量与退化检查。</summary>
public sealed record AcrEvalBaselineDiff(
    string BaselinePath,
    double DeltaRatedPotencyPerSec,
    double DeltaRatedPotencyPerSecPct,
    double DeltaContribution,
    double DeltaContributionPct,
    double DeltaSupportWindowShare,
    IReadOnlyDictionary<string, double> DeltaJobMetrics,
    IReadOnlyList<AcrScenarioDelta> ScenarioDeltas);

/// <summary><c>eval-acr</c> 跨职业综合评测报告。</summary>
public sealed record AcrEvalReport(
    string Job,
    string Tag,
    string AcrDirectory,
    IReadOnlyList<ulong> Seeds,
    AcrEvalAggregate Aggregate,
    IReadOnlyList<AcrScenarioMetrics> Scenarios,
    AcrEvalBaselineDiff? BaselineDiff);
