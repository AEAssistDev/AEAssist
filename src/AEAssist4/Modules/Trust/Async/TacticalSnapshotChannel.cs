namespace AEAssist4.Trust;

/// <summary>
/// 泛型无锁三缓冲单生产者/单消费者通道（3 个预分配实例槽 + <see cref="Interlocked.Exchange(ref int, int)"/> 原子索引翻转）。
/// 写入端原地填充私有写槽后原子发布（最新帧自动覆盖未读旧帧，形成天然背压）；读取端原子换入最新已发布槽。
/// 零 <c>lock</c>、零 <c>Concurrent*</c>、零 <c>AEAS0011</c> 豁免、稳态 0 B 堆分配。
/// </summary>
public sealed class TripleBufferChannel<T> where T : class
{
    private const int IndexMask = 0x3;
    private const int DirtyBit = 0x4;

    private readonly T[] _slots;
    private int _writeIndex;
    private int _readIndex;
    private int _sharedIndexAndDirty;
    private bool _hasReadSnapshot;
    private long _publishCount;
    private long _overwriteCount;
    private long _consumeCount;

    /// <summary>使用工厂委托预分配 3 个通道实例槽。</summary>
    public TripleBufferChannel(Func<T> slotFactory)
    {
        ArgumentNullException.ThrowIfNull(slotFactory);
        _slots = [slotFactory(), slotFactory(), slotFactory()];
        _writeIndex = 0;
        _readIndex = 1;
        _sharedIndexAndDirty = 2; // 初始未标 DirtyBit，三个索引互不重叠形成 {0,1,2} 排列。
    }

    /// <summary>使用外部预先构造好的 3 个互异实例初始化三缓冲通道。</summary>
    public TripleBufferChannel(T slot0, T slot1, T slot2)
    {
        ArgumentNullException.ThrowIfNull(slot0);
        ArgumentNullException.ThrowIfNull(slot1);
        ArgumentNullException.ThrowIfNull(slot2);
        if (ReferenceEquals(slot0, slot1) || ReferenceEquals(slot0, slot2) || ReferenceEquals(slot1, slot2))
            throw new ArgumentException("TripleBufferChannel requires three distinct slot instances.");

        _slots = [slot0, slot1, slot2];
        _writeIndex = 0;
        _readIndex = 1;
        _sharedIndexAndDirty = 2;
    }

    /// <summary>是否存在尚未被读取端消费的新发布快照。</summary>
    public bool HasPendingUpdate => (Volatile.Read(ref _sharedIndexAndDirty) & DirtyBit) != 0;

    /// <summary>累计发布次数。</summary>
    public long PublishCount => Volatile.Read(ref _publishCount);

    /// <summary>累计被最新帧覆盖的未读旧帧次数（背压丢弃统计）。</summary>
    public long OverwriteCount => Volatile.Read(ref _overwriteCount);

    /// <summary>累计成功消费新快照次数。</summary>
    public long ConsumeCount => Volatile.Read(ref _consumeCount);

    /// <summary>
    /// 写入端获取当前独占私有写槽，供调用方原地覆写数据（0 B 堆分配）。
    /// 在调用 <see cref="PublishWriteSlot"/> 之前，读取端绝不会访问该槽。
    /// </summary>
    public T AcquireWriteSlot() => _slots[_writeIndex];

    /// <summary>
    /// 写入端原子发布当前写槽并换入空闲写槽。
    /// 若共享槽此前仍带未读脏位，则旧未读帧被自然覆盖，返回 <c>true</c> 表示发生覆盖背压。
    /// </summary>
    public bool PublishWriteSlot()
    {
        var previous = Interlocked.Exchange(ref _sharedIndexAndDirty, _writeIndex | DirtyBit);
        _writeIndex = previous & IndexMask;
        Interlocked.Increment(ref _publishCount);

        var overwritten = (previous & DirtyBit) != 0;
        if (overwritten)
            Interlocked.Increment(ref _overwriteCount);

        return overwritten;
    }

    /// <summary>
    /// 读取端尝试原子换入最新已发布的快照槽（无阻塞、0 B 堆分配）。
    /// 仅当存在新发布内容时返回 <c>true</c> 并输出最新只读槽；无新发布时返回 <c>false</c> 且保留上次已消费槽。
    /// </summary>
    public bool TryConsumeLatest(out T slot)
    {
        var snapshot = Volatile.Read(ref _sharedIndexAndDirty);
        if ((snapshot & DirtyBit) == 0)
        {
            slot = _hasReadSnapshot ? _slots[_readIndex] : null!;
            return false;
        }

        // SPSC 约束下只有唯一消费者会清除 DirtyBit，此处 Exchange 必取得带 DirtyBit 的最新已发布槽。
        var acquired = Interlocked.Exchange(ref _sharedIndexAndDirty, _readIndex);
        _readIndex = acquired & IndexMask;
        _hasReadSnapshot = true;
        Interlocked.Increment(ref _consumeCount);

        slot = _slots[_readIndex];
        return true;
    }

    /// <summary>
    /// 读取端获取当前已持有的最近消费槽（不执行索引交换）；若尚未消费过任何快照则返回 <c>false</c>。
    /// </summary>
    public bool TryGetCurrentReadSlot(out T slot)
    {
        if (!_hasReadSnapshot)
        {
            slot = null!;
            return false;
        }

        slot = _slots[_readIndex];
        return true;
    }
}
