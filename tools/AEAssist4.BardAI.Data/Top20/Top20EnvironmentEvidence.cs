namespace AEAssist4.BardAI.Data.Top20;

/// <summary>
/// R1.3 的原始证据：一次缓存扫描顺带解出来的、够不够组装 `EnvironmentSpec` 的那几类事件。
/// 这里只放**日志里直接读到**的东西，不做任何解读——窗口合并、品级归类、可选中推断都在
/// <see cref="Top20EnvironmentBuilder"/> 里做，且每条结论都要能指回这里的某一条证据。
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
/// 这是日志里**唯一**能证明"它当时真的不能打"的证据；没有它不代表一直能打，只代表没记录
/// （实测 91 份语料里只有 901 条，多数 parse 是 0 条）。
/// </summary>
public sealed record Top20TargetableChange(long AtMs, long ActorId, bool Targetable);

/// <summary>
/// 一个 actor 的位置包络：`cast` 的 `sourceResources` / `targetResources` 里带的 `(x, y)`。
/// 存包络而不是全部样本是对的——射程是"距离落在哪个区间"，几千个中间点对这个问题没有增量信息，
/// 而全量样本会让清单从 571 KB 涨到几十 MB。`samples` 说明包络背后有多少个点，便于判断可信度。
/// `facing` 是整数度（实测 -786..-158），只记首末两次：朝向本身不是外生输入，是位置的一部分。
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
/// 一条队友增益事件：`applybuff` / `refreshbuff` / `removebuff` 三者之一，且**只收队友打在诗人自己身上**的那一路。
/// 诗人自己给自己上的 buff 是决策输出，队友给的是环境输入——混进同一张表就是 §3.4 第⑥条禁止的双重计数。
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
/// `ItemId` 就是物品 guid，品级靠它区分（语料里爆发药 34603666/34603667/34603670/34603669 各是一档）。
/// </summary>
public sealed record Top20ItemUse(long AtMs, uint ItemId);

/// <summary>一次死亡：`death` 事件的时刻与目标 actor。</summary>
public sealed record Top20DeathEvent(long AtMs, long TargetId);
