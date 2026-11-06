using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 把宿主发布的 <see cref="TimelineSchedule"/> 映射成策略自己的 <see cref="BardTimeline"/>。
/// 只搬**数据**：窗口、总长、目标表与 DoT 黑名单。把时间轴目标绑定到 live actor、估计每个目标的
/// 剩余寿命是观测层的活（`BardObservation`），不在适配器里读帧。`PlayerDead` 对"能不能出手"
/// 等价于锁行动，映射成 <see cref="BardTimelineFlags.ActionLocked"/>；它的"清 buff/量谱"语义只在世界里。
/// </summary>
public static class BardTimelineAdapter
{
    /// <summary>映射一份快照；null 返回 <see cref="BardTimeline.Empty"/>（不猜轴）。</summary>
    public static BardTimeline From(TimelineSchedule? schedule)
    {
        if (schedule is null)
            return BardTimeline.Empty;

        var windows = new List<BardTimelineWindow>(schedule.Segments.Count);
        for (var index = 0; index < schedule.Segments.Count; index++)
        {
            var segment = schedule.Segments[index];
            var flags = BardTimelineFlags.None;
            if ((segment.Window & TimelineWindowFlags.Untargetable) != 0)
                flags |= BardTimelineFlags.Untargetable;
            if ((segment.Window & TimelineWindowFlags.Invulnerable) != 0)
                flags |= BardTimelineFlags.Invulnerable;
            if ((segment.Window & (TimelineWindowFlags.ActionLocked | TimelineWindowFlags.PlayerDead)) != 0)
                flags |= BardTimelineFlags.ActionLocked;
            if (flags == BardTimelineFlags.None)
                continue;
            windows.Add(new BardTimelineWindow(segment.StartMs, segment.EndMs, flags));
        }

        var blacklist = new uint[schedule.DotBlacklist.Count];
        for (var index = 0; index < blacklist.Length; index++)
            blacklist[index] = schedule.DotBlacklist[index].DataId;

        return new BardTimeline(
            windows,
            schedule.LengthMs > 0 ? schedule.LengthMs : null,
            schedule.Targets,
            blacklist,
            schedule.BurstWindows);
    }
}

