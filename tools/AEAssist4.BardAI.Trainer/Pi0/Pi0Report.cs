namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>常量快照（写进报告，便于复现）。种子以十六进制字符串记录。</summary>
public sealed record Pi0ConstantsSnapshot(
    int StepMs,
    int SlotMs,
    int DefaultLabelN,
    int SensitivityLabelN,
    int Epochs,
    double LearningRate,
    int BatchSize,
    double L2,
    string ProcSeed,
    string TrainSeed,
    string SplitSeed,
    string BootstrapSeed,
    int BootstrapResamples,
    int ParseTrainPercent);

/// <summary>单参考集的数据集统计。</summary>
public sealed record Pi0SetStats(
    string Set,
    int Parses,
    int GcdPoints,
    int OgcdPoints,
    int OgcdNonePoints,
    int GcdAnchors,
    int ForcedGcd,
    int ForcedOgcd);

/// <summary>一次留出读数（top-1 与平均 NLL 只是读数，不是验收）。</summary>
public sealed record Pi0HoldoutReading(string Name, int TrainPoints, int ValidationPoints, double Top1, double MeanNll);

/// <summary>闭环一副本读数：π₀ 威力 / 同副本参考威力。</summary>
public sealed record Pi0ReplicaReading(
    string Set,
    int Rank,
    long DurationMs,
    double ReferencePotency,
    double Pi0Potency,
    double Ratio,
    int GcdSubmissions,
    int OgcdSubmissions,
    int ControlViolations,
    int NoneChoices,
    bool Completed,
    string? Error);

/// <summary>按动作的威力差（参考 − π₀，reference-102 闭环 20 副本求和）。Name 为 BardAction 键或 DoT 状态 id。</summary>
public sealed record Pi0ActionGap(string Name, uint ActionOrStatusId, double ReferencePotency, double Pi0Potency);

/// <summary>selection 场景的合法性读数（完赛、违规）。威力只作参考，不是比值（selection 无逐场参考）。</summary>
public sealed record Pi0SelectionReading(
    string Scenario,
    bool Completed,
    int GcdSubmissions,
    int OgcdSubmissions,
    int ControlViolations,
    double Potency,
    int NoneChoices,
    string? Error);

/// <summary>π₀ 报告根。</summary>
public sealed record Pi0Report(
    string Schema,
    Pi0ConstantsSnapshot Constants,
    int Classes,
    int Features,
    int ParameterCount,
    int DecisionPointsN1,
    int DecisionPointsN3,
    IReadOnlyList<Pi0SetStats> Datasets,
    Pi0HoldoutReading BossHoldoutN1,
    Pi0HoldoutReading BossHoldoutN3,
    Pi0HoldoutReading ParseHoldoutN1,
    Pi0RatioSummary ClosedLoopRatio,
    IReadOnlyList<Pi0ReplicaReading> Replicas,
    IReadOnlyList<Pi0ActionGap> GapByAction,
    IReadOnlyList<Pi0SelectionReading> Selection,
    int ControlViolations,
    string KpiStatus,
    string Verdict,
    string? FailureReason,
    IReadOnlyList<string> Deviations);
