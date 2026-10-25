namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>时间轴上的一段窗口；<see cref="EndMs"/> 是开区间。</summary>
/// <param name="StartMs">窗口开始（战斗毫秒，含）。</param>
/// <param name="EndMs">窗口结束（战斗毫秒，不含）。</param>
/// <param name="Window">这段窗口里“打不了”的种类。</param>
public readonly record struct TimelineSegment(long StartMs, long EndMs, TimelineWindowFlags Window)
{
    /// <summary>这段窗口的时长（毫秒）。</summary>
    public long DurationMs => EndMs - StartMs;
}
