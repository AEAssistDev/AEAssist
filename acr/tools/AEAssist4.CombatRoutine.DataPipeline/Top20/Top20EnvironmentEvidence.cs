namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 原始证据：一次缓存扫描顺带解出来的、够不够组装 <see cref="Top20Environment"/> 的那几类事件。
/// 只放日志里直接读到的东西，不做解读；窗口合并与归类在 <see cref="Top20EnvironmentBuilder"/> 里做。
/// </summary>
public sealed record Top20EnvironmentEvidence(
    IReadOnlyList<Top20TargetableChange> Targetability,
    IReadOnlyList<Top20GeometryAggregate> Geometry,
    IReadOnlyList<Top20BuffChange> PartyBuffs,
    IReadOnlyList<Top20ItemUse> ItemUses,
    IReadOnlyList<Top20DeathEvent> Deaths)
{
    /// <summary>空证据：缓存里什么也没读到时用它，绝不拿"没有"装作"零"。</summary>
    public static Top20EnvironmentEvidence Empty { get; } = new([], [], [], [], []);
}

/// <summary>
/// 一条 `targetabilityupdate`：某个 actor 在 `<see cref="AtMs"/>` 变成可选中 / 不可选中。
/// 这是日志里唯一能证明"它当时真的不能打"的证据；没有它不代表一直能打，只代表没记录。
/// </summary>
public sealed record Top20TargetableChange(long AtMs, long ActorId, bool Targetable);

/// <summary>
/// 一个 actor 的位置包络：`cast` 的 `sourceResources` / `targetResources` 里带的 `(x, y)`。
/// 存包络而非全部样本（全量会把清单撑到几十 MB）；`samples` 说明背后有多少点，`facing` 是整数度、只记首末两次。
/// </summary>
public sealed record Top20GeometryAggregate(
    long ActorId,
    int Samples,
    double MinX,
    double MaxX,
    double MinY,
    double MaxY,
    int FirstFacing,
    int LastFacing,
    long FirstAtMs,
    long LastAtMs);

/// <summary>
/// 一条队友增益事件（`applybuff` / `refreshbuff` / `removebuff`），只收队友打在诗人身上的那一路。
/// 诗人自己的 buff 是决策输出，队友的才是环境输入，混进同一张表会重复计数。
/// </summary>
public sealed record Top20BuffChange(
    string Kind,
    long AtMs,
    long SourceId,
    uint AbilityId,
    long TargetId,
    long? DurationMs);

/// <summary>
/// 一次物品使用：`cast` 里 guid 落在 `ItemGuidFloor` 之上、且诗人自己提交的那一发。
/// `ItemId` 就是物品 guid，品级靠它区分。
/// </summary>
public sealed record Top20ItemUse(long AtMs, uint ItemId);

/// <summary>一次死亡：`death` 事件的时刻与目标 actor。</summary>
public sealed record Top20DeathEvent(long AtMs, long TargetId);
