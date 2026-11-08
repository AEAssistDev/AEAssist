using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 时间轴上一个窗口里"打不了"的种类。三个标志正交，可以同时成立：
///
/// * <see cref="Untargetable"/>：目标不可选中（Boss 上天/离场）。帧里该实体的 `IsTargetable` 变 false，
///   提交一律 `TargetResolutionFailed`——这是"看不见"。
/// * <see cref="Invulnerable"/>：能选中、能提交，但伤害事件不成立（伤害账、威力账都不动）。
///   这是"打了没用"，与"看不见"是两件事：前者是选择的错，后者不是。
/// * <see cref="ActionLocked"/>：玩家自己动不了（被锁/演出）。所有动作报不就绪，提交失败。
///
/// 为什么分成三个而不是一个"Boss 不可打"：它们对策略的含义不同——上天时按 GCD 停手是零损失，
/// 免疫时停手才有价值（打出去的动作会被吞掉），锁行动时根本轮不到选择。训练信号要能分开这三件事，
/// 否则"在免疫里打了一发"和"在天上按了一发"会被记成同一种丢分。
/// </summary>
[Flags]
public enum FightWindow : byte
{
    /// <summary>正常窗口：能选中、能打、伤害照常结算。</summary>
    None = 0,

    /// <summary>目标不可选中（Boss 上天）。</summary>
    Untargetable = 1,

    /// <summary>伤害免疫（能选中、能打，但打出去没有伤害）。</summary>
    Invulnerable = 2,

    /// <summary>玩家被锁行动（连按键都发不出去）。</summary>
    ActionLocked = 4,

    /// <summary>
    /// 玩家死亡 / 等待复活。对"能不能打"的含义与 <see cref="ActionLocked"/> 相同，
    /// 额外的语义只在进入窗口的那一刻发生一次：清掉玩家身上的状态（buff / 歌 / proc）并把量谱
    /// 打回初值，复唱表不动。需求里那句"死亡清 buff 不清 CD"就是这个标志。
    /// </summary>
    PlayerDead = 8,
}

/// <summary>时间轴上一段窗口。<see cref="EndMs"/> 是开区间：`[StartMs, EndMs)`。</summary>
/// <param name="StartMs">窗口开始（模拟毫秒，含）。</param>
/// <param name="EndMs">窗口结束（模拟毫秒，不含）。</param>
/// <param name="Window">这段窗口里"打不了"的种类。</param>
public readonly record struct FightSegment(long StartMs, long EndMs, FightWindow Window)
{
    /// <summary>这段窗口的时长（毫秒）。</summary>
    public long DurationMs => EndMs - StartMs;
}

/// <summary>
/// 一场战斗的外部时间轴：什么时候不能打写成数据，与权重、与职业都无关。
///
/// 它取代的是"把机制写成代码"的路子——那样每换一场战斗就要改一次推演。这里是纯数据：
/// 世界在 `Advance` 时按它翻转目标的可选中位、免疫与锁行动，并顺手记下"被迫空转"与
/// "免疫"的累计时长（`SimulatedCombatWorld.ForcedIdleMs` / `InvulnerableMs`）。
///
/// 它首先是环境的机制：世界按它翻转目标的可选中位、免疫与锁行动，并记下"被迫空转"与
/// "免疫"的累计时长。策略不会自己读到这张表——它能拿到的只有帧里的事实（目标还能不能选中、
/// 这个动作放不放得出去），以及玩家/插件额外喂给它的一份等价时间轴
/// （`AEAssist.ACR.BardAI` 的 `BardTimeline`）。两者的区别是本质的：前者是"看得见"，
/// 后者是"知道未来"，而"知道未来值多少"正是免疫窗口要量的事。
/// </summary>
public sealed class FightSchedule
{
    /// <summary>全程可打：没有窗口的推演用它（木桩基线）。</summary>
    public static FightSchedule Free { get; } = new([]);

    private readonly FightSegment[] _segments;

