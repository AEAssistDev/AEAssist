using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// R 读数的纯计算（闭式）：IJ 覆盖浪费、放血距溢出、距窗口、窗内威力占比、团辅命中、区间交并、at-cap 时长。
/// 不读世界、不进生产路径；输入全部来自重放的观测与事件表。
/// </summary>
public static class RReadMath
{
    /// <summary>一条 DoT 的满时长（45 秒，与 <see cref="LearnedDotFeatures"/> 的 15 跳 × 3 秒一致）。</summary>
    public const long DotDurationMs = LearnedDotFeatures.TickMs * LearnedDotFeatures.FullTicks;

    /// <summary>
    /// IJ 覆盖浪费（ms）：刷新把剩余时长重写成满时长，被覆盖掉的剩余即浪费。
    /// 剩余 ≤ 0（不在场）为 0；剩余超过满时长按满时长封顶。
    /// </summary>
    public static long OverwrittenMs(long remainingMs) => Math.Clamp(remainingMs, 0L, DotDurationMs);

    /// <summary>
    /// 放血距溢出（ms）：已满层返回 0；否则 = 距下一层恢复 + 剩余未满层数 × 单层复唱。
    /// 例：3 层上限、当前 1 层、下一层 4 000 ms、单层 15 000 ms → 4 000 + 1 × 15 000 = 19 000。
    /// </summary>
    public static long MsUntilOverflow(int charges, int maxCharges, long nextChargeMs, long perChargeMs)
    {
        if (maxCharges <= 0 || charges >= maxCharges)
            return 0L;
        var missing = maxCharges - charges;
        return Math.Max(0L, nextChargeMs) + (missing - 1) * Math.Max(0L, perChargeMs);
    }

    /// <summary>
    /// 距窗口（ms）：当前时刻已在某个窗内返回 0；否则返回下一个窗起点的距离；之后没有窗返回 <see cref="long.MaxValue"/>。
    /// </summary>
    public static long MsUntilWindowStart(long worldMs, IReadOnlyList<(long StartMs, long EndMs)> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        var nearest = long.MaxValue;
        for (var index = 0; index < windows.Count; index++)
        {
            var (start, end) = windows[index];
            if (worldMs >= start && worldMs < end)
                return 0L;
            if (start > worldMs && start - worldMs < nearest)
                nearest = start - worldMs;
        }

        return nearest;
    }

    /// <summary>
    /// 窗内威力占比：落在任一窗 [Start, End) 内的威力 ÷ 总威力；总威力为 0 时返回 null（不补 0）。
    /// </summary>
    public static double? PotencyInWindowShare(
        IReadOnlyList<(long StartMs, long EndMs)> windows,
        IReadOnlyList<(long AtMs, double Potency)> events)
    {
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(events);
        var total = 0d;
        var inside = 0d;
        for (var index = 0; index < events.Count; index++)
        {
            var (at, potency) = events[index];
            total += potency;
            if (IsInsideAny(at, windows))
                inside += potency;
        }

        return total > 0d ? inside / total : null;
    }

    /// <summary>落在 [start, end) 内的威力之和（单窗账用）。</summary>
    public static double PotencyWithin(long startMs, long endMs, IReadOnlyList<(long AtMs, double Potency)> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var sum = 0d;
        for (var index = 0; index < events.Count; index++)
        {
            var (at, potency) = events[index];
            if (at >= startMs && at < endMs)
                sum += potency;
        }

        return sum;
    }

    /// <summary>
    /// 快照命中团辅比例：施加时刻处于团辅支援窗的次数 ÷ 施加次数；无施加返回 null。
    /// </summary>
    public static double? SupportHitShare(IReadOnlyList<bool> supportAtApply)
    {
        ArgumentNullException.ThrowIfNull(supportAtApply);
        if (supportAtApply.Count == 0)
            return null;
        var hits = 0;
        for (var index = 0; index < supportAtApply.Count; index++)
        {
            if (supportAtApply[index])
                hits++;
        }

        return (double)hits / supportAtApply.Count;
    }

    /// <summary>
    /// 由"状态施加 / 移除"事件得到在场区间（半开）。只认 <see cref="DiagnosticStatusChange.Applied"/> 与
    /// <see cref="DiagnosticStatusChange.Removed"/>；<see cref="DiagnosticStatusChange.Refreshed"/> 不切断区间。
    /// 仍在场的区间在 <paramref name="endMs"/> 处封口。事件须按时间升序。
    /// </summary>
    public static List<(long StartMs, long EndMs)> ActiveIntervals(
        IReadOnlyList<(long AtMs, DiagnosticStatusChange Change)> events,
        long endMs)
    {
        ArgumentNullException.ThrowIfNull(events);
        var result = new List<(long StartMs, long EndMs)>();
        long? open = null;
        for (var index = 0; index < events.Count; index++)
        {
            var (at, change) = events[index];
            if (change == DiagnosticStatusChange.Applied && open is null)
            {
                open = at;
            }
            else if (change == DiagnosticStatusChange.Removed && open is { } start)
            {
                if (at > start)
                    result.Add((start, at));
                open = null;
            }
        }

        if (open is { } tail && endMs > tail)
            result.Add((tail, endMs));
        return result;
    }

    /// <summary>两组有序、不重叠的半开区间求交。</summary>
    public static List<(long StartMs, long EndMs)> Intersect(
        IReadOnlyList<(long StartMs, long EndMs)> left,
        IReadOnlyList<(long StartMs, long EndMs)> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var result = new List<(long StartMs, long EndMs)>();
        var i = 0;
        var j = 0;
        while (i < left.Count && j < right.Count)
        {
            var start = Math.Max(left[i].StartMs, right[j].StartMs);
            var end = Math.Min(left[i].EndMs, right[j].EndMs);
            if (end > start)
                result.Add((start, end));
            if (left[i].EndMs < right[j].EndMs)
                i++;
            else
                j++;
        }

        return result;
    }

    /// <summary>
    /// 放血 at-cap 时长（ms）：在 [<paramref name="fromMs"/>, <paramref name="toMs"/>) 内、放血已满层的时长（溢出中的恢复被浪费）。
    /// 用行边界采样近似：样本 i 的状态持续到样本 i+1；若第 i 行本身消耗放血（110/117/36975），该段不计满层。
    /// </summary>
    public static long AtCapMs(IReadOnlyList<RReadRowSample> samples, long fromMs, long toMs)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (toMs <= fromMs)
            return 0L;
        var total = 0L;
        for (var index = 0; index < samples.Count; index++)
        {
            var sample = samples[index];
            if (sample.WorldMs >= toMs)
                break;
            if (sample.Charges < sample.MaxCharges || sample.MaxCharges <= 0 || IsChargeSpender(sample.ActionId))
                continue;
            var segmentStart = Math.Max(sample.WorldMs, fromMs);
            var segmentEnd = index + 1 < samples.Count ? Math.Min(samples[index + 1].WorldMs, toMs) : toMs;
            if (segmentEnd > segmentStart)
                total += segmentEnd - segmentStart;
        }

        return total;
    }

    /// <summary>消耗放血层数的动作（Bloodletter / Rain of Death / Heartbreak Shot）。</summary>
    public static bool IsChargeSpender(uint actionId) => actionId is 110 or 117 or 36975;

    private static bool IsInsideAny(long at, IReadOnlyList<(long StartMs, long EndMs)> windows)
    {
        for (var index = 0; index < windows.Count; index++)
        {
            if (at >= windows[index].StartMs && at < windows[index].EndMs)
                return true;
        }

        return false;
    }
}
