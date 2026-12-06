namespace AEAssist4.Simulation;

/// <summary>
/// 世界事件的确定性最小堆。全序为 `(TimeMs, Kind, SourceOrdinal, Sequence)`：
/// 前两段是"同一时刻的种类序"，第三段是来源序号，最后一段保证重复事件的消费顺序也只取决于入队顺序，
/// 不取决于堆的内部布局。
/// </summary>
public sealed class WorldEventQueue
{
    private WorldEvent[] _heap;
    private readonly int _maxCapacity;
    private int _count;

    public WorldEventQueue(int capacity)
        : this(capacity, capacity)
    {
    }

    public WorldEventQueue(int initialCapacity, int maxCapacity)
    {
        if (initialCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(initialCapacity));
        if (maxCapacity < initialCapacity)
            throw new ArgumentOutOfRangeException(nameof(maxCapacity));
        _heap = new WorldEvent[initialCapacity];
        _maxCapacity = maxCapacity;
    }

    /// <summary>排队中的事件数。</summary>
    public int Count => _count;

    /// <summary>最大容量。</summary>
    public int Capacity => _maxCapacity;

    public void Clear() => _count = 0;

    /// <summary>读最早的一条，不弹出。空队列返回 false。</summary>
    public bool TryPeek(out WorldEvent value)
    {
        if (_count == 0)
        {
            value = default;
            return false;
        }

        value = _heap[0];
        return true;
    }

    /// <summary>入队。满了直接抛：丢一条 DoT 跳伤是无声的错读数，不能静默丢弃。</summary>
    public void Push(in WorldEvent value)
    {
        if (_count >= _heap.Length)
        {
            if (_heap.Length >= _maxCapacity)
                throw new InvalidOperationException($"事件队列满了（容量 {_maxCapacity}）");
            Array.Resize(ref _heap, Math.Min(_heap.Length * 2, _maxCapacity));
        }

        var slot = _count++;
        while (slot > 0)
        {
            var parent = (slot - 1) / 2;
            if (Compare(value, _heap[parent]) >= 0)
                break;
            _heap[slot] = _heap[parent];
            slot = parent;
        }

        _heap[slot] = value;
    }

    /// <summary>弹出最早的一条。空队列返回 false。</summary>
    public bool TryPop(out WorldEvent value)
    {
        if (_count == 0)
        {
            value = default;
            return false;
        }

        value = _heap[0];
        _count--;
        if (_count == 0)
            return true;

        var last = _heap[_count];
        var slot = 0;
        while (true)
        {
            var left = (slot * 2) + 1;
            if (left >= _count)
                break;
            var right = left + 1;
            var child = right < _count && Compare(_heap[right], _heap[left]) < 0 ? right : left;
            if (Compare(last, _heap[child]) <= 0)
                break;
            _heap[slot] = _heap[child];
            slot = child;
        }

        _heap[slot] = last;
        return true;
    }

    /// <summary>全序比较：时刻 → 种类序 → 来源序号 → 入队序号。</summary>
    public static int Compare(in WorldEvent left, in WorldEvent right)
    {
        var byTime = left.TimeMs.CompareTo(right.TimeMs);
        if (byTime != 0)
            return byTime;
        var byKind = ((byte)left.Kind).CompareTo((byte)right.Kind);
        if (byKind != 0)
            return byKind;
        var bySource = left.SourceOrdinal.CompareTo(right.SourceOrdinal);
        return bySource != 0 ? bySource : left.Sequence.CompareTo(right.Sequence);
    }

    /// <summary>`left` 是否严格排在 `right` 之前。</summary>
    public static bool Precedes(in WorldEvent left, in WorldEvent right) => Compare(left, right) < 0;
}
