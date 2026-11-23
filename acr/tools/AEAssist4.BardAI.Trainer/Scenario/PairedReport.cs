namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>配对报告里的一侧装配（`baseline=` / `candidate=`）：人读标签 + 两个指纹 + 可调面原值。</summary>
/// <param name="Label">人读标签（不进指纹）。</param>
/// <param name="Hash">装配指纹（排班 + 容差 + 扣留规则）。</param>
/// <param name="ScheduleHash">排班指纹（与 `scenario-v1` 的 `scheduleHash` 同口径）。</param>
/// <param name="SongCutWeaveLeadMs">切歌织入余量。</param>
/// <param name="BurstStepSkipGraceMs">排班项过期宽限。</param>
/// <param name="WeaveHold">被扣留的动作与生效条件；不扣留时是空数组。</param>
internal sealed record PairedAssemblyRow(
    string Label,
    string Hash,
    string ScheduleHash,
    long SongCutWeaveLeadMs,
    long BurstStepSkipGraceMs,
    IReadOnlyList<string> WeaveHold);

/// <summary>逐 parse 的一行：两侧读数与 Δ（比值差与威力差各一份，有窗口再加窗口那一份）。</summary>
/// <param name="Set">集名。</param>
/// <param name="Rank">副本 Rank（配对键）。</param>
/// <param name="BaselineRatio">基线整场比值。</param>
/// <param name="CandidateRatio">候选整场比值。</param>
/// <param name="DeltaRatio">候选 − 基线。</param>
/// <param name="BaselinePotency">基线整场威力。</param>
/// <param name="CandidatePotency">候选整场威力。</param>
/// <param name="DeltaPotency">候选 − 基线。</param>
/// <param name="BaselineWindowRatio">基线窗口比值（没给 `--window` 时为 null）。</param>
/// <param name="CandidateWindowRatio">候选窗口比值。</param>
/// <param name="DeltaWindowRatio">窗口比值差。</param>
/// <param name="BaselineWindowPotency">基线窗口威力。</param>
/// <param name="CandidateWindowPotency">候选窗口威力。</param>
/// <param name="DeltaWindowPotency">窗口威力差。</param>
/// <param name="BaselineDecisionHash">基线决策序列哈希（十六进制）。</param>
/// <param name="CandidateDecisionHash">候选决策序列哈希。</param>
/// <param name="HoldRemovals">候选侧被扣留剔掉的候选条数。</param>
/// <param name="Error">任一侧报错时的错误文本；null = 参与统计。</param>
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
/// <param name="Set">集名。</param>
/// <param name="Copies">请求的副本数。</param>
/// <param name="Reported">真正参与统计的配对数（两侧都没报错）。</param>
/// <param name="Landscape">尺子名（`free` / boss id）。</param>
/// <param name="AxisFile">轴文件。</param>
/// <param name="AxisHash">轴文件内容 SHA-256。</param>
/// <param name="Ratio">整场比值差的摘要。</param>
/// <param name="Potency">整场威力差的摘要。</param>
/// <param name="WindowRatio">窗口比值差的摘要（没给 `--window` 时 null）。</param>
/// <param name="WindowPotency">窗口威力差的摘要。</param>
/// <param name="DecisionDiffered">决策序列与基线不同的 parse 数。</param>
/// <param name="BaselineRatioMedian">基线整场比值中位。</param>
/// <param name="CandidateRatioMedian">候选整场比值中位。</param>
/// <param name="BaselineWindowRatioMedian">基线窗口比值中位。</param>
/// <param name="CandidateWindowRatioMedian">候选窗口比值中位。</param>
/// <param name="Replicas">逐 parse 行。</param>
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
/// <param name="Set">固定为 `all`。</param>
/// <param name="Copies">请求的副本总数（三集合计）。</param>
/// <param name="Reported">参与统计的配对总数。</param>
/// <param name="Ratio">整场比值差的摘要。</param>
/// <param name="Potency">整场威力差的摘要。</param>
/// <param name="WindowRatio">窗口比值差的摘要。</param>
/// <param name="WindowPotency">窗口威力差的摘要。</param>
/// <param name="DecisionDiffered">决策变动的 parse 数。</param>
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
///
/// <para>
/// 与 `scenario-v1` 并列而不是塞进去：那份报告回答"这一版打多少"，这份回答"同一批 parse 上
/// 两侧差多少"。混在一张表里会让"绝对读数"和"配对差"共用一列，而这两者的噪声完全不同。
/// </para>
/// </summary>
/// <param name="Schema">固定 `paired-v1`。</param>
/// <param name="Command">重建这次配对所需的命令行。</param>
/// <param name="Baseline">基线装配。</param>
/// <param name="Candidate">候选装配。</param>
/// <param name="ConstraintProfile">约束档。</param>
/// <param name="WindowMs">窗口长度；null = 没有窗口读数。</param>
/// <param name="BootstrapSeed">bootstrap 种子。</param>
/// <param name="BootstrapResamples">bootstrap 次数。</param>
/// <param name="Sets">逐集摘要（含逐 parse 行）。</param>
/// <param name="AllSets">三集合并摘要。</param>
/// <param name="Notes">判据与注意事项。</param>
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
