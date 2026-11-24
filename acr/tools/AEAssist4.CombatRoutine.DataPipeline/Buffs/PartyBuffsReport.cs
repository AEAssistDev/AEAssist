namespace AEAssist4.CombatRoutine.DataPipeline.Buffs;

/// <summary>一组毫秒样本的分位：nearest-rank（观测值，不插值），与 `brd-kpi-v1` / `brd-fidelity-v1` 同口径；`n = 0` 时统计量为 null，不写 0。</summary>
public sealed record PartyBuffDistribution(
    int N,
    long? Min,
    long? P10,
    long? P25,
    long? P50,
    long? P75,
    long? P90,
    long? Max);

/// <summary>一段 buff 持续时间的分布。`missingRemove` 是没等到 `removebuff`、在战斗结束时收口的 run 数，这些样本按 `fightEnd − apply` 计。</summary>
public sealed record PartyBuffDurationDistribution(
    int N,
    long? Min,
    long? P10,
    long? P25,
    long? P50,
    long? P75,
    long? P90,
    long? Max,
    int MissingRemove);

/// <summary>逐秒覆盖：`counts[s]` 是该秒内有这个 buff 的 parse 份数；run 与 `[s*1000, (s+1)*1000)` 有交集即算覆盖，数组长度 = 集内最长战斗的秒数。</summary>
public sealed record PartyBuffOverlap(int ResolutionMs, IReadOnlyList<int> Counts);

/// <summary>buff 来源 / 目标的职业分组：actor id 只在一份报告内唯一，故按 `subType` 汇总、`actorIds` 保留供回溯；`applications` / `parses` 是本节的计数。</summary>
public sealed record PartyBuffActorRef(
    string SubType,
    IReadOnlyList<long> ActorIds,
    int Applications,
    int Parses);

/// <summary>一个 status id 的相位报告。同一类型同时用于 `teammateBuffs[]` 与 `ownBuffs[]`，用 `section` 区分"队友给的"与"自己给的"。</summary>
public sealed record PartyBuffStatusReport(
    int StatusId,
    string Name,
    string Section,
    bool PartyWide,
    IReadOnlyList<PartyBuffActorRef> Sources,
    IReadOnlyList<PartyBuffActorRef> Targets,
    int Applications,
    int Parses,
    PartyBuffDistribution FirstStarts,
    PartyBuffDistribution AllStarts,
    PartyBuffDurationDistribution Durations,
    PartyBuffOverlap Overlap,
    IReadOnlyList<PartyBuffParseRow> PerParse,
    string SampleWarning);

/// <summary>一份 parse 在该 status 上的读数：第一次挂上的偏移、application 次数、run 数与缺 remove 的 run 数。</summary>
public sealed record PartyBuffParseRow(
    string Id,
    int Rank,
    long? FirstApplyMs,
    bool FirstApplyRefresh,
    int Applications,
    int Runs,
    int MissingRemove);

/// <summary>归不了类的 buff 源。`reason` 取自 `PartyBuffsClassifier.Reasons`，`statuses` 按 status id 升序。</summary>
public sealed record PartyBuffUnknownSource(
    long SourceId,
    string Name,
    string SubType,
    string Reason,
    int Applications,
    IReadOnlyList<PartyBuffUnknownStatus> Statuses,
    IReadOnlyList<string> ParseIds);

/// <summary>未知源身上的一个 status：只报 id / 名字 / 次数，不并进 `teammateBuffs[]`。</summary>
public sealed record PartyBuffUnknownStatus(int StatusId, string Name, int Applications);

/// <summary>机读警告；当前只有 `below-min-samples`（`n >= 10`）。</summary>
public sealed record PartyBuffWarning(
    string Code,
    string Section,
    int StatusId,
    string Name,
    int N,
    string Detail);

/// <summary>一份 parse 的出处与规模。</summary>
public sealed record PartyBuffsParseSource(
    string Id,
    int Rank,
    string Cache,
    int BardActorId,
    long DurationMs,
    int Events);

/// <summary>参与相位的 parse 清单。</summary>
public sealed record PartyBuffsParseSummary(
    int N,
    IReadOnlyList<string> Ids,
    IReadOnlyList<PartyBuffsParseSource> Sources);

/// <summary>推导口径的机读说明；改口径必须同时升 schema 版本。</summary>
public sealed record PartyBuffsMethod(
    string Target,
    string Classification,
    string Starts,
    string Durations,
    string Overlap,
    string Quantile,
    string MinSamples);

/// <summary>`data buffs` 的单场报告（schema `brd-party-buffs-v1`）：队友 buff 相位、诗人自己的 buff 相位、归不了类的源。纯值；同一输入逐字节可复现。</summary>
public sealed record PartyBuffsReport(
    string Schema,
    string Fight,
    string Set,
    string GeneratedOn,
    int MinSamples,
    PartyBuffsParseSummary Parses,
    PartyBuffsMethod Method,
    IReadOnlyList<PartyBuffStatusReport> TeammateBuffs,
    IReadOnlyList<PartyBuffStatusReport> OwnBuffs,
    IReadOnlyList<PartyBuffUnknownSource> UnknownSources,
    IReadOnlyList<PartyBuffWarning> Warnings);

/// <summary>`summary.json` 的汇总（schema `brd-party-buffs-summary-v1`），每个 set/fight 一行。</summary>
public sealed record PartyBuffsSummaryReport(
    string Schema,
    string GeneratedOn,
    IReadOnlyList<PartyBuffsSummaryRow> Sets);

/// <summary>汇总行：计数与低于 n=10 的 status 清单，CI 只读它也能判样本是否够。</summary>
public sealed record PartyBuffsSummaryRow(
    string Set,
    string Fight,
    int Parses,
    int TeammateStatuses,
    int OwnStatuses,
    int UnknownSources,
    int TeammateApplications,
    int OwnApplications,
    IReadOnlyList<PartyBuffSummaryWarning> BelowMinSamples);

/// <summary>汇总里的低样本条目；`section` 区分队友 buff 与自己给的 buff。</summary>
public sealed record PartyBuffSummaryWarning(int StatusId, string Name, string Section, int N);
