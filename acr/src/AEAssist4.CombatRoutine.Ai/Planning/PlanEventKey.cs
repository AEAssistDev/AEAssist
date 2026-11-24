namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 事件队列键：<c>(DueAtMs, Kind, SourceOrdinal)</c>。全序由 <see cref="CompareTo"/> 定义、<c>&lt;</c>/<c>&gt;</c> 也走它，
/// 所以事件队列不需要任何自定义比较器。来源序号必须唯一到"同一来源的同一机制"这一级：两发 oGCD 各按自己的
/// 效果时间推进，靠这个分量拆开（效果时刻恰好相同则机制有责任给出不同的序号）。
/// </summary>
public readonly record struct PlanEventKey(
    // 到期时刻（战斗毫秒）。未知时刻不允许进队。
    long DueAtMs,
    // 事件种类；数值就是同刻结算序。
    PlanEventKind Kind,
    // 来源序号：由机制给出，同一机制内单调递增。
    int SourceOrdinal) : IComparable<PlanEventKey>
{
    /// <summary>按 <c>(到期时刻, 种类序, 来源序号)</c> 全序比较：三个分量依次比，没有"相等但有歧义"的情况。</summary>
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
}
