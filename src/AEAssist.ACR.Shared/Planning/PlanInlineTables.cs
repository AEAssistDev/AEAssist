namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 状态里一组**固定容量**内联数组的唯一实现手法：`[InlineArray]` 把缓冲区直接放进结构体，
/// 因此 <see cref="PlannerState"/> 的复制是一次纯值拷贝、不再分配堆数组。
///
/// <para>
/// 与 `src/AEAssist.ACR.BardAI/Ai/Search/ActionTables.cs` 同一口径。**不要对含这些表的类型调用默认
/// `Equals`/`GetHashCode`**：`[InlineArray]` 的生成实现会抛 <c>NotSupportedException</c>。
/// 需要比较状态时自己写逐字段比较（<see cref="PlannerState"/> 就是这么做的）。
/// </para>
/// </summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.RecastGroups)]
public struct PlanRecastSlotTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanRecastSlot _element0;
}

/// <summary>自己身上 buff/proc 的固定容量内联表（容量 <see cref="PlanCapacity.SelfStatuses"/>）。</summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.SelfStatuses)]
public struct PlanStatusSlotTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanStatusSlot _element0;
}

/// <summary>一个敌人身上的状态表（容量 <see cref="PlanCapacity.EnemyStatusesPerEnemy"/>）。</summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.EnemyStatusesPerEnemy)]
public struct PlanEnemyStatusTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanStatusSlot _element0;
}

/// <summary>敌人数组（容量 <see cref="PlanCapacity.Enemies"/>）。</summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.Enemies)]
public struct PlanEnemyTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanEnemySlot _element0;
}

/// <summary>事件队列的内联缓冲（成对死件，<see cref="PlannerState"/> 未内联此表，生产无引用；为测试兼容暂保留，标记已过时）。</summary>
[Obsolete("Dead code with no production consumer; retained only for test compatibility.")]
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.EventQueue)]
public struct PlanEventKeyTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanEventKey _element0;
}

/// <summary>在途动作的内联缓冲（容量 <see cref="PlanCapacity.InFlight"/>）。</summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.InFlight)]
public struct PlanInFlightTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanInFlightEntry _element0;
}

/// <summary>
/// 量谱字段槽位的内联表（容量 <see cref="PlanCapacity.GaugeSlots"/>）。
///
/// <para>
/// 与其它表同一个理由：内联进结构体，复制零分配。**不要对它调用默认 <c>Equals</c>/<c>GetHashCode</c>**。
/// </para>
/// </summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.GaugeSlots)]
public struct PlanGaugeSlotTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanGaugeSlot _element0;
}

/// <summary>已知环境事件的内联缓冲（容量 <see cref="PlanCapacity.TimelineEvents"/>）。</summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.TimelineEvents)]
public struct PlanTimelineEventTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanTimelineEvent _element0;
}

/// <summary>
/// 动作提交次数表的内联缓冲（容量 <see cref="PlanCapacity.ActionUseCounters"/>）。
///
/// <para>
/// 8 字节/格（<c>int ActionId</c> + <c>int Count</c> 各 4 字节）、40 格 = 320 字节，
/// 从 8 KiB 预算里让出来。**不要选"按动作 id 直接索引"的数组**：那要 36978 格。
/// </para>
/// </summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.ActionUseCounters)]
public struct PlanActionUseTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanActionUseCounter _element0;
}

/// <summary>
/// 义务槽位的内联表（容量 <see cref="PlanCapacity.Obligations"/>）。
///
/// <para>
/// 与其它内联表同一个理由：复制零分配，且"复制后两份互不影响"是语言保证。
/// **不要对它调用默认 <c>Equals</c>/<c>GetHashCode</c>**（`[InlineArray]` 会抛）。
/// </para>
/// </summary>
[System.Runtime.CompilerServices.InlineArray(PlanCapacity.Obligations)]
public struct PlanObligationTable
{
    // 唯一元素；[InlineArray] 要求恰好一个实例字段。
    private PlanObligationSlot _element0;
}