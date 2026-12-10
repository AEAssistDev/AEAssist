using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Simulation;

/// <summary>
/// 一个阶段起点被解析成了什么时刻。
///
/// <para>
/// 触发条件说的是"怎么开始"（血量跌破 / 读条 / 刷怪 / 台词 / 绝对时刻），
/// 这张表说的是"在这一份日志里，它实际落在第几毫秒"。阶段图本身不含时刻，
/// 展开必须靠这份解析结果——所以它必须是显式参数，不能藏默认值。
/// </para>
/// </summary>
/// <param name="StartsMs">
/// 阶段 id → 绝对起点毫秒。缺一个阶段就拒绝对整张图求值：半张图展开出来的窗口
/// 比"完全没有轴"更危险（世界会按一张缺段的表翻转可选中位，而读数看起来正常）。
/// </param>
public sealed class FightPhaseResolution(IReadOnlyDictionary<string, long> startsMs)
{
    private readonly Dictionary<string, long> _startsMs = startsMs is null
        ? throw new ArgumentNullException(nameof(startsMs))
        : new Dictionary<string, long>(startsMs, StringComparer.Ordinal);

    /// <summary>这份解析覆盖了哪些阶段。</summary>
    public IReadOnlyCollection<string> Phases => _startsMs.Keys;

    /// <summary>取某个阶段的绝对起点；没解析过返回 false。</summary>
    /// <param name="phaseId">阶段 ID。</param>
    /// <param name="startMs">绝对起点毫秒。</param>
    public bool TryStartOf(string phaseId, out long startMs) => _startsMs.TryGetValue(phaseId, out startMs);
}

/// <summary>
/// 把共享契约的 <see cref="TimelinePhaseGraph"/> 展开成绝对 <see cref="FightSegment"/>。
///
/// <para>
/// 核心动作："相对某阶段开始的偏移" → "绝对第几毫秒打不了"。
/// 展开是纯函数：同一张图 + 同一份解析，必须逐段给出同一个结果。
/// </para>
/// </summary>
public static class FightPhaseExpansion
{
    /// <summary>
    /// 展开成绝对窗口段（升序、不重叠）。
    /// </summary>
    /// <param name="graph">阶段图。</param>
    /// <param name="resolution">各阶段的绝对起点。</param>
    public static IReadOnlyList<FightSegment> ToSegments(TimelinePhaseGraph graph, FightPhaseResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(resolution);

        var starts = new long[graph.Phases.Count];
        for (var index = 0; index < graph.Phases.Count; index++)
        {
            var phase = graph.Phases[index];
            if (!resolution.TryStartOf(phase.Id, out var startMs))
            {
                var triggerText = phase.EntryTrigger?.Describe() ?? "none";
                throw new InvalidOperationException(
                    $"阶段 '{phase.Id}' 没有解析出绝对起点（触发 {triggerText}）；"
                    + "半张图展开出来的窗口比完全没有轴更危险，所以这里拒绝求值。");
            }

            if (startMs < 0)
                throw new InvalidOperationException($"阶段 '{phase.Id}' 的起点是 {startMs}ms，必须 >= 0。");
            starts[index] = startMs;
        }

        var count = 0;
        foreach (var phase in graph.Phases)
            count += phase.Windows.Count;

        var segments = new List<FightSegment>(count);
        for (var index = 0; index < graph.Phases.Count; index++)
        {
            var phase = graph.Phases[index];
            foreach (var script in phase.Windows)
            {
                segments.Add(new FightSegment(
                    starts[index] + script.OffsetMs,
                    starts[index] + script.OffsetMs + script.DurationMs,
                    (FightWindow)(byte)script.Window));
            }
        }

        segments.Sort(static (left, right) => left.StartMs.CompareTo(right.StartMs));
        for (var index = 1; index < segments.Count; index++)
        {
            if (segments[index].StartMs < segments[index - 1].EndMs)
            {
                throw new InvalidOperationException(
                    $"展开后的窗口 [{segments[index].StartMs}, {segments[index].EndMs}) 与 "
                    + $"[{segments[index - 1].StartMs}, {segments[index - 1].EndMs}) 重叠；"
                    + "阶段之间的偏移需要人工校正，展开不会替调用方合并它们。");
            }
        }

        return segments;
    }

    /// <summary>
    /// 展开成完整时间轴：窗口段 + 声明的总长。
    /// </summary>
    public static FightSchedule ToSchedule(TimelinePhaseGraph graph, FightPhaseResolution resolution, long lengthMs)
    {
        if (lengthMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(lengthMs), lengthMs, "阶段图展开出来的时间轴必须声明总长。");

        var segments = ToSegments(graph, resolution);
        if (segments.Count > 0 && segments[^1].EndMs > lengthMs)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lengthMs),
                lengthMs,
                $"声明的总长早于最后一段窗口结束 {segments[^1].EndMs}ms。");
        }

        return new FightSchedule(segments, lengthMs);
    }

    /// <summary>
    /// 把包含 <see cref="TimelineSchedule.PhaseGraph"/> 的时间轴离线展开为扁平的绝对窗口 <see cref="FightSchedule"/>，
    /// 保留目标表、DoT 黑名单、爆发时段与事件表。
    /// </summary>
    public static FightSchedule ToSchedule(TimelineSchedule schedule, FightPhaseResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(resolution);

        if (schedule.PhaseGraph is null)
            return new FightSchedule(schedule);

        var fightSegments = ToSegments(schedule.PhaseGraph, resolution);
        if (fightSegments.Count > 0 && fightSegments[^1].EndMs > schedule.LengthMs)
        {
            throw new ArgumentOutOfRangeException(
                nameof(schedule),
                schedule.LengthMs,
                $"声明的总长早于最后一段窗口结束 {fightSegments[^1].EndMs}ms。");
        }

        var timelineSegments = new TimelineSegment[fightSegments.Count];
        for (var index = 0; index < fightSegments.Count; index++)
        {
            var seg = fightSegments[index];
            timelineSegments[index] = new TimelineSegment(seg.StartMs, seg.EndMs, (TimelineWindowFlags)(byte)seg.Window);
        }

        var expanded = new TimelineSchedule(
            schedule.LengthMs,
            timelineSegments,
            schedule.DotBlacklist,
            schedule.Targets,
            schedule.BurstWindows,
            schedule.Events,
            schedule.PhaseGraph);
        if (schedule.ResponsePayload is not null)
            expanded = expanded.WithResponsePayload(schedule.ResponsePayload);
        return new FightSchedule(expanded);
    }

    /// <summary>
    /// 从一份已经展开好的绝对时间轴反推阶段图能给出的窗口，用于对账。
    /// </summary>
    public static bool Matches(
        IReadOnlyList<FightSegment> expected,
        IReadOnlyList<FightSegment> actual,
        out string? difference)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        if (expected.Count != actual.Count)
        {
            difference = $"segment count differs: hand-written {expected.Count}, expanded {actual.Count}";
            return false;
        }

        for (var index = 0; index < expected.Count; index++)
        {
            if (expected[index] != actual[index])
            {
                difference = $"segment {index} differs: hand-written {expected[index]}, expanded {actual[index]}";
                return false;
            }
        }

        difference = null;
        return true;
    }
}
