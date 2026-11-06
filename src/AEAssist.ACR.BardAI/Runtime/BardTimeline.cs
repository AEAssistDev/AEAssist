using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Timeline;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 诗人对通用时间轴的扩展：在共用的窗口/目标/黑名单/爆发时段之上，只增加
/// “按诗人状态取当前战斗时刻”这一条职业语义。查询本身全部由 <see cref="CombatTimeline"/> 提供。
/// 时基：窗口的 t=0 是战斗开始；查询时刻优先用 `TimelineElapsedMs`，缺失时退回 `ElapsedMs`。
/// </summary>
public sealed class BardTimeline : CombatTimeline
{
    /// <summary>没有时间轴；这是默认值，也是“时间轴缺席时退回什么”的答案。</summary>
    public static new BardTimeline Empty { get; } = new([], null);

    /// <summary>构造；<paramref name="fightEndMs"/> 是估计值，不知道就传 null。</summary>
    public BardTimeline(
        IReadOnlyList<TimelineSegment> windows,
        long? fightEndMs = null,
        IReadOnlyList<TimelineTarget>? targets = null,
        IReadOnlyList<uint>? dotBlacklist = null,
        IReadOnlyList<TimelineBurstWindow>? burstWindows = null)
        : base(windows, fightEndMs, targets, dotBlacklist, burstWindows)
    {
    }

    /// <summary>从宿主快照构造；死亡窗口折算为锁行动。</summary>
    public BardTimeline(TimelineSchedule schedule)
        : base(schedule)
    {
    }

    /// <summary>
    /// 时间轴查询用的当前时刻（战斗毫秒）。有时间轴时优先 `TimelineElapsedMs`，
    /// 没有这条事实才退回 `ElapsedMs`；没有时间轴时故意退回 `ElapsedMs`，保证无轴路径不变。
    /// </summary>
    public long NowMs(in BardState state)
    {
        if (!HasFacts)
            return state.ElapsedMs;
        return state.TimelineElapsedMs ?? state.ElapsedMs;
    }
}
