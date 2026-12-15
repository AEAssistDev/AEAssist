using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

/// <summary>同帧射程检查共享缓存：按帧头变化自动清空，供包侧回调与 AoE 选敌视图跨阶段复用。</summary>
internal sealed class FrameRangeCheckCache
{
    internal const int Capacity = 128;

    private readonly Dictionary<(uint ActionId, ulong TargetId), bool> _entries;
    private CombatFrameHeader _lastHeader;
    private bool _hasHeader;

    public FrameRangeCheckCache(Dictionary<(uint ActionId, ulong TargetId), bool>? backing = null)
        => _entries = backing ?? new(Capacity);

    public void EnsureFrame(CombatFrameHeader header)
    {
        if (_hasHeader && _lastHeader == header)
            return;
        _entries.Clear();
        _lastHeader = header;
        _hasHeader = true;
    }

    public void Clear()
    {
        _entries.Clear();
        _lastHeader = default;
        _hasHeader = false;
    }

    public bool TryGetValue((uint ActionId, ulong TargetId) key, out bool reachable)
        => _entries.TryGetValue(key, out reachable);

    public void TryAdd((uint ActionId, ulong TargetId) key, bool reachable)
    {
        if (_entries.Count < Capacity)
            _entries.TryAdd(key, reachable);
    }
}
