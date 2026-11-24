namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>配对报告里的一侧装配（`baseline=` / `candidate=`）：人读标签 + 两个指纹 + 可调面原值。</summary>
/// <param name="Hash">装配指纹（排班 + 容差 + 扣留规则）；<paramref name="Label"/> 不进指纹。</param>
/// <param name="ScheduleHash">排班指纹（与 `scenario-v1` 的 `scheduleHash` 同口径）。</param>
/// <param name="WeaveHold">被扣留的动作与生效条件；不扣留时是空数组。</param>
internal sealed record PairedAssemblyRow(
    string Label,
    string Hash,
    string ScheduleHash,
    long SongCutWeaveLeadMs,
    long BurstStepSkipGraceMs,
    IReadOnlyList<string> WeaveHold);

/// <summary>
/// 逐 parse 的一行：两侧读数与 Δ（Δ 一律是候选 − 基线，比值差与威力差各一份，有窗口再加窗口那一份）。
/// 窗口字段为 null = 没给 `--window`；<paramref name="Error"/> 非 null 则该行不参与统计。
/// </summary>
internal sealed record PairedReplicaRow(
    string Set,
    int Rank,
    double BaselineRatio,
    double CandidateRatio,
    double DeltaRatio,
    double BaselinePotency,
    double CandidatePotency,
    double DeltaPotency,
    double? BaselineWindowRatio,
    double? CandidateWindowRatio,
    double? DeltaWindowRatio,
    double? BaselineWindowPotency,
    double? CandidateWindowPotency,
    double? DeltaWindowPotency,
    string BaselineDecisionHash,
    string CandidateDecisionHash,
    int HoldRemovals,
    string? Error)
{
    /// <summary>
    /// C（尺子归因）的逐格 Δ：<c>action</c> 与 <c>window</c> 两个维度，候选 − 基线。
    /// <c>judge=none</c>：只作诊断，不进 <see cref="PairedSetRow"/> 的四个 Δ 摘要、不进符号检验、不进接受判据。
    /// 缺省空数组 = 不可评行（一侧报错 / 老报告没接这条账），不补 0。
    /// </summary>
    public IReadOnlyList<AttributionDelta> Attribution { get; init; } = [];
}

/// <summary>一集的配对摘要：四个 Δ 摘要 + 两侧中位 + 决策是否变动 + 逐 parse 原始行。</summary>
internal sealed record PairedSetRow(
    string Set,
    int Copies,
    int Reported,
    string Landscape,
    string? AxisFile,
    string? AxisHash,
    PairedDelta Ratio,
    PairedDelta Potency,
    PairedDelta? WindowRatio,
    PairedDelta? WindowPotency,
    int DecisionDiffered,
    double BaselineRatioMedian,
    double CandidateRatioMedian,
    double BaselineWindowRatioMedian,
    double CandidateWindowRatioMedian,
    IReadOnlyList<PairedReplicaRow> Replicas);

/// <summary>汇总行（`all`）：三集合并后重算的四个 Δ 摘要，不带逐 parse 行。</summary>
internal sealed record PairedAggregateRow(
    string Set,
    int Copies,
    int Reported,
    PairedDelta Ratio,
    PairedDelta Potency,
    PairedDelta? WindowRatio,
    PairedDelta? WindowPotency,
    int DecisionDiffered);

/// <summary>
/// `eval scenario --paired` 的报告（schema `paired-v1`）。
/// 与 `scenario-v1` 并列而不是塞进去：那份回答"这一版打多少"，这份回答"同一批 parse 上两侧差多少"；
/// 混在一张表里会让绝对读数与配对差共用一列，而两者的噪声完全不同。
/// </summary>
/// <param name="Schema">固定 `paired-v1`。</param>
/// <param name="WindowMs">窗口长度；null = 没有窗口读数。</param>
internal sealed record PairedReport(
    string Schema,
    string Command,
    PairedAssemblyRow Baseline,
    PairedAssemblyRow Candidate,
    string ConstraintProfile,
    long? WindowMs,
    ulong BootstrapSeed,
    int BootstrapResamples,
    IReadOnlyList<PairedSetRow> Sets,
    PairedAggregateRow AllSets,
    IReadOnlyList<string> Notes);
