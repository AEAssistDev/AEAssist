namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>一段爆发允许/禁止时段；半开区间。</summary>
/// <param name="StartMs">时段开始（含）。</param>
/// <param name="EndMs">时段结束（不含）。</param>
/// <param name="Mode">允许或禁止。</param>
public readonly record struct TimelineBurstWindow(long StartMs, long EndMs, TimelineBurstMode Mode)
{
    /// <summary>时段时长（毫秒）。</summary>
    public long DurationMs => EndMs - StartMs;
}
