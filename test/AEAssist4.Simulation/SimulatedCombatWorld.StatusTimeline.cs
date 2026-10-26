namespace AEAssist4.Simulation;

// B6 状态时间轴（只读诊断）：`SimulatedCombatWorld` 的这一部分。
//
// 目的：报告需要"世界这一侧 buff 是开着还是关着、从哪一刻到哪一刻"。世界的状态表是**当前值**，
// 不保留历史；没有这条时间轴时，报告只能拿逐帧快照去猜区间（而粗步长下会漏掉整个短 buff）。
//
// 三条口径：
//   1. **默认关**：`_statusTimeline` 为 null 时不分配、不保留任何东西，每次记录只判一次空。
//      关着时读数与引入它之前逐位相同（`SteadyStatePublishingDoesNotAllocate` 仍是 0 B/帧）。
//   2. **只记不判**：它不改变任何表、不改时序、不改伤害；只有报告读它。
//   3. **时刻是精确边界**：到期移除记在"推进段起点 + 剩余时长"，其余记在当前时钟（消失/死亡收尾
//      能拿到边界时也记边界）。因此事件**不按记录顺序**递增，必须按 `AtMs` 插入；同一毫秒保持
//      记录顺序。`StatusTimeline` 读出时已经是按时刻有序的，消费者不需要再排。
public sealed partial class SimulatedCombatWorld
{
    // 容量只是初始值；诊断模式不承诺零分配，只承诺"关着时零分配"。
    private const int StatusTimelineCapacity = 4_096;

    private List<DiagnosticStatusEvent>? _statusTimeline;

    /// <summary>这一场记录下来的状态时间轴，**按 `AtMs` 升序**；同一毫秒保持记录顺序。没打开诊断时是空表。</summary>
    public IReadOnlyList<DiagnosticStatusEvent> StatusTimeline =>
        _statusTimeline ?? (IReadOnlyList<DiagnosticStatusEvent>)Array.Empty<DiagnosticStatusEvent>();

    /// <summary>诊断是否打开。报告层用它区分"世界没记"与"世界记了但为空"。</summary>
    public bool IsStatusTimelineEnabled => _statusTimeline is not null;

    /// <summary>
    /// 打开状态时间轴（只在 setup 阶段调用）。重复打开是 no-op；`Reset` 清空已记录的事件但保持打开。
    /// </summary>
    public void EnableStatusTimeline() => _statusTimeline ??= new List<DiagnosticStatusEvent>(StatusTimelineCapacity);

    /// <summary>关掉状态时间轴并丢掉已记录的事件（回到"不分配"的默认形态）。</summary>
    public void DisableStatusTimeline() => _statusTimeline = null;

    // 记一条"此刻"发生的变化。关着时这一句只是一个 null 判断，不分配。
    private void RecordStatusChange(DiagnosticStatusChange change, uint statusId, ulong targetObjectId, long? remainingMs) =>
        InsertStatusEvent(new DiagnosticStatusEvent(_clock.ElapsedMs, statusId, targetObjectId, change, remainingMs));

    // 记一条"指定时刻"发生的变化（到期移除用：边界不一定是这一段末尾）。
    private void RecordStatusChangeAt(long atMs, DiagnosticStatusChange change, uint statusId, ulong targetObjectId,
        long? remainingMs) =>
        InsertStatusEvent(new DiagnosticStatusEvent(atMs, statusId, targetObjectId, change, remainingMs));

    // 按时刻插入（同一毫秒插在既有同刻事件之后，保持记录顺序）。到期边可能早于本步已记录的事件，
    // 所以不能只 `Add`；插入排序让 `StatusTimeline` 的"按发生顺序"是真的，消费者不必再 sort。
    private void InsertStatusEvent(in DiagnosticStatusEvent entry)
    {
        var timeline = _statusTimeline;
        if (timeline is null)
            return;
        var position = timeline.Count;
        while (position > 0 && timeline[position - 1].AtMs > entry.AtMs)
            position--;
        if (position == timeline.Count)
            timeline.Add(entry);
        else
            timeline.Insert(position, entry);
    }

    // 换场景时清历史：时间轴是"这一场"的账（与其余诊断账同一条口径），但保留"打开"这个开关。
    private void ClearStatusTimeline() => _statusTimeline?.Clear();
}
