using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>单条决策轨迹记录：采样时刻、执行 lane、命中规则标识与动作键。</summary>
public readonly record struct DecisionTraceEntry(
    long SampledAtMs,
    ResolverLane Lane,
    string RuleId,
    ActionCatalogKey ActionKey);

/// <summary>
/// 固定容量的零堆分配环形决策轨迹缓冲区。
/// 热路径写入直接覆写预分配槽位；UI 或测试诊断可按时间顺序拷贝当前快照。
/// </summary>
public sealed class DecisionTraceRing
{
    private readonly DecisionTraceEntry[] _entries;
    private int _nextIndex;
    private int _count;

    /// <summary>创建指定容量的环形轨迹缓冲区（构造期一次性分配固定数组）。</summary>
    public DecisionTraceRing(int capacity = 64)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Capacity must be positive.");

        _entries = new DecisionTraceEntry[capacity];
    }

    /// <summary>环形缓冲区容量上限。</summary>
    public int Capacity => _entries.Length;

    /// <summary>当前已记录的轨迹条数（不超过 <see cref="Capacity"/>）。</summary>
    public int Count => _count;

    /// <summary>在决策热路径写入一条轨迹记录（零堆分配，满容后覆写最旧条目）。</summary>
    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, ActionCatalogKey actionKey)
    {
        _entries[_nextIndex] = new DecisionTraceEntry(sampledAtMs, lane, ruleId, actionKey);
        _nextIndex = (_nextIndex + 1) % _entries.Length;
        if (_count < _entries.Length)
            _count++;
    }

    /// <summary>读取最近一次写入的轨迹条目；缓冲区为空时返回 false。</summary>
    public bool TryGetLatest(out DecisionTraceEntry entry)
    {
        if (_count == 0)
        {
            entry = default;
            return false;
        }

        var latestIndex = (_nextIndex - 1 + _entries.Length) % _entries.Length;
        entry = _entries[latestIndex];
        return true;
    }

    /// <summary>
    /// 按时间从旧到新将当前轨迹拷贝到 <paramref name="destination"/>；若目标跨度小于 <see cref="Count"/>，
    /// 则拷贝最新的若干条（仍保持从旧到新顺序）。返回实际写入条数，零堆分配。
    /// </summary>
    public int CopyTo(Span<DecisionTraceEntry> destination)
    {
        var toCopy = Math.Min(_count, destination.Length);
        if (toCopy == 0)
            return 0;

        var oldestIndex = (_nextIndex - _count + _entries.Length) % _entries.Length;
        var skip = _count - toCopy;
        var startIndex = (oldestIndex + skip) % _entries.Length;

        for (var i = 0; i < toCopy; i++)
            destination[i] = _entries[(startIndex + i) % _entries.Length];

        return toCopy;
    }

    /// <summary>清空全部轨迹记录。</summary>
    public void Clear()
    {
        Array.Clear(_entries, 0, _entries.Length);
        _nextIndex = 0;
        _count = 0;
    }
}
