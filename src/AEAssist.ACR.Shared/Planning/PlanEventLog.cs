namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 有界的事件收集器：把一次转移发出的事件按顺序收下来，满了就置
/// <see cref="Overflowed"/> 并停止收
/// （<c>docs/plans/2026-10-30-bard-top20-refactor-review.md</c> §4.2）。
///
/// <para>
/// <b>这是诊断/重放用的旁路，不是热路径。</b>搜索的每个节点都不需要事件明细，
/// 不传 sink 就零分配；需要看"这 3 秒发生了什么"的地方（重放器对账、
/// 教师标签、测试）用这个类。
/// </para>
/// <para>
/// <b>有界而不是无界。</b>无界收集器会把"事件是不是爆炸了"这个信号一起吞掉：
/// 一段 45 秒歌的推进理论上能发上百条，若默默全收，调用方永远发现不了自己的
/// 切片粒度太粗。有界 + <see cref="Overflowed"/> 让"我看到的不是全部"可机械判定。
/// </para>
/// </summary>
public sealed class PlanEventLog : IPlanEventSink
{
    private readonly List<PlanStateEvent> _events;

    /// <summary>按容量建一个收集器。</summary>
    /// <param name="capacity">最多收多少条；小于 1 抛。</param>
    public PlanEventLog(int capacity = PlanCapacity.EmittedEvents)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "capacity must be at least 1.");
        }

        Capacity = capacity;
        _events = new List<PlanStateEvent>(capacity);
    }

    /// <summary>容量。</summary>
    public int Capacity { get; }

    /// <summary>已收条数。</summary>
    public int Count => _events.Count;

    /// <summary>是否发生过溢出。</summary>
    public bool Overflowed { get; private set; }

    /// <summary>按收下顺序读一条。</summary>
    public PlanStateEvent this[int index] => _events[index];

    /// <inheritdoc />
    public bool Add(in PlanStateEvent stateEvent)
    {
        if (_events.Count >= Capacity)
        {
            Overflowed = true;
            return false;
        }

        _events.Add(stateEvent);
        return true;
    }

    /// <summary>清空（含溢出标志），复用同一个实例。</summary>
    public void Clear()
    {
        _events.Clear();
        Overflowed = false;
    }

    /// <summary>只读视图，供断言与诊断输出使用。</summary>
    public IReadOnlyList<PlanStateEvent> Events => _events;

    /// <summary>按事件类别数条数，用来对账"这一类到底发生了多少次"。</summary>
    public int CountOf(PlanEventEffect effect)
    {
        var count = 0;
        for (var i = 0; i < _events.Count; i++)
        {
            if (_events[i].Effect == effect)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>按效果类别汇总数值，例如伤害合计。</summary>
    public float SumOf(PlanEventEffect effect)
    {
        var sum = 0f;
        for (var i = 0; i < _events.Count; i++)
        {
            if (_events[i].Effect == effect)
            {
                sum += _events[i].Amount;
            }
        }

        return sum;
    }
}
