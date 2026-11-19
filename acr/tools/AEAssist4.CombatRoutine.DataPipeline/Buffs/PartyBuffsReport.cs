namespace AEAssist4.CombatRoutine.DataPipeline.Buffs;

/// <summary>
/// 一组毫秒样本的分位数。定义是 nearest-rank（升序第 `ceil(percent/100 * n)` 个，1 起），
/// 与 `brd-kpi-v1` / `brd-fidelity-v1` 的口径一致：分位永远是观测到的真实起始毫秒，
/// 不做线性插值，评测侧取一个分位就等于取某一份 parse 的相位。
/// `n = 0` 时所有统计量为 null，不写 0。
/// </summary>
public sealed record PartyBuffDistribution(
    int N,
    long? Min,
    long? P10,
    long? P25,
    long? P50,
    long? P75,
    long? P90,
    long? Max);

/// <summary>
/// 一段 buff 持续时间的分布。`missingRemove` 是没等到 `removebuff`、在战斗结束时收口的 run 数；
/// 那些样本时长按 `fightEnd − apply` 计，仍进 `p50` 等统计量（标记可从 `perParse[].missingRemove` 追）。
/// </summary>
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

/// <summary>
/// 逐秒覆盖：从战斗开始铺 1 秒格，`counts[s]` 是"该秒内有这个 buff 的 parse 份数"。
/// 一个 run 与 `[s*1000, (s+1)*1000)` 有交集就算覆盖那一秒。数组长度 = 集内最长战斗的秒数。
/// </summary>
public sealed record PartyBuffOverlap(int ResolutionMs, IReadOnlyList<int> Counts);

/// <summary>
/// buff 来源 / 目标的职业分组：actor id 只在一份报告内唯一，跨 parse 直接按 id 汇总会把不同报告的
/// 不同玩家错误合并；所以按 `subType`（职业）汇总，`actorIds` 保留出现过的 id 供回溯。
/// `applications` / `parses` 是本节内的事件数与涉及份数。
/// </summary>
public sealed record PartyBuffActorRef(
    string SubType,
    IReadOnlyList<long> ActorIds,
    int Applications,
    int Parses);

/// <summary>
/// 一个 status id 的相位报告。同一个类型同时用于 `teammateBuffs[]` 与 `ownBuffs[]`，
/// 用 `section` 区分，避免消费方把"队友给的"和"自己给的"混在一起。
/// </summary>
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

/// <summary>机读警告；当前只有 `below-min-samples`（`n >= 10` 规则）。</summary>
public sealed record PartyBuffWarning(
    string Code,
    string Section,
    int StatusId,
    string Name,
    int N,
    string Detail);

/// <summary>一份 parse 的出处与规模；`events` 是已解码的事件数，方便复核成本。</summary>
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

/// <summary>
/// `data buffs` 的单场报告（schema `brd-party-buffs-v1`）：队友挂在自己身上的 buff 相位 +
/// 诗人自己的 buff 相位 + 归不了类的源。纯值，分析器只构造、不读文件；输出逐字节可复现。
/// </summary>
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

/// <summary>汇总里的低样本条目；`section` 区分队友 buff 与自己的 buff。</summary>
public sealed record PartyBuffSummaryWarning(int StatusId, string Name, string Section, int N);
