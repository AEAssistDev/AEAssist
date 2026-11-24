namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 同刻事件总序的唯一出处：种类声明顺序、边界判定与排序键绑定都在这里，内核别处不许再写一份"谁先谁后"。
/// 契约要求同一毫秒内按 <c>(到期时刻, 事件种类序, 来源序号)</c> 全序结算；排序键只保证"按这个序比较"，
/// 序本身是独立事实，集中在这里则改序与测序都只有一个落点。
/// </summary>
public static class PlanEventOrder
{
    /// <summary>
    /// 事件种类的条数（枚举里固定这么多）。时间轴事件必须各有可落脚的种类，否则"已知的环境事件影响决策"
    /// 在推进路径上不成立（<see cref="PlanEventKind.DamageTaken"/> / <see cref="PlanEventKind.Knockback"/> /
    /// <see cref="PlanEventKind.PhaseChanged"/> 就是为此存在的三格）。
    /// 同一条理由的第三种形态：开怪时刻不在推进路径上时，"等开怪再开"在搜索空间里不存在，由
    /// <see cref="PlanEventKind.PullBoundary"/> 补上；它必须排在 WaitBoundary 之前（契约：派生事件最后结算），
    /// 所以 WaitBoundary 的值是 19。
    /// </summary>
    public const int KindCount = 20;

    /// <summary>全部种类按结算顺序排列：下标即"第几个结算"。边界测试逐项比对这份表与枚举，任何一侧被改动都会当场红。</summary>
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

    /// <summary>两个种类在同一毫秒里谁先结算：负数表示 <paramref name="left"/> 先。</summary>
    public static int Compare(PlanEventKind left, PlanEventKind right) => OrderOf(left).CompareTo(OrderOf(right));

    /// <summary>种类 <paramref name="earlier"/> 是否先于 <paramref name="later"/> 结算（只在两者同刻时有意义，故不做时间判断）。</summary>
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
