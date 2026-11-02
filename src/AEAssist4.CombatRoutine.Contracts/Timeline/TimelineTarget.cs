namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 时间轴上的一个目标：稳定身份、角色、存活期与可选中时段。
/// 纯值；绑定到 live actor 由消费方按 <see cref="DataId"/> 完成。
/// </summary>
public sealed class TimelineTarget
{
    /// <summary>构造一个目标。</summary>
    /// <param name="id">人读/日志用的稳定 id。</param>
    /// <param name="dataId">游戏 DataId；与 live actor 绑定的稳定键。</param>
    /// <param name="role">焦点或 AoE。</param>
    /// <param name="spawnMs">预计出现时刻（战斗毫秒）。</param>
    /// <param name="despawnMs">预计死亡时刻；null = 打到战斗结束。</param>
    /// <param name="targetable">可选中区间；空 = 整个存活期都可选中。</param>
    /// <param name="bnpcNameId">可选的 BNpcNameId，辅助绑定。</param>
    /// <param name="name">可选的人读名字，不参与绑定。</param>
    /// <param name="objectId">
    /// 可选的**显式绑定**：非 0 时直接绑到这个 live ObjectId，不再按 <paramref name="dataId"/> 找。
    ///
    /// <para>
    /// 实战路径永远走 DataId——ObjectId 每次进本都会变。显式绑定是给**已经知道目标是谁**的合成世界用的：
    /// 重放把日志观察到的按 actor 可选中区间落回训练跑道的实体上，而训练跑道的主目标/第二 boss 是同一份
    /// 木桩模板铺出来的（DataId 相同），靠 DataId 分不出谁是谁。
    /// </para>
    /// </param>
    public TimelineTarget(
        string id,
        uint dataId,
        TimelineTargetRole role,
        long spawnMs,
        long? despawnMs,
        IReadOnlyList<TimelineInterval> targetable,
        uint? bnpcNameId = null,
        string? name = null,
        ulong objectId = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(targetable);
        // 显式绑定时 DataId 可以欠奉：那个 id 只用来"按种类找 live actor"，而这条目标已经指名道姓了。
        // 反过来，两者都没有就没法绑定，那种目标进了世界也只能是一具空壳。
        if (dataId == 0 && objectId == 0)
            throw new ArgumentOutOfRangeException(nameof(dataId), dataId, "DataId must be non-zero unless the target is bound by ObjectId.");
        if (spawnMs < 0)
            throw new ArgumentOutOfRangeException(nameof(spawnMs), spawnMs, "Spawn time cannot be negative.");
        if (despawnMs is { } despawn && despawn <= spawnMs)
            throw new ArgumentOutOfRangeException(nameof(despawnMs), despawn, "Despawn must be later than spawn.");

        Id = id;
        DataId = dataId;
        Role = role;
        SpawnMs = spawnMs;
        DespawnMs = despawnMs;
        Targetable = targetable.ToArray();
        BnpcNameId = bnpcNameId;
        Name = name;
        ObjectId = objectId;
    }

    /// <summary>人读/日志用的稳定 id。</summary>
    public string Id { get; }

    /// <summary>游戏 DataId；与 live actor 绑定的稳定键。</summary>
    public uint DataId { get; }

    /// <summary>可选的 BNpcNameId，辅助绑定。</summary>
    public uint? BnpcNameId { get; }

    /// <summary>可选的人读名字，不参与绑定。</summary>
    public string? Name { get; }

    /// <summary>焦点或 AoE。</summary>
    public TimelineTargetRole Role { get; }

    /// <summary>预计出现时刻（战斗毫秒）。</summary>
    public long SpawnMs { get; }

    /// <summary>预计死亡时刻；null = 打到战斗结束。</summary>
    public long? DespawnMs { get; }

    /// <summary>可选中区间；空 = 整个存活期都可选中。</summary>
    public IReadOnlyList<TimelineInterval> Targetable { get; }

    /// <summary>
    /// 显式绑定的 live ObjectId；0 = 未指定，按 <see cref="DataId"/> 找。
    /// 只给已经知道目标是谁的合成世界用，实战路径恒为 0。
    /// </summary>
    public ulong ObjectId { get; }

    /// <summary>
    /// 复制一份、把绑定改成 <paramref name="objectId"/>。其余字段（尤其可选中区间）逐位不变——
    /// 绑定是"这条目标在世界里是谁"，不是"它什么时候能打"。
    /// </summary>
    public TimelineTarget BindTo(ulong objectId) =>
        new(Id, DataId, Role, SpawnMs, DespawnMs, Targetable, BnpcNameId, Name, objectId);
}
