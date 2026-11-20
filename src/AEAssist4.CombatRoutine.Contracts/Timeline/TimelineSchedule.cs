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
        : this(lengthMs, segments, dotBlacklist, targets, burstWindows, null)
    {
    }

    private TimelineSchedule(
        long lengthMs,
        IReadOnlyList<TimelineSegment> segments,
        IReadOnlyList<TimelineDotBlacklistEntry> dotBlacklist,
        IReadOnlyList<TimelineTarget> targets,
        IReadOnlyList<TimelineBurstWindow> burstWindows,
        BardResponse? response)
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
        Response = response;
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

    /// <summary>
    /// 加载方读到的应对轴；null = 这份时间轴没有应对轴。
    ///
    /// <para>
    /// 这只是**送达通道**：文件由宿主读（ACR 包不读文件），应对轴里的爆发时段经
    /// <see cref="WithBurstWindows"/> 贴回快照，排班与两个容差则留在这里，由包翻译成
    /// `SchedulePlan` / `BardPolicyParameters`。一份应对轴只服务它被解出来的那张副本轴，
    /// 是否对得上由加载方在贴窗时验过（`TimelineResponseWindows.Bind`）；包侧再验一次时，
    /// 用 <see cref="WithBurstWindows"/> 传空表还原"贴窗之前"的哈希。
    /// </para>
    /// </summary>
    public BardResponse? Response { get; }

    /// <summary>
    /// 带上爆发时段的副本。
    ///
    /// <para>
    /// 副本轴（schema 3）**不再携带**爆发时段——那是角色行为，属于应对轴。落盘时它住在
    /// `acr/config/responses/&lt;fight-id&gt;.json`，由加载方读出来贴回这份快照上，
    /// 于是"两个文件、一份内存快照"：文件分开，消费方看到的仍是一份完整时间轴。
    /// </para>
    /// </summary>
    /// <param name="burstWindows">应对轴给的爆发时段。</param>
    public TimelineSchedule WithBurstWindows(IReadOnlyList<TimelineBurstWindow> burstWindows)
    {
        ArgumentNullException.ThrowIfNull(burstWindows);
        return new TimelineSchedule(LengthMs, Segments, DotBlacklist, Targets, burstWindows, Response);
    }

    /// <summary>带上应对轴本体的副本（其余字段不变）。</summary>
    /// <param name="response">加载方读到的应对轴；null 表示这份时间轴没有应对轴。</param>
    public TimelineSchedule WithResponse(BardResponse? response) =>
        new(LengthMs, Segments, DotBlacklist, Targets, BurstWindows, response);
}
