namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 时间轴硬掩码的纯函数（计划 §2 "时间轴"特征与 §0 的手写协议层）。区间为半开 <c>[StartMs, EndMs)</c>，
/// 区间表由调用方给出（已按起点排序、不要求不重叠）。
/// </summary>
public static class LearnedTimelineMask
{
    /// <summary>tMs 是否落在任一 Forbidden 区段内。</summary>
    public static bool IsForbidden(long tMs, IReadOnlyList<(long StartMs, long EndMs)> forbidden)
    {
        for (var index = 0; index < forbidden.Count; index++)
        {
            var (start, end) = forbidden[index];
            if (tMs >= start && tMs < end)
                return true;
        }

        return false;
    }

    /// <summary>
    /// permitUntil：tMs 已在 Forbidden 内返回 tMs（立即不可行动）；否则返回 tMs 之后的下一个 Forbidden 起点；
    /// 之后没有 Forbidden 返回 <see cref="long.MaxValue"/>。
    /// </summary>
    public static long PermitUntil(long tMs, IReadOnlyList<(long StartMs, long EndMs)> forbidden)
    {
        if (IsForbidden(tMs, forbidden))
            return tMs;
        var next = long.MaxValue;
        for (var index = 0; index < forbidden.Count; index++)
        {
            var start = forbidden[index].StartMs;
            if (start > tMs && start < next)
                next = start;
        }

        return next;
    }
}
