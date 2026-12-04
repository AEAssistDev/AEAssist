namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 敌对列表的一项（游戏"敌人列表"/仇恨列表）。只有身份与仇恨值：可选中、血量、距离在实体表里，
/// 视线只能由提交时的动作射程检查回答——这里不重复造。
/// </summary>
public readonly record struct EnemyListEntry(
    // 目标实体 id（游戏侧是 uint，按帧统一口径加宽）。
    ulong ObjectId,
    // 游戏上报的原始仇恨读数。
    int Enmity)
{
    /// <summary>本地玩家是否是该敌人的一仇。未取得可靠读数时为 null。</summary>
    public bool? HasTopEnmity { get; init; }
}

/// <summary>
/// 敌对列表分区。游戏侧最多 32 项。<see cref="Availability.Unavailable"/> 表示来源不支持报这张表，
/// **不是**"没有敌人"——读不到的整块事实不许伪装成空集合。
/// </summary>
public readonly record struct EnemyListSnapshot(
    // 该分区这一帧是否由来源提供。
    Availability Availability,
    // 列表条目；仅在 Availability 为 Available 时有效。
    ReadOnlyMemory<EnemyListEntry> Entries)
{
    /// <summary>来源是否报了这张表；false 时 <c>Entries</c> 没有意义，列表相关的规则不生效。</summary>
    public bool IsAvailable => Availability == AvailabilityState;

    /// <summary>该 ObjectId 是否在列表里（线性扫描，零分配）。列表不可用时恒 false——"读不到"不等于"不在表里"。</summary>
    public bool Contains(ulong objectId) => TryGetEntry(objectId, out _);

    /// <summary>查找指定敌人的列表条目。列表不可用或未收录时返回 false。</summary>
    public bool TryGetEntry(ulong objectId, out EnemyListEntry entry)
    {
        entry = default;
        if (!IsAvailable) return false;
        var entries = Entries.Span;
        for (var index = 0; index < entries.Length; index++)
            if (entries[index].ObjectId == objectId)
            {
                entry = entries[index];
                return true;
            }
        return false;
    }

    // 属性名与类型名同名会遮蔽类型名（实例成员优先），所以这里取全名。
    private const Availability AvailabilityState = AEAssist4.CombatRoutine.Contracts.Availability.Available;
}
