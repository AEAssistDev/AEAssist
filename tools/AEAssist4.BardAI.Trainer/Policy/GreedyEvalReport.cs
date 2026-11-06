using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>单集闭环汇总：副本数、R 的中位与 bootstrap 上下界、控制违规与完成数、NONE 次数。</summary>
public sealed record GreedySetSummary(
    string Set,
    int Copies,
    double Median,
    double LowerOneSided95,
    double UpperOneSided95,
    int ControlViolations,
    int Completed,
    int NoneChoices,
    IReadOnlyList<GreedyReplicaReading> Replicas);

/// <summary>按动作（或 DoT）汇总的施放次数与威力：策略 vs 参考。</summary>
public sealed record GreedyActionRow(
    string Action,
    bool IsDot,
    int PolicyCasts,
    int ReferenceCasts,
    double PolicyPotency,
    double ReferencePotency,
    double PotencyDelta);

/// <summary>贪心基线报告（artifacts/reports/greedy-baseline/greedy-report.json）。</summary>
public sealed record GreedyEvalReport(
    string Schema,
    string Policy,
    string AoeMode,
    string AoeNote,
    int BootstrapResamples,
    ulong BootstrapSeed,
    IReadOnlyList<GreedySetSummary> Sets,
    IReadOnlyList<GreedyActionRow> HeldOutActionTable,
    IReadOnlyList<string> Deviations);
