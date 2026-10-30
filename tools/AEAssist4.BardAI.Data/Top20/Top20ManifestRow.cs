namespace AEAssist4.BardAI.Data.Top20;

/// <summary>
/// 清单里的一行 = 一份被纳入的 parse。身份、主张、缓存证据、环境哈希、观测量（含 knownness）与事件摘要分开记：
/// 任何一项缺证据都必须留 `unknown` + reason，而不是补 0。
/// </summary>
public sealed record Top20ManifestRow(
    Top20ParseIdentity Identity,
    Top20FightFacts Fight,
    string ReportGroup,
    string PlayerGroup,
    string PlayerGroupKnownness,
    string Split,
    int SplitBucket,
    Top20CacheEvidence Cache,
    Top20Environment Environment,
    IReadOnlyList<Top20Observation> Observations,
    Top20EventDigest Digest);

/// <summary>parse 身份：`parseId` 形如 `&lt;set&gt;:&lt;rank&gt;:&lt;report&gt;:f&lt;fight&gt;`，跨报告唯一。</summary>
public sealed record Top20ParseIdentity(
    string ParseId,
    string Set,
    string FightName,
    int Rank,
    string Report,
    int FightId,
    long BardActorId,
    string? Player);

/// <summary>日志自己声明的时间事实与副本身份；encounter/zone/patch 的 knownness 说明它们只是文件声明。</summary>
public sealed record Top20FightFacts(
    long StartTimeMs,
    long DurationMs,
    bool Kill,
    Top20DeclaredInt Encounter,
    Top20DeclaredInt Zone,
    Top20DeclaredText Patch);

/// <summary>缓存证据：选中了哪份目录、动作序列命中率、meta 声称的事件数 vs 实际行数、被消费文件的哈希、全部候选。</summary>
public sealed record Top20CacheEvidence(
    string CachePath,
    double IdentityHitRate,
    int MetaEventCount,
    int ActualEventCount,
    bool EventCountMatches,
    IReadOnlyList<Top20SourceFile> SourceFiles,
    IReadOnlyList<Top20CacheCandidate> Candidates);

/// <summary>同一 `(report, fight)` 的一份候选缓存；`selected` 标出审计用了哪份。</summary>
public sealed record Top20CacheCandidate(
    string Path,
    double IdentityHitRate,
    int MetaBardActorId,
    bool Selected);

/// <summary>
/// 一次 parse 的外生环境：哈希、完备度、缺项，以及逐维度的 `WorldFacts` / `PolicyForecast` 分栏。
/// 分栏是硬要求（§3.4）：世界知道整场轨迹，规划器在线时只该拿到真实可取得的那一份；
/// 把两者混成一个字段，就会让"已知轴条件"被当成默认实战条件。
/// </summary>
public sealed record Top20Environment(
    string Hash,
    string Completeness,
    IReadOnlyList<string> Missing,
    Top20WorldFacts WorldFacts,
    Top20PolicyForecast PolicyForecast);

/// <summary>
/// 世界侧事实：真的发生过的外生输入。规划器在决策时**看不到**这些（除了已经揭示的部分）。
/// 每一维都带 `knownness`，`unknown` 时不许填默认值——那是把"没记录"读成"没有"。
/// </summary>
public sealed record Top20WorldFacts(
    Top20DeclaredText FightStart,
    Top20DeclaredInt DurationMs,
    Top20DeclaredInt BossActorId,
    IReadOnlyList<Top20TargetabilityWindow> Targetability,
    IReadOnlyList<Top20GeometryAggregate> Geometry,
    IReadOnlyList<Top20BuffWindow> PartyBuffs,
    IReadOnlyList<Top20ItemUse> ItemUses,
    IReadOnlyList<Top20DeathEvent> Deaths,
    Top20DeclaredText PrePullSource);

/// <summary>
/// 规划器实际能拿到的那一份：只有战斗内真实揭示的时间轴与已发生状态，不含未来队友 buff / 精确击杀点。
/// 现在它与 `WorldFacts` 的差异就是"可选中窗口"与"队友增益窗口"是否已揭示——R2 接入在线规划时按同一张表对照。
/// </summary>
public sealed record Top20PolicyForecast(
    string Timeline,
    IReadOnlyList<string> Revealed,
    IReadOnlyList<string> Withheld);

/// <summary>一条可选中窗口：从 `FromMs` 起目标能不能被选中。首条之前按"能"处理，但理由要写明。</summary>
public sealed record Top20TargetabilityWindow(long FromMs, bool Targetable, string Basis);

/// <summary>一条队友增益窗口：谁在什么时间给诗人上了什么，持续多久。`0` 或空表示日志没给时长。</summary>
public sealed record Top20BuffWindow(long FromMs, long ToMs, long SourceId, uint AbilityId, string Kind);

/// <summary>
/// 一类观测量。`values` 只在 known / declared 时出现；`unknown` 必须为空并给 reason。
/// 单位写在 `unit`，不靠字段名暗示。
/// </summary>
public sealed record Top20Observation(
    string Key,
    string Knownness,
    string? Source,
    string? Reason,
    string? Unit,
    IReadOnlyDictionary<string, double>? Values,
    IReadOnlyList<Top20Aura>? Auras);

/// <summary>开打前的一条 aura（食物 / 队友 buff）：写清来源 actor、ability 与层数。</summary>
public sealed record Top20Aura(long SourceId, uint AbilityId, string Name, int Stacks);

/// <summary>事件流摘要：类型计数、时间范围、诗人施法/伤害事件数、Boss actor 与 combatantinfo 是否存在。</summary>
public sealed record Top20EventDigest(
    int Lines,
    IReadOnlyList<Top20TypeCount> Types,
    long FirstTimestampMs,
    long LastTimestampMs,
    int ActorCount,
    IReadOnlyList<long> BossActorIds,
    int BardCastEvents,
    int BardDamageEvents,
    bool CombatantInfoPresent);

/// <summary>事件类型计数（按类型名排序，保证两跑逐字节一致）。</summary>
public sealed record Top20TypeCount(string Type, int Count);