    /// <summary>按开始时间升序、互不重叠地声明若干窗口。</summary>
    /// <param name="segments">窗口列表（会复制一份，调用方之后改自己的列表不影响这里）。</param>
    /// <param name="lengthMs">
    /// 这场战斗的总时长（0 = 未声明，由调用方按最后一个窗口推）。它是战斗数据的一部分：
    /// "打到什么时候"与"什么时候打不了"是两条独立的事实，混成一个会让"最后一段窗口之后还有
    /// 三分钟"的场次被截断（生成的场次就踩过这个坑，见 `FightSchedules.Generated`）。
    /// </param>
    public FightSchedule(IReadOnlyList<FightSegment> segments, long lengthMs = 0)
        : this(segments, lengthMs, null)
    {
    }

    /// <summary>从统一时间轴构建：窗口保留为 <see cref="FightSegment"/>，目标/黑名单/爆发时段留在 <see cref="Timeline"/>。</summary>
    public FightSchedule(TimelineSchedule timeline)
        : this(ToFightSegments(timeline), timeline.LengthMs, timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
    }

    private FightSchedule(IReadOnlyList<FightSegment> segments, long lengthMs, TimelineSchedule? timeline)
    {
        ArgumentNullException.ThrowIfNull(segments);
        _segments = new FightSegment[segments.Count];
        for (var index = 0; index < segments.Count; index++)
            _segments[index] = segments[index];

        for (var index = 0; index < _segments.Length; index++)
        {
            var segment = _segments[index];
            if (segment.EndMs <= segment.StartMs)
                throw new ArgumentException($"窗口 [{segment.StartMs}, {segment.EndMs}) 的结束不晚于开始。", nameof(segments));
            if (segment.Window == FightWindow.None)
                throw new ArgumentException($"窗口 [{segment.StartMs}, {segment.EndMs}) 没有声明任何打不了的类型。", nameof(segments));
            if (index > 0 && segment.StartMs < _segments[index - 1].EndMs)
                throw new ArgumentException(
                    $"窗口 [{segment.StartMs}, {segment.EndMs}) 与上一段 {_segments[index - 1]} 重叠或没有升序。", nameof(segments));
        }

        if (lengthMs > 0 && lengthMs < LastEndMs)
            throw new ArgumentException($"声明总长 {lengthMs}ms 早于最后一个窗口结束 {LastEndMs}ms。", nameof(lengthMs));
        LengthMs = lengthMs;
        Timeline = timeline ?? new TimelineSchedule(lengthMs, ToTimelineSegments(_segments), [], [], []);
    }

    /// <summary>
    /// 目标站位表（可选）。null = 没有声明站位：时间轴目标都落在原点，与引入站位表之前的世界逐位相同。
    /// 它不是 `Timeline` 的一部分（Contracts 不认识坐标）；换轴/改写目标表的调用点用
    /// <see cref="WithTimeline"/> 重建，站位才会跟着走。
    /// </summary>
    public FightScheduleLayout? Layout { get; private init; }

    /// <summary>带上站位表的副本（窗口与时间轴本体不变）。</summary>
    public FightSchedule WithLayout(FightScheduleLayout? layout) =>
        new(Timeline) { Layout = layout };

    /// <summary>换一份时间轴本体（例如改写目标表），站位表原样带过去。</summary>
    public FightSchedule WithTimeline(TimelineSchedule timeline) =>
        new(timeline) { Layout = Layout };

    /// <summary>窗口表（升序、不重叠）。</summary>
    public IReadOnlyList<FightSegment> Segments => _segments;

    /// <summary>统一时间轴本体：目标表、DoT 黑名单、爆发时段与全局窗口。</summary>
    public TimelineSchedule Timeline { get; }

    /// <summary>声明总长（毫秒）；0 = 未声明，由调用方推。</summary>
    public long LengthMs { get; }

    /// <summary>最后一个窗口的结束时刻；没有窗口时是 0。</summary>
    public long LastEndMs => _segments.Length == 0 ? 0 : _segments[^1].EndMs;

