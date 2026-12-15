using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>单帧切片缓存槽：绑定帧头身份、切片引用与双 <see cref="ulong"/> 键，零堆分配复用于单帧高频查询。</summary>
public struct FrameSliceMemo<TSlice, TValue>
{
    private long _sampledAtMs;
    private ulong _runtimeSessionId;
    private long _samplerGeneration;
    private ReadOnlyMemory<TSlice> _slice;
    private ulong _key1;
    private ulong _key2;
    private TValue _value;
    private bool _hasValue;

    /// <summary>清空当前缓存槽与底层切片引用。</summary>
    public void Reset()
    {
        _hasValue = false;
        _sampledAtMs = 0;
        _runtimeSessionId = 0;
        _samplerGeneration = 0;
        _slice = default;
        _key1 = 0;
        _key2 = 0;
        _value = default!;
    }

    /// <summary>尝试命中同一帧头与切片（默认键值均为 0）。</summary>
    public bool TryGet(in CombatFrameHeader header, ReadOnlyMemory<TSlice> slice, out TValue value)
        => TryGet(in header, slice, 0UL, 0UL, out value);

    /// <summary>尝试命中同一帧头、切片与主键值（次键默认为 0）。</summary>
    public bool TryGet(in CombatFrameHeader header, ReadOnlyMemory<TSlice> slice, ulong key1, out TValue value)
        => TryGet(in header, slice, key1, 0UL, out value);

    /// <summary>尝试命中同一帧头、切片与双键值；命中时输出缓存结果，未命中时返回 <c>false</c>。</summary>
    public bool TryGet(in CombatFrameHeader header, ReadOnlyMemory<TSlice> slice, ulong key1, ulong key2, out TValue value)
    {
        if (_hasValue
            && _sampledAtMs == header.SampledAtMs
            && _runtimeSessionId == header.RuntimeSessionId
            && _samplerGeneration == header.SamplerGeneration
            && _key1 == key1
            && _key2 == key2
            && _slice.Equals(slice))
        {
            value = _value!;
            return true;
        }

        value = default!;
        return false;
    }

    /// <summary>写入并覆盖当前缓存槽，同时返回写入的值。</summary>
    public TValue Store(in CombatFrameHeader header, ReadOnlyMemory<TSlice> slice, TValue value, ulong key1 = 0, ulong key2 = 0)
    {
        _sampledAtMs = header.SampledAtMs;
        _runtimeSessionId = header.RuntimeSessionId;
        _samplerGeneration = header.SamplerGeneration;
        _slice = slice;
        _key1 = key1;
        _key2 = key2;
        _value = value;
        _hasValue = true;
        return value;
    }
}

/// <summary>基于 <see cref="FrameSliceMemo{TSlice, TValue}"/> 的高频单帧缓存查询辅助。</summary>
public static class FrameMemo
{
    /// <summary>读取或单帧缓存当前目标对应的 4 人本小怪波次健康度快照。</summary>
    public static DungeonPackMetrics GetDungeonPack(
        ref FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> memo,
        ICombatFrame frame,
        in EntitySnapshot target)
    {
        var key2 = PackDungeonPackKey(frame, in target);
        if (memo.TryGet(frame.Header, frame.Entities, target.ObjectId, key2, out var cached))
            return cached;

        return memo.Store(
            frame.Header,
            frame.Entities,
            DungeonTrashQuery.Measure(frame, in target),
            target.ObjectId,
            key2);
    }

    /// <summary>读取或单帧缓存当前生效中的最长团辅剩余毫秒数。</summary>
    public static long GetRaidBuffRemainingMs(
        ref FrameSliceMemo<StatusSnapshot, long> memo,
        ICombatFrame frame,
        ulong? targetObjectId,
        bool excludePlayerSource = false)
    {
        var key1 = targetObjectId ?? 0UL;
        var key2 = (targetObjectId.HasValue ? 2UL : 0UL) | (excludePlayerSource ? 1UL : 0UL);
        if (memo.TryGet(frame.Header, frame.Statuses, key1, key2, out var cached))
            return cached;

        return memo.Store(
            frame.Header,
            frame.Statuses,
            RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId, excludePlayerSource),
            key1,
            key2);
    }

    private static ulong PackDungeonPackKey(ICombatFrame frame, in EntitySnapshot target)
    {
        var flags = TriState(target.IsBoss)
            | (TriState(target.IsDummy) << 2)
            | (TriState(frame.Encounter.IsDungeon) << 4)
            | (TriState(frame.Encounter.InBossBattle) << 6)
            | (target.CurrentHp.HasValue ? (1UL << 8) : 0UL)
            | (target.MaxHp.HasValue ? (1UL << 9) : 0UL);
        var cur = target.CurrentHp ?? 0u;
        var max = target.MaxHp ?? 0u;
        return flags
            | (((ulong)cur & 0x07FF_FFFFUL) << 10)
            | (((ulong)max & 0x07FF_FFFFUL) << 37)
            ^ (((ulong)(cur >> 27) << 15) | ((ulong)(max >> 27) << 42));
    }

    private static ulong TriState(bool? value) => value switch
    {
        false => 1UL,
        true => 2UL,
        _ => 0UL,
    };
}
