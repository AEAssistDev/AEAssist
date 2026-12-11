namespace AEAssist4.Framework.Log;

// 日志限流门控：主日志 async sink 满时会静默丢行，因此高频调用点须限流。
// 约束：仅在框架线程使用；作为实例字段直接调用（勿拷贝 struct 副本）；时间由调用方传入（遵守 AEAS0008）；
// 字符串 key 须传已存在的稳定引用（避免插值新字符串退化为每帧放行）。

// 整数状态变更门控：值变化或距上次放行超过 reEmitMs（<=0 表示仅变化时放行）时放行。
public struct LogChangeGate
{
    private long _lastEmitMs;
    private int _lastValue;
    private bool _armed;
    private int _suppressed;

    /// <param name="suppressed">本次放行之前被压掉的次数（0 表示没有积压）。不放行时无意义。</param>
    public bool ShouldLog(int value, long nowMs, int reEmitMs, out int suppressed)
    {
        if (_armed && value == _lastValue && (reEmitMs <= 0 || nowMs - _lastEmitMs < reEmitMs))
        {
            _suppressed++;
            suppressed = 0;
            return false;
        }

        suppressed = _suppressed;
        _armed = true;
        _lastValue = value;
        _lastEmitMs = nowMs;
        _suppressed = 0;
        return true;
    }

    public void Reset()
    {
        _armed = false;
        _lastValue = 0;
        _lastEmitMs = 0;
        _suppressed = 0;
    }
}

// 稳定字符串 key 的状态变更门控（key 须为已存在的稳定字符串引用）。
public struct LogKeyChangeGate
{
    private string? _lastKey;
    private long _lastEmitMs;
    private int _suppressed;

    /// <param name="suppressed">本次放行之前被压掉的次数。</param>
    public bool ShouldLog(string key, long nowMs, int reEmitMs, out int suppressed)
    {
        if (_lastKey is not null
            && string.Equals(_lastKey, key, StringComparison.Ordinal)
            && (reEmitMs <= 0 || nowMs - _lastEmitMs < reEmitMs))
        {
            _suppressed++;
            suppressed = 0;
            return false;
        }

        suppressed = _suppressed;
        _lastKey = key;
        _lastEmitMs = nowMs;
        _suppressed = 0;
        return true;
    }

    public void Reset()
    {
        _lastKey = null;
        _lastEmitMs = 0;
        _suppressed = 0;
    }
}

// 固定节奏门控：首次立刻放行，之后每 periodMs 一次（从本次 nowMs 起算，避免卡顿后补发）。
public struct LogPeriodicGate
{
    private long _nextMs;
    private bool _armed;

    public bool ShouldLog(long nowMs, int periodMs)
    {
        if (_armed && nowMs < _nextMs)
            return false;

        _armed = true;
        _nextMs = nowMs + periodMs;
        return true;
    }

    public void Reset()
    {
        _armed = false;
        _nextMs = 0;
    }
}

// 多键固定节奏门控（固定 8 槽 LRU 淘汰），解决双键交替导致单槽变化门控每帧放行的问题，且避免字典无界增长。
public struct LogKeyPeriodicGate
{
    private const int SlotCount = 8;

    private Entry[]? _entries;
    private int _count;

    /// <summary>一格 state：这个 key 上一次被放行的时刻。</summary>
    private struct Entry
    {
        public int Key;
        public long LastEmitMs;
    }

    public bool ShouldLog(int key, long nowMs, int periodMs)
    {
        var entries = _entries ??= new Entry[SlotCount];
        var oldest = 0;
        for (var index = 0; index < _count; index++)
        {
            if (entries[index].Key == key)
            {
                if (nowMs - entries[index].LastEmitMs < periodMs)
                    return false;
                entries[index].LastEmitMs = nowMs;
                return true;
            }

            if (entries[index].LastEmitMs < entries[oldest].LastEmitMs)
                oldest = index;
        }

        // 表没满就往后追加，满了就挤掉最久没放行的那一格。
        if (_count < SlotCount)
            oldest = _count++;
        entries[oldest].Key = key;
        entries[oldest].LastEmitMs = nowMs;
        return true;
    }

    public void Reset()
    {
        _entries = null;
        _count = 0;
    }
}

// 一次性门控（每个 int key 仅放行一次；使用 int 避免热路径字符串拼接与枚举装箱，调用方须保证键空间有界）。
public struct LogOnceSet
{
    private HashSet<int>? _seen;

    public bool ShouldLog(int key)
    {
        _seen ??= [];
        return _seen.Add(key);
    }

    public void Reset() => _seen?.Clear();
}
