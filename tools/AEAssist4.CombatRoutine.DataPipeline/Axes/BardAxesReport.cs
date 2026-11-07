namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// `data axes` 的机读报告（schema `brd-axes-v1`）：一场战斗的逐秒机器共识轴 + 与人工轴 / 单 parse 草稿的对比。
/// 纯值记录：分析器只构造、不读文件；字段顺序就是 JSON 顺序，输出必须逐字节可复现。
/// </summary>
public sealed record BardAxesReport(
    string Schema,
    string Fight,
    string Set,
    string GeneratedOn,
    int ResolutionMs,
    double Confidence,
    BardAxesParseSummary Parses,
    BardAxesMethod Method,
    IReadOnlyList<BardAxesSecond> Seconds,
    BardAxesConsensus Consensus,
    IReadOnlyList<BardAxesUnresolved> Unresolved,
    BardAxesComparison Comparison,
    BardAxesGate Gate);

/// <summary>参与共识的 parse 清单：`n` 是实际使用的份数，`ids` 是 `report/fight`，`sources` 留下缓存与诗人 actor。</summary>
public sealed record BardAxesParseSummary(
    int N,
    IReadOnlyList<string> Ids,
    IReadOnlyList<BardAxesParseSource> Sources);

/// <summary>一份 parse 的出处：缓存相对路径、序列 rank、诗人与 boss actor、时长、身份命中率。</summary>
public sealed record BardAxesParseSource(
    string Id,
    int Rank,
    string Cache,
    int BardActorId,
    IReadOnlyList<long> BossActorIds,
    long DurationMs,
    double IdentityHitRate,
    int TargetabilityEvents,
    int OpenEndedTargetability);

/// <summary>推导口径的机读说明（写进报告，避免读者猜边界是怎么量化的）。</summary>
public sealed record BardAxesMethod(
    string BossActorSource,
    string Grid,
    string InitialTargetability,
    string Stop,
    string Voting,
    string Windows);

/// <summary>
/// 一个 1 秒格的事实与投票。`*Resolved=false` 表示该事实低于置信度或覆盖不足，
/// 值仍保留多数派的读数，但窗口/门不采信它。
/// </summary>
public sealed record BardAxesSecond(
    long StartMs,
    int Voters,
    bool Targetable,
    int TargetableVotes,
    double TargetableConfidence,
    bool TargetableResolved,
    int TargetCount,
    int TargetCountVotes,
    double TargetCountConfidence,
    bool TargetCountResolved,
    bool Stop,
    int StopVotes,
    double StopConfidence,
    bool StopResolved,
    bool Resolved);

/// <summary>三类共识窗口；边界是 1 秒网格上的毫秒值，`seconds` 是窗宽（含被桥接的 1 秒洞）。</summary>
public sealed record BardAxesConsensus(
    IReadOnlyList<BardAxesWindow> UntargetableWindows,
    IReadOnlyList<BardAxesTargetCountWindow> TargetCountWindows,
    IReadOnlyList<BardAxesWindow> StopWindows);

/// <summary>布尔事实的窗口：`confidence` 取窗内最低的胜方得票率，`minVoters` 取窗内最低覆盖。</summary>
public sealed record BardAxesWindow(long StartMs, long EndMs, int Seconds, int MinVoters, double Confidence);

/// <summary>多目标窗口：`targetCount` 取窗内最大的共识目标数（≥2）。</summary>
public sealed record BardAxesTargetCountWindow(
    long StartMs,
    long EndMs,
    int Seconds,
    int TargetCount,
    int MinVoters,
    double Confidence);

/// <summary>低于置信度或覆盖不足的秒；`votes` 是写成 `value` 的票，`otherVotes` 是其余票。</summary>
public sealed record BardAxesUnresolved(
    long StartMs,
    string Fact,
    int Value,
    int Votes,
    int OtherVotes,
    int Voters,
    double Confidence,
    string Reason);

/// <summary>毫秒区间；用于人工轴 / 草稿的窗口列表。</summary>
public sealed record BardAxesSpan(long StartMs, long EndMs);

/// <summary>机器轴与人工轴的对比；`manualStatus` 区分「有人工窗」「人工无窗」「文件缺失」。</summary>
public sealed record BardAxesComparison(
    string ManualSource,
    string ManualStatus,
    long ManualLengthMs,
    IReadOnlyList<BardAxesSpan> ManualUntargetableWindows,
    IReadOnlyList<BardAxesSpan> ManualTargetableWindows,
    IReadOnlyList<BardAxesWindowMatch> Matched,
    IReadOnlyList<BardAxesUnmatched> Unmatched,
    BardAxesDraftComparison Draft);

/// <summary>一个人工窗的配对结果。`matched` 只在起止都 ≤1000 ms 时为真；`category` 给失败原因。</summary>
public sealed record BardAxesWindowMatch(
    long ManualStart,
    long ManualEnd,
    long? MachineStart,
    long? MachineEnd,
    long? DStart,
    long? DEnd,
    bool Matched,
    string Category);

/// <summary>没有配上的窗口（`side` = `manual` / `machine`）与它的分类、是否可解释。</summary>
public sealed record BardAxesUnmatched(
    string Side,
    long StartMs,
    long EndMs,
    string Category,
    bool Explained,
    string Detail);

/// <summary>单 parse 草稿的对比；`status` ∈ `absent` / `explained` / `unexplained`。</summary>
public sealed record BardAxesDraftComparison(
    string? Source,
    string Status,
    IReadOnlyList<BardAxesSpan> Windows,
    IReadOnlyList<BardAxesDraftDiff> Diffs);

/// <summary>草稿与共识的一条差异；任一侧缺失时对应字段为 null。</summary>
public sealed record BardAxesDraftDiff(
    long? DraftStart,
    long? DraftEnd,
    long? ConsensusStart,
    long? ConsensusEnd,
    long? DStart,
    long? DEnd,
    string Category,
    bool Explained,
    string Detail);

/// <summary>
/// 门：人工轴复现与草稿差异可解释分开记录；`exitCode` 只反映本报告是否放行。
/// `no-baseline` 是人工轴没有该类窗口时的显式状态，不是失败。
/// </summary>
public sealed record BardAxesGate(
    string Status,
    int ExitCode,
    string C1Status,
    string DraftStatus,
    string Reason,
    int MatchedWindows,
    int MatchedWithinTolerance,
    int UnexplainedUnmatched,
    int ExplainedUnmatched);

/// <summary>`summary.json` 的汇总：一次运行里每个 set/fight 一行，按 set 名排序。</summary>
public sealed record BardAxesSummaryReport(
    string Schema,
    string GeneratedOn,
    IReadOnlyList<BardAxesSummaryRow> Sets);

/// <summary>汇总行：门状态与窗口计数，足够 CI 只读 summary 判红。</summary>
public sealed record BardAxesSummaryRow(
    string Set,
    string Fight,
    int Parses,
    int Seconds,
    int UntargetableWindows,
    int TargetCountWindows,
    int StopWindows,
    int ManualWindows,
    int Matched,
    int MatchedWithinTolerance,
    int UnmatchedMachine,
    int UnmatchedManual,
    int UnexplainedUnmatched,
    int UnresolvedSeconds,
    string Gate,
    int ExitCode);