    /// <summary>某个时刻所处的窗口；没有窗口覆盖时是 <see cref="FightWindow.None"/>。</summary>
    public FightWindow WindowAt(long ms)
    {
        // 线性扫：预设规模是几段，二分不值得（每次 Advance 调一次，仍在噪声里）。
        for (var index = 0; index < _segments.Length; index++)
        {
            var segment = _segments[index];
            if (ms < segment.StartMs)
                return FightWindow.None;
            if (ms < segment.EndMs)
                return segment.Window;
        }

        return FightWindow.None;
    }

    /// <summary>`[fromMs, toMs)` 里带 <paramref name="mask"/> 中任一标志的时长。</summary>
    public long CoveredMs(FightWindow mask, long fromMs, long toMs)
    {
        if (mask == FightWindow.None || toMs <= fromMs)
            return 0;

        var total = 0L;
        for (var index = 0; index < _segments.Length; index++)
        {
            var segment = _segments[index];
            if ((segment.Window & mask) == 0)
                continue;
            var start = Math.Max(segment.StartMs, fromMs);
            var end = Math.Min(segment.EndMs, toMs);
            if (end > start)
                total += end - start;
        }

        return total;
    }

    /// <summary>
    /// `[fromMs, toMs)` 里被迫空转的时长：不可选中、被锁行动、或死亡。
    ///
    /// 免疫不算：那段时间手是自由的、GCD 也在转，选择本身仍然存在——它只是白费。
    /// 把免疫算进空转会让"在免疫里打了一发"看起来像"被系统按住"，罚错方向。
    /// 死亡算：躺着的那几秒不是策略的选择（复活后重新起手才是）。
    /// </summary>
    public long ForcedIdleMs(long fromMs, long toMs) =>
        CoveredMs(FightWindow.Untargetable | FightWindow.ActionLocked | FightWindow.PlayerDead, fromMs, toMs);

    /// <summary>`[fromMs, toMs)` 里伤害作废的时长（免疫窗口）。</summary>
    public long InvulnerableMs(long fromMs, long toMs) =>
        CoveredMs(FightWindow.Invulnerable, fromMs, toMs);

    /// <summary>
    /// `[fromMs, toMs)` 里目标不可选中的时长（只有 `Untargetable`）。
    ///
    /// <para>
    /// 与 <see cref="ForcedIdleMs"/> 的差别是锁行动与死亡：那两段里 DoT 照跳，
    /// DoT 覆盖率的分母不该扣；只有不可选中那一段是"跳了也不结算"。
    /// </para>
    /// </summary>
    public long UntargetableMs(long fromMs, long toMs) =>
        CoveredMs(FightWindow.Untargetable, fromMs, toMs);

    /// <summary>`[fromMs, toMs)` 里能正常输出的时长。</summary>
    public long ActiveMs(long fromMs, long toMs) => toMs - fromMs - ForcedIdleMs(fromMs, toMs);

    /// <summary>一行摘要（日志与报告共用）。</summary>
    public string Describe()
    {
        if (_segments.Length == 0)
            return "free (no windows)";
        var parts = new string[_segments.Length];
        for (var index = 0; index < _segments.Length; index++)
        {
            var segment = _segments[index];
            parts[index] = $"{segment.StartMs / 1000.0:0.###}s..{segment.EndMs / 1000.0:0.###}s {segment.Window}";
        }

        return string.Join("; ", parts);
    }

    private static FightSegment[] ToFightSegments(TimelineSchedule timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var segments = new FightSegment[timeline.Segments.Count];
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = timeline.Segments[index];
            segments[index] = new FightSegment(segment.StartMs, segment.EndMs, (FightWindow)(byte)segment.Window);
        }

        return segments;
    }

    private static TimelineSegment[] ToTimelineSegments(IReadOnlyList<FightSegment> segments)
    {
        var result = new TimelineSegment[segments.Count];
        for (var index = 0; index < result.Length; index++)
        {
            var segment = segments[index];
            result[index] = new TimelineSegment(segment.StartMs, segment.EndMs, (TimelineWindowFlags)(byte)segment.Window);
        }

        return result;
    }
}
