using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 把宿主发布的 <see cref="TimelineSchedule"/> 转成诗人时间轴。
/// 映射规则在 <see cref="CombatTimeline"/> 的构造函数里；这里只保留调用点。
/// </summary>
public static class BardTimelineAdapter
{
    /// <summary>映射一份快照；null 返回 <see cref="BardTimeline.Empty"/>。</summary>
    public static BardTimeline From(TimelineSchedule? schedule)
        => schedule is null ? BardTimeline.Empty : new BardTimeline(schedule);
}
