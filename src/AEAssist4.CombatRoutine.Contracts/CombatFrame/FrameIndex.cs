namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 动作状态索引：catalog key → <see cref="CombatFrame.ActionStates"/> 的槽位。
///
/// 宿主在装载 catalog 时建一次，之后每一帧直接复用（表的内容只跟声明有关，不跟采样有关），
/// 所以查询是 O(1) 且每帧零成本。哈希与探测规则只写在这一个类型里——宿主只负责调 <see cref="Build"/>。
///
/// 索引不保存 key 本身：查询时拿调用方传进来的 states 逐个核对，所以索引和集合必须来自同一帧，
/// 拿错了只会查不中，不会返回另一条动作的数据。
/// <see cref="Buckets"/> 为空表示这一帧没有索引（手工构造的帧、或还没装载 catalog），
/// 调用方应当回退到线扫，而不是当成"查不到"。
/// </summary>
public readonly record struct ActionStateIndex(
    // 开放寻址桶表：值 = 槽位 + 1，0 表示空桶。长度恒为 2 的幂。
    ReadOnlyMemory<int> Buckets,
    // 桶表长度减一，用来把哈希折回桶的范围。
    int Mask)
{
    /// <summary>这一帧没有索引，调用方回退线扫。</summary>
    public bool IsEmpty => Buckets.IsEmpty;

    /// <summary>该容量下的桶表长度：取 2 倍容量的下一个 2 的幂，保证装载因子不超过 0.5。</summary>
    internal static int TableSize(int capacity)
    {
        var size = 8;
        var needed = capacity <= 0 ? 1 : checked(capacity * 2);
        while (size < needed)
            size <<= 1;
        return size;
    }

    /// <summary>宿主建表：清空桶表后按槽位顺序写入。key 由 catalog 保证唯一，所以不需要处理同键链。</summary>
    internal static ActionStateIndex Build(Memory<int> buckets, ReadOnlySpan<string> keys)
    {
        var table = buckets.Span;
        table.Clear();
        var mask = table.Length - 1;
        for (var slot = 0; slot < keys.Length; slot++)
        {
            var probeStart = Hash(keys[slot]) & mask;
            for (var probe = 0; probe <= mask; probe++)
            {
                var at = (probeStart + probe) & mask;
                if (table[at] != 0)
                    continue;
                table[at] = slot + 1;
                break;
            }
        }
        return new(buckets, mask);
    }

    /// <summary>查询槽位；未命中返回 -1。探测以"撞到空桶"为终止，外加显式上界兜底。</summary>
    public int IndexOf(ReadOnlySpan<ActionStateSnapshot> states, ActionCatalogKey key)
    {
        if (Buckets.IsEmpty)
            return -1;

        var table = Buckets.Span;
        var mask = Mask;
        var probeStart = Hash(key.Value) & mask;
        for (var probe = 0; probe <= mask; probe++)
        {
            var at = (probeStart + probe) & mask;
            var entry = table[at];
            if (entry == 0)
                return -1;
            var slot = entry - 1;
            if ((uint)slot < (uint)states.Length && states[slot].ActionKey == key)
                return slot;
        }
        return -1;
    }

    // key 的哈希。string 的哈希在同一个进程内稳定，而表建好和查询都在同一个进程里，够用。
    private static int Hash(string? value) => value is null ? 0 : value.GetHashCode();
}

