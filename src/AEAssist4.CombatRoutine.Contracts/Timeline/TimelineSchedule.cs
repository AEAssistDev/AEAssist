namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 一份纯值时间轴：战斗总长、全局窗口、DoT 黑名单、目标表与爆发时段。
/// 它只描述数据；解析、校验与绑定 live actor 由消费方完成。
/// </summary>
public sealed class TimelineSchedule
{
    /// <summary>构造一份时间轴；列表会被复制，调用方之后改自己的列表不影响这里。</summary>
    /// <param name="lengthMs">战斗总长（毫秒）。</param>
    /// <param name="segments">全局窗口。</param>
    /// <param name="dotBlacklist">无法施加 DoT 的单位。</param>
    /// <param name="targets">目标表；可以为空（退化成单目标 + 全局窗口）。</param>
    /// <param name="burstWindows">爆发允许/禁止时段。</param>
    public TimelineSchedule(
        long lengthMs,
        IReadOnlyList<TimelineSegment> segments,
        IReadOnlyList<TimelineDotBlacklistEntry> dotBlacklist,
        IReadOnlyList<TimelineTarget> targets,
        IReadOnlyList<TimelineBurstWindow> burstWindows)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lengthMs);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(dotBlacklist);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(burstWindows);

        LengthMs = lengthMs;
        Segments = segments.ToArray();
        DotBlacklist = dotBlacklist.ToArray();
        Targets = targets.ToArray();
        BurstWindows = burstWindows.ToArray();
    }

    /// <summary>战斗总长（毫秒）。</summary>
    public long LengthMs { get; }

    /// <summary>全局窗口（不可选中/免疫/锁行动/死亡）。</summary>
    public IReadOnlyList<TimelineSegment> Segments { get; }

    /// <summary>无法施加 DoT 的单位。</summary>
    public IReadOnlyList<TimelineDotBlacklistEntry> DotBlacklist { get; }

    /// <summary>目标表；空 = 只有单目标 + 全局窗口。</summary>
    public IReadOnlyList<TimelineTarget> Targets { get; }

    /// <summary>爆发允许/禁止时段。</summary>
    public IReadOnlyList<TimelineBurstWindow> BurstWindows { get; }
}
