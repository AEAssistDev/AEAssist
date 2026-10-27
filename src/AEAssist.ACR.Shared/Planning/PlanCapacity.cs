namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 内核所有**固定容量**的唯一出处。P0 的状态容器必须是"复制不分配"的纯值，
/// 所以每一处线性存储都要一个先算好的上界；把这些数字集中在一个类型里，
/// 才能保证"状态有多大"只有一个答案，而不是散在十几个字段声明上各写一遍。
///
/// <para>
/// 这些数字是**容量**不是**策略**：超过容量一律按"截断 + 显式缺口"处理（记
/// <see cref="PlanFactConfidence.Unknown"/> 或直接抛），绝不静默丢事实。
/// </para>
/// </summary>
public static class PlanCapacity
{
    /// <summary>自己身上跟踪的 buff/proc 条数上限。</summary>
    public const int SelfStatuses = 16;

    /// <summary>自己的复唱组/充能条数上限。</summary>
    public const int RecastGroups = 12;

    /// <summary>
    /// 量谱字段槽位上限。
    ///
    /// <para>
    /// 16 = 诗人 12 个字段（见 <see cref="PlanGaugeField"/>）留 4 格余量，够第二职业在
    /// 不加容量的前提下先落地一版。**不是"越多越好"**：这张表内联在
    /// <see cref="PlannerState"/> 里，每格 24 字节，16 格就是 384 字节，
    /// 是要从 8 KiB 预算里真金白银让出来的。
    /// </para>
    /// </summary>
    public const int GaugeSlots = 16;

    /// <summary>每个敌人身上跟踪的 DoT/状态条数上限。</summary>
    public const int EnemyStatusesPerEnemy = 8;

    /// <summary>跟踪的敌人条数上限。双目标副本 + 未来的多目标留余量。</summary>
    public const int Enemies = 4;

    /// <summary>已知环境事件（伤害/击退/可攻击区间边界）条数上限。</summary>
    public const int TimelineEvents = 32;

    /// <summary>状态里内联保留的事件队列条数上限。</summary>
    public const int EventQueue = 16;

    /// <summary>在途动作槽位数上限（已提交未生效 + 已生效未确认）。</summary>
    public const int InFlight = 4;

    /// <summary>约束集里内联的约束条数上限。</summary>
    public const int Constraints = 32;

    /// <summary>一次等待生成最多接受多少个"有意义时刻"作为输入。</summary>
    public const int MeaningfulInstants = 64;

    /// <summary>一次等待生成最多产出多少个候选（默认策略下的硬上界）。</summary>
    public const int WaitCandidates = 8;

    /// <summary>
    /// 一个状态最多能有多少个候选动作（GCD + oGCD + 道具 + 药水 + 等待）。
    /// 内核的 <see cref="IPlanningKernel.CandidateActions"/> 与 oracle 的候选缓冲都用它定尺寸；
    /// 超过它**必须**报告截断（该方法的 <c>truncated</c> 出参），否则一次缩水的搜索会自称穷举。
    /// </summary>
    public const int CandidateActions = 64;

    /// <summary>不可行证据里最多列举多少条冲突方。</summary>
    public const int ConflictParties = 4;

    /// <summary>一个规划结果最多携带多少条不可行证据。</summary>
    public const int InfeasibilityEvidence = 4;

    /// <summary>
    /// 状态结构的**字节预算**（P0 的设计约束，不是运行时检查）。超过它就说明某处把
    /// 一个定点问题写成了"每帧复制一张大表"，P5 的每决策分配门会先撞在这里。
    /// </summary>
    public const int StateByteBudget = 8 * 1024;
}
