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

    public ReadOnlyMemory<T> Snapshot()
    {
        if (_cachedVersion != _version)
        {
            _cache = _items.ToArray();
            _cachedVersion = _version;
        }
        return _cache.AsMemory(0, _items.Count);
    }
}
