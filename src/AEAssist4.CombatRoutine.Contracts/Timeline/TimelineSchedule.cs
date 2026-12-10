namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 一份纯值时间轴：战斗总长、全局窗口、DoT 黑名单、目标表、爆发时段、机制事件、阶段图与可选的原始应对轴载荷。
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
        : this(lengthMs, segments, dotBlacklist, targets, burstWindows, [], null, null)
    {
    }

    /// <summary>构造一份包含副本机制事件与阶段图的完整时间轴。</summary>
    public TimelineSchedule(
        long lengthMs,
        IReadOnlyList<TimelineSegment> segments,
        IReadOnlyList<TimelineDotBlacklistEntry> dotBlacklist,
        IReadOnlyList<TimelineTarget> targets,
        IReadOnlyList<TimelineBurstWindow> burstWindows,
        IReadOnlyList<TimelineEncounterEvent> events,
        TimelinePhaseGraph? phaseGraph = null)
        : this(lengthMs, segments, dotBlacklist, targets, burstWindows, events, phaseGraph, null)
    {
    }

    private TimelineSchedule(
        long lengthMs,
        IReadOnlyList<TimelineSegment> segments,
        IReadOnlyList<TimelineDotBlacklistEntry> dotBlacklist,
        IReadOnlyList<TimelineTarget> targets,
        IReadOnlyList<TimelineBurstWindow> burstWindows,
        IReadOnlyList<TimelineEncounterEvent> events,
        TimelinePhaseGraph? phaseGraph,
        TimelineResponsePayload? responsePayload)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lengthMs);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(dotBlacklist);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(burstWindows);
        ArgumentNullException.ThrowIfNull(events);

        LengthMs = lengthMs;
        Segments = segments.ToArray();
        DotBlacklist = dotBlacklist.ToArray();
        Targets = targets.ToArray();
        BurstWindows = burstWindows.ToArray();
        Events = events.ToArray();
        PhaseGraph = phaseGraph;
        ResponsePayload = responsePayload;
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

    /// <summary>副本机制事件表（按声明顺序）。</summary>
    public IReadOnlyList<TimelineEncounterEvent> Events { get; }

    /// <summary>可选阶段图；null 表示不基于阶段状态机运行。</summary>
    public TimelinePhaseGraph? PhaseGraph { get; }

    /// <summary>
    /// 加载方读到的原始应对轴载荷（职业无关）；null = 这份时间轴没有应对轴。
    ///
    /// <para>
    /// 这是宿主到 ACR 包的只读送达通道：文件由宿主读（ACR 包不读文件），应对轴的通用爆发时段经
    /// <see cref="WithBurstWindows"/> 贴回快照，完整原始 JSON 与哈希留在 <see cref="ResponsePayload"/>，
    /// 由各职业包自行解析其职业专属排班与参数。
    /// </para>
    /// </summary>
    public TimelineResponsePayload? ResponsePayload { get; }

    /// <summary>
    /// 带上爆发时段的副本。
    ///
    /// <para>
    /// 副本轴不携带爆发时段——那是角色行为，属于应对轴/职业轴。落盘时它住在
    /// `responses/&lt;fight-id&gt;.json` 或 `.job.json`，由加载方读出来贴回这份快照上，
    /// 于是"两个文件、一份内存快照"：文件分开，消费方看到的仍是一份完整时间轴。
    /// </para>
    /// </summary>
    /// <param name="burstWindows">应对轴给的爆发时段。</param>
    public TimelineSchedule WithBurstWindows(IReadOnlyList<TimelineBurstWindow> burstWindows)
    {
        ArgumentNullException.ThrowIfNull(burstWindows);
        return new TimelineSchedule(LengthMs, Segments, DotBlacklist, Targets, burstWindows, Events, PhaseGraph, ResponsePayload);
    }

    /// <summary>带上原始应对轴载荷的副本（其余字段不变）。</summary>
    /// <param name="responsePayload">加载方读到的原始应对轴载荷；null 表示没有应对轴。</param>
    public TimelineSchedule WithResponsePayload(TimelineResponsePayload? responsePayload) =>
        new(LengthMs, Segments, DotBlacklist, Targets, BurstWindows, Events, PhaseGraph, responsePayload);

    /// <summary>带上阶段图的副本（其余字段不变）。</summary>
    public TimelineSchedule WithPhaseGraph(TimelinePhaseGraph? phaseGraph) =>
        new(LengthMs, Segments, DotBlacklist, Targets, BurstWindows, Events, phaseGraph, ResponsePayload);
}
