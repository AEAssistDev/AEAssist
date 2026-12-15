namespace AEAssist4.CombatRoutine;

// 有界历史：容量满丢最旧；快照按版本缓存数组，未变化时复用，避免每帧分配。
internal sealed class BoundedHistory<T>
{
    private readonly List<T> _items = [];
    private readonly int _capacity;
    private T[] _cache = [];
    private ReadOnlyArrayMemoryManager<T>? _cacheView;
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

    public void ReplaceAt(int index, T entry)
    {
        _items[index] = entry;
        _version++;
    }

    // 快照：版本变化时把条目刷进预分配缓冲，返回其前 Count 段。
    // 缓冲按容量预分配且就地复用以消除每帧分配；返回的内存会在下次版本变化时被就地改写（调用方仅限在当前帧/回调内读取）。
    public ReadOnlyMemory<T> Snapshot()
    {
        if (_cachedVersion != _version)
        {
            if (_cache.Length < _capacity)
            {
                _cache = new T[_capacity];
                _cacheView = new ReadOnlyArrayMemoryManager<T>(_cache);
            }
            _items.CopyTo(_cache);
            _cachedVersion = _version;
        }
        return _cacheView is null ? ReadOnlyMemory<T>.Empty : _cacheView.Slice(_items.Count);
    }
}
