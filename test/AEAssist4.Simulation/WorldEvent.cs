namespace AEAssist4.Simulation;

/// <summary>世界事件队列里的一条事件。</summary>
/// <param name="TimeMs">世界绝对毫秒（`VirtualClock.ElapsedMs` 刻度）。</param>
/// <param name="Kind">事件种类；同一时刻按它的序号排序。</param>
/// <param name="SourceOrdinal">种类内的来源序号：复唱事件是复唱组号，DoT/到期是状态实例号，
/// 时间轴事件是段/目标下标。刷新会让状态换新实例号，于是旧事件自然失效。</param>
/// <param name="Sequence">入队序号：同 `(时刻, 种类, 来源)` 的重复事件按入队先后消费，保证全序。</param>
public readonly record struct WorldEvent(
    long TimeMs,
    WorldEventKind Kind,
    int SourceOrdinal,
    long Sequence);
