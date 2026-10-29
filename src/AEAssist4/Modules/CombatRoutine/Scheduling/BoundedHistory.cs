namespace AEAssist4.CombatRoutine;

// 有界历史：容量满丢最旧；快照按版本缓存数组，未变化时复用，避免每帧分配。
internal sealed class BoundedHistory<T>
{
    private readonly List<T> _items = [];
    private readonly int _capacity;
    private T[] _cache = [];
    private long _version;
    private long _cachedVersion = -1;

    public BoundedHistory(int capacity) => _capacity = capacity;

    public int Count => _items.Count;
    public T Oldest => _items[0];
    public IReadOnlyList<T> Items => _items;

    public void Add(T entry)
    {
        if (_items.Count == _capacity)
            _items.RemoveAt(0);
        _items.Add(entry);
        _version++;
    }

    public void Clear()
    {
        _items.Clear();
        _version++;
    }

    // 快照：版本变化时把条目刷进**同一块**预分配缓冲，返回它的前 Count 段。
    //
    // 为什么缓冲只分配一次、之后原地覆写（2026-10-30 实测之后改的）：
    // 以前这里写 `_cache = _items.ToArray()`，于是**每一条新记录**都新分配一个当长的数组。
    // 历史填满之后每加一条就是 64 × `sizeof(T)` 的新数组，`Submitted weave reservation`
    // 一档实测 148 次重建 × 约 6.3 KB = 930,840 B / 10 万帧 = **9.31 B/frame**，
    // 而基线是 3.17 B/frame——门禁从历史重启那次起就一直红着（见 artifacts/planner-work/
    // r84-benchmark-gate-red.md）。现在同一档的分配降到一次性那 7.4 KB。
    //
    // **代价是别名语义变了，必须读清楚**：返回的那段内存会被**下一次**版本变化原地改写，
    // 所以它不再"冻结在旧内容上"。能这么做是因为契约本来就没承诺更强的保证——
    // `FrameView` 的类注释写着"契约本来就规定作者只能在当前 callback 内读帧、不许保留引用"，
    // 仓里全部消费点也都在当帧内读完（`BardSessionMemory`、`BardObservation`、`FrameQuery`、
    // `BardAiRotationEntry` 的 `IsEmpty` 都在回调里；测试一律就地 `ToArray()`）。
    // 跨帧留引用在旧实现里读到的是旧值、在新实现里读到的是新值——**两种都是违约用法**，
    // 所以这里不为了迁就它而每条记录多分配一次。
    public ReadOnlyMemory<T> Snapshot()
    {
        if (_cachedVersion != _version)
        {
            if (_cache.Length < _capacity)
                _cache = new T[_capacity];
            _items.CopyTo(_cache);
            _cachedVersion = _version;
        }
        return _cache.AsMemory(0, _items.Count);
    }
}
