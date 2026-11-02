namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 同刻事件**总序**的唯一出处：种类声明顺序、边界判定与排序键绑定都在这里，
/// 内核别处不许再写一份"谁先谁后"。
///
/// <para>
/// 契约（<c>docs/contracts/planner-v1.md</c> "时间与时钟"）：同一毫秒内按
/// <c>(到期时刻, 事件种类序, 来源序号)</c> 全序结算，种类序在 <see cref="PlanEventOrder"/> 里写死并有边界测试。
/// </para>
/// <para>
/// **为什么总序要有一个专门的类型而不是散在比较器里**：排序键（<see cref="PlanEventKey"/>）只保证
/// "按这个序比较"，序本身是独立事实。把它集中在这里，改序与测序都只有一个落点。
/// </para>
/// </summary>
public static class PlanEventOrder
{
    /// <summary>
    /// 事件种类的条数（枚举里固定这么多）。
    ///
    /// <para>
    /// 16 → 19（2026-10-29）：补上 <see cref="PlanEventKind.DamageTaken"/>、
    /// <see cref="PlanEventKind.Knockback"/>、<see cref="PlanEventKind.PhaseChanged"/> 三格。
    /// 补它们的理由不是"枚举里缺点东西"，而是时间轴事件在此之前**没有可落脚的种类**，
    /// 于是"已知的环境事件影响决策"这句话在推进路径上始终不成立。排序理由写在
    /// <see cref="PlanEventKind"/> 自己的文档里。
    /// </para>
    /// <para>
    /// 19 → 20（2026-11-03）：补上 <see cref="PlanEventKind.PullBoundary"/>。
    /// 同一条理由的第三种形态：开怪时刻不在推进路径上，于是"等开怪再开"这条路
    /// **在搜索空间里不存在**（读数与两种被否掉的改法写在那个枚举成员的文档里）。
    /// 它必须排在 <see cref="PlanEventKind.WaitBoundary"/> **之前**（契约：派生事件最后结算），
    /// 于是 `WaitBoundary` 从 18 顺延到 19——那两格的相对次序没有变，只是让出了下标。
    /// </para>
    /// </summary>
    public const int KindCount = 20;

    /// <summary>
    /// 全部种类按结算顺序排列：下标即"第几个结算"。边界测试逐项比对这份表与枚举，
    /// 任何一侧被改动都会当场红。
    /// </summary>
    public static ReadOnlySpan<PlanEventKind> KindsInOrder =>
    [
        PlanEventKind.CombatTerminal,
        PlanEventKind.ActionConfirmed,
        PlanEventKind.ActionFailed,
        PlanEventKind.CastFinished,
        PlanEventKind.AnimationLockEnded,
        PlanEventKind.GcdReady,
        PlanEventKind.ChargeRestored,
        PlanEventKind.StatusApplied,
        PlanEventKind.BuffExpired,
        PlanEventKind.DotTick,
        PlanEventKind.DamageTaken,
        PlanEventKind.Knockback,
        PlanEventKind.EnemyAppeared,
        PlanEventKind.PhaseChanged,
        PlanEventKind.EnemyTargetabilityChanged,
        PlanEventKind.EnemyDisappeared,
        PlanEventKind.RandomResolution,
        PlanEventKind.ObligationDeadline,
        PlanEventKind.PullBoundary,
        PlanEventKind.WaitBoundary
    ];

    /// <summary>某个种类的结算序（0 最靠前）。返回值与 <see cref="PlanEventKey"/> 用的字节序一致。</summary>
    public static int OrderOf(PlanEventKind kind) => (byte)kind;

    /// <summary>
    /// 两个种类在同一毫秒里谁先结算：负数表示 <paramref name="left"/> 先。
    /// </summary>
    public static int Compare(PlanEventKind left, PlanEventKind right) => OrderOf(left).CompareTo(OrderOf(right));

    /// <summary>
    /// 给定时刻是否"种类 <paramref name="earlier"/> 先于 <paramref name="later"/> 结算"。
    /// 只在两者同刻时才有意义，所以这里不做时间判断，只答顺序。
    /// </summary>
    public static bool Precedes(PlanEventKind earlier, PlanEventKind later) => OrderOf(earlier) < OrderOf(later);

    /// <summary>两个事件按 <c>(到期时刻, 种类序, 来源序号)</c> 比较；负数表示 <paramref name="left"/> 先结算。</summary>
    public static int Compare(in PlanEventKey left, in PlanEventKey right) => left.CompareTo(right);

    /// <summary>把一批事件按总序排好写进目标区（<see cref="IComparable{T}"/> 即 <see cref="PlanEventKey.CompareTo"/>）。</summary>
    public static void Sort(Span<PlanEventKey> events) => events.Sort();

    /// <summary>
    /// 建一个排序键；<paramref name="dueAtMs"/> 未知（<see cref="PlannerClock.UnknownMs"/>）时抛——
    /// 排在"不知道什么时候"的事件会让整个事件驱动推进失去意义。
    /// </summary>
    public static PlanEventKey Key(long dueAtMs, PlanEventKind kind, int sourceOrdinal = 0)
    {
        if (!PlannerClock.IsKnown(dueAtMs))
            throw new ArgumentOutOfRangeException(nameof(dueAtMs), dueAtMs, "An event with an unknown due time cannot enter the queue.");
        return new(dueAtMs, kind, sourceOrdinal);
    }
}
