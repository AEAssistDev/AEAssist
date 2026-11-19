namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 事件队列键：<c>(DueAtMs, Kind, SourceOrdinal)</c>。
///
/// <para>
/// 同刻事件的顺序是契约（见 <see cref="PlanEventKind"/> 的说明）。这个类型把
/// <c>(到期时刻, 事件种类序, 来源序号)</c> 三元组包成一个**唯一**的排序键：
/// 全序由 <see cref="CompareTo"/> 定义，`<`/`>` 也走它，所以事件队列不需要任何自定义比较器。
/// </para>
/// <para>
/// **来源序号必须唯一到"同一来源的同一机制"这一级**：两发 oGCD 各按自己的效果时间推进，
/// 不视为同刻生效，正是靠这个分量把它们拆开（它们的效果时刻不同，走了第一个分量；
/// 若效果时刻恰好相同，则机制有责任给出不同的来源序号）。
/// </para>
/// </summary>
public readonly record struct PlanEventKey(
    // 到期时刻（战斗毫秒）。未知时刻不允许进队。
    long DueAtMs,
    // 事件种类；数值就是同刻结算序。
    PlanEventKind Kind,
    // 来源序号：由机制给出，同一机制内单调递增。
    int SourceOrdinal) : IComparable<PlanEventKey>
{
    /// <summary>按 <c>(到期时刻, 种类序, 来源序号)</c> 全序比较。三个分量依次比较，没有"相等但有歧义"的情况。</summary>
    public int CompareTo(PlanEventKey other)
    {
        var byDue = DueAtMs.CompareTo(other.DueAtMs);
        if (byDue != 0)
            return byDue;
        var byKind = ((byte)Kind).CompareTo((byte)other.Kind);
        return byKind != 0 ? byKind : SourceOrdinal.CompareTo(other.SourceOrdinal);
    }

    /// <summary>严格小于。</summary>
    public static bool operator <(PlanEventKey left, PlanEventKey right) => left.CompareTo(right) < 0;

    /// <summary>严格大于。</summary>
    public static bool operator >(PlanEventKey left, PlanEventKey right) => left.CompareTo(right) > 0;

    /// <summary>小于或等于。</summary>
    public static bool operator <=(PlanEventKey left, PlanEventKey right) => left.CompareTo(right) <= 0;

    /// <summary>大于或等于。</summary>
    public static bool operator >=(PlanEventKey left, PlanEventKey right) => left.CompareTo(right) >= 0;

    /// <summary>这个事件是否严格发生在给定时刻之后（用于"下一个事件一定在未来"）。</summary>
    public bool IsAfter(long nowMs) => DueAtMs > nowMs;

    /// <summary>这个事件是否已经到期（含恰好等于）。</summary>
    public bool HasElapsedAt(long nowMs) => nowMs >= DueAtMs;
}
