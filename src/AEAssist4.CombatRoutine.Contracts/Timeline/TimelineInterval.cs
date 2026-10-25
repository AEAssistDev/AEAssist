namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>一个半开区间；用于目标的可选中时段。</summary>
/// <param name="StartMs">区间开始（含）。</param>
/// <param name="EndMs">区间结束（不含）。</param>
public readonly record struct TimelineInterval(long StartMs, long EndMs)
{
    /// <summary>区间时长（毫秒）。</summary>
    public long DurationMs => EndMs - StartMs;
}
