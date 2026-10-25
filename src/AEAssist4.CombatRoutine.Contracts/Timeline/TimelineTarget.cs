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
    public TimelineTarget(
        string id,
        uint dataId,
        TimelineTargetRole role,
        long spawnMs,
        long? despawnMs,
        IReadOnlyList<TimelineInterval> targetable,
        uint? bnpcNameId = null,
        string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(targetable);
        if (dataId == 0)
            throw new ArgumentOutOfRangeException(nameof(dataId), dataId, "DataId must be non-zero.");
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
}
