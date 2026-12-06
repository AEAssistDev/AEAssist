namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 内核所有固定容量的唯一出处。状态容器必须是"复制不分配"的纯值，所以每处线性存储都要一个先算好的上界。
/// 这些是容量不是策略：超过容量一律按"截断 + 显式缺口"处理（记 <see cref="PlanFactConfidence.Unknown"/> 或直接抛），绝不静默丢事实。
/// </summary>
public static class PlanCapacity
{
    /// <summary>自己身上跟踪的 buff/proc 条数上限。</summary>
    public const int SelfStatuses = 16;

    /// <summary>
    /// 自己复唱组/充能的上限，必须装得下事实表里的全部不同组键。
    /// 少写一个组的症状是该动作在推演里没有冷却、可以连打，且不会有任何断言变红。
    /// </summary>
    public const int RecastGroups = 24;

    /// <summary>
    /// 量谱字段槽位上限，必须覆盖事实表声明的字段；表满时 <c>SetGauge</c> 返回 <c>false</c>，不抛也不报。
    /// </summary>
    public const int GaugeSlots = 16;

    /// <summary>每个敌人身上跟踪的 DoT/状态条数上限；与 <see cref="Enemies"/> 的乘积受状态字节预算约束。</summary>
    public const int EnemyStatusesPerEnemy = 4;

    /// <summary>
    /// 跟踪"每个动作成功提交了几次"的槽位上限，必须装下事实表的全部动作。
    /// 容量不足时 <see cref="PlannerState.RecordActionUse"/> 抛，不静默不记。
    /// </summary>
    public const int ActionUseCounters = 40;

    /// <summary>
    /// 状态里跟踪的义务条数上限。超容量时 <see cref="PlannerState.TryAddObligation"/> 返回 <c>false</c>（不抛），
    /// 但调用方必须把"没登记上"记成一条缺口，不能当成"这个窗口没有义务"。
    /// </summary>
    public const int Obligations = 8;

    /// <summary>跟踪的敌人条数上限；槽位按最大血量降序，前两位就是主目标 / 副目标。</summary>
    public const int Enemies = 8;

    /// <summary>已知环境事件（伤害 / 击退 / 可攻击区间边界）条数上限。</summary>
    public const int TimelineEvents = 32;

    /// <summary>在途动作槽位数上限（已提交未生效 + 已生效未确认）。</summary>
    public const int InFlight = 4;

    /// <summary>约束集里内联的约束条数上限。</summary>
    public const int Constraints = 32;

    /// <summary>
    /// 一个状态最多的候选动作数（GCD + oGCD + 道具 + 药水 + 等待）。
    /// 超过它必须报告截断（<see cref="IPlanningKernel.CandidateActions"/> 的 <c>truncated</c> 出参），否则一次缩水的搜索会自称穷举。
    /// </summary>
    public const int CandidateActions = 64;

    /// <summary>
    /// 一次转移最多保留的结算事件条数。收集器满了置 <c>Overflowed</c>，调用方必须据此知道"看到的不是全部"。
    /// </summary>
    public const int EmittedEvents = 128;
}