/// <summary>
/// 状态索引：<c>(挂载者 ObjectId, StatusId)</c> → <see cref="CombatFrame.Statuses"/> 的槽位。
///
/// 与动作索引不同，这张表每帧都要重建（状态内容每帧都在变），由宿主在发布帧之前填。
///
/// 同一对 <c>(目标, 状态)</c> 允许出现多条（施加者不同），契约里这是合法的，所以索引维护一条
/// "同键链"：<see cref="First"/> 给的是**槽位最小**的那一条（与逐条线扫取首个匹配完全一致），
/// 想找"玩家自己施加的那条"就沿 <see cref="Next"/> 往下走。
///
/// <see cref="Buckets"/> 为空表示这一帧没有索引，调用方应当回退线扫。
/// </summary>
public readonly record struct StatusIndex(
    // 开放寻址桶表：值 = 同键链的首个槽位 + 1，0 表示空桶。长度恒为 2 的幂。
    ReadOnlyMemory<int> Buckets,
    // 同键链，与 Statuses 同槽位对齐：下一条的槽位，-1 表示链尾。
    ReadOnlyMemory<int> NextOfSameKey,
    // 桶表长度减一。
    int Mask)
{
    /// <summary>这一帧没有索引，调用方回退线扫。</summary>
    public bool IsEmpty => Buckets.IsEmpty;

    /// <summary>该容量下的桶表长度：取 2 倍容量的下一个 2 的幂，保证装载因子不超过 0.5。</summary>
    internal static int TableSize(int capacity)
    {
        var size = 8;
        var needed = capacity <= 0 ? 1 : checked(capacity * 2);
        while (size < needed)
            size <<= 1;
        return size;
    }

    /// <summary>
    /// 宿主每帧建表。倒着遍历、往链头插，这样链从头部读出来就是槽位递增的——
    /// <see cref="First"/> 因此天然给出"线扫会先撞到的那一条"，不需要每次插入都走到链尾。
    /// 整表 O(状态条数)，没有嵌套扫描。
    /// </summary>
    internal static StatusIndex Build(Memory<int> buckets, Memory<int> nextOfSameKey, ReadOnlySpan<StatusSnapshot> statuses)
    {
        var table = buckets.Span;
        table.Clear();
        var mask = table.Length - 1;
        var next = nextOfSameKey.Span;
        for (var slot = statuses.Length - 1; slot >= 0; slot--)
        {
            next[slot] = -1;
            var status = statuses[slot];
            var probeStart = Hash(status.TargetObjectId, status.StatusId) & mask;
            for (var probe = 0; probe <= mask; probe++)
            {
                var at = (probeStart + probe) & mask;
                var entry = table[at];
                if (entry == 0)
                {
                    table[at] = slot + 1;
                    break;
                }
                if (SameKey(statuses[entry - 1], status))
                {
                    next[slot] = entry - 1;
                    table[at] = slot + 1;
                    break;
                }
            }
        }
        return new(buckets, nextOfSameKey, mask);
    }

    /// <summary>首个匹配槽位（槽位最小的那条）；未命中返回 -1。</summary>
    public int First(ReadOnlySpan<StatusSnapshot> statuses, ulong targetObjectId, uint statusId)
    {
        if (Buckets.IsEmpty)
            return -1;

        var table = Buckets.Span;
        var mask = Mask;
        var probeStart = Hash(targetObjectId, statusId) & mask;
        for (var probe = 0; probe <= mask; probe++)
        {
            var at = (probeStart + probe) & mask;
            var entry = table[at];
            if (entry == 0)
                return -1;
            var slot = entry - 1;
            if ((uint)slot >= (uint)statuses.Length)
                return -1;
            // 链首就是链上槽位最小的那条；它若不是要找的键，说明这个桶被别的键占着，继续往下探测。
            var head = statuses[slot];
            if (head.TargetObjectId == targetObjectId && head.StatusId == statusId)
                return slot;
        }
        return -1;
    }

    /// <summary>同键链的下一条槽位；-1 表示链尾或槽位无效。</summary>
    public int Next(int slot) =>
        (uint)slot < (uint)NextOfSameKey.Length ? NextOfSameKey.Span[slot] : -1;

    private static bool SameKey(in StatusSnapshot a, in StatusSnapshot b) =>
        a.TargetObjectId == b.TargetObjectId && a.StatusId == b.StatusId;

    // 两个分量混成一个 int。乘的是 64 位奇常量，取高 32 位，低位桶用得到。
    private static int Hash(ulong targetObjectId, uint statusId)
    {
        var mixed = (targetObjectId ^ ((ulong)statusId << 32)) * 0x9E3779B97F4A7C15UL;
        return (int)(mixed >> 32);
    }
}

/// <summary>
/// 实体索引：<c>ObjectId</c> → <see cref="CombatFrame.Entities"/> 的槽位。
///
/// 由宿主每帧在双缓冲上原址重建（零堆分配），用于加速 <see cref="FrameQuery.TryFindEntity"/>、
/// <see cref="FrameQuery.TryCurrentEntity"/> 等高频实体反查。
/// <see cref="Buckets"/> 为空表示这一帧没有索引（手工构造的帧），查询方回退线扫。
/// </summary>
public readonly record struct EntityIndex(
    // 开放寻址桶表：值 = 槽位 + 1，0 表示空桶。长度恒为 2 的幂。
    ReadOnlyMemory<int> Buckets,
    // 桶表长度减一。
    int Mask)
{
    /// <summary>这一帧没有索引，调用方回退线扫。</summary>
    public bool IsEmpty => Buckets.IsEmpty;

    /// <summary>该容量下的桶表长度：取 2 倍容量的下一个 2 的幂，保证装载因子不超过 0.5。</summary>
    internal static int TableSize(int capacity)
    {
        var size = 8;
        var needed = capacity <= 0 ? 1 : checked(capacity * 2);
        while (size < needed)
            size <<= 1;
        return size;
    }

    /// <summary>宿主每帧原址建表：按槽位顺序写入，ObjectId 为 0 的无效条目跳过；同键保留首个槽位，与线扫语义一致。</summary>
    internal static EntityIndex Build(Memory<int> buckets, ReadOnlySpan<EntitySnapshot> entities)
    {
        var table = buckets.Span;
        table.Clear();
        var mask = table.Length - 1;
        for (var slot = 0; slot < entities.Length; slot++)
        {
            var objectId = entities[slot].ObjectId;
            if (objectId == 0)
                continue;
            var probeStart = Hash(objectId) & mask;
            for (var probe = 0; probe <= mask; probe++)
            {
                var at = (probeStart + probe) & mask;
                var entry = table[at];
                if (entry == 0)
                {
                    table[at] = slot + 1;
                    break;
                }
                if (entities[entry - 1].ObjectId == objectId)
                    break;
            }
        }
        return new(buckets, mask);
    }

    /// <summary>查询实体槽位；未命中返回 -1。</summary>
    public int IndexOf(ReadOnlySpan<EntitySnapshot> entities, ulong objectId)
    {
        if (Buckets.IsEmpty || objectId == 0)
            return -1;

        var table = Buckets.Span;
        var mask = Mask;
        var probeStart = Hash(objectId) & mask;
        for (var probe = 0; probe <= mask; probe++)
        {
            var at = (probeStart + probe) & mask;
            var entry = table[at];
            if (entry == 0)
                return -1;
            var slot = entry - 1;
            if ((uint)slot < (uint)entities.Length && entities[slot].ObjectId == objectId)
                return slot;
        }
        return -1;
    }

    private static int Hash(ulong objectId) => (int)((objectId * 0x9E3779B97F4A7C15UL) >> 32);
}
