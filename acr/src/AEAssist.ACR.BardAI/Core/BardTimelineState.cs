using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Core;

/// <summary>
/// 诗人时间轴只读投影：封装宿主 <see cref="ICombatTimeline"/>，通过引用比较按需刷新，
/// 稳态每帧零堆分配；提供爆发允许时段、DoT 黑名单与停手窗口查询。
/// </summary>
public sealed class BardTimelineState
{
    private TimelineSchedule? _source;
    private CombatTimeline _timeline = CombatTimeline.Empty;

    /// <summary>当前时间轴是否包含有效副本事实。</summary>
    public bool HasFacts => _timeline.HasFacts;

    /// <summary>时间轴是否声明了任何爆发时段。</summary>
    public bool HasBurstWindows => _timeline.BurstWindows.Count > 0;

    /// <summary>预计战斗结束毫秒数（未知时为 null）。</summary>
    public long? FightEndMs => _timeline.FightEndMs;

    /// <summary>按引用比较刷新时间轴投影；快照未变时零堆分配直接返回。</summary>
    public void Refresh(ICombatTimeline? source)
    {
        var schedule = source?.Current;
        if (ReferenceEquals(schedule, _source))
            return;

        SetSchedule(schedule);
    }

    /// <summary>显式替换底层时间轴快照（null 退回空时间轴）。</summary>
    public void SetSchedule(TimelineSchedule? schedule)
    {
        if (ReferenceEquals(schedule, _source))
            return;

        _source = schedule;
        _timeline = CombatTimeline.FromSchedule(schedule);
    }

    /// <summary>清空当前时间轴投影。</summary>
    public void Reset()
    {
        _source = null;
        _timeline = CombatTimeline.Empty;
    }

    /// <summary>指定敌人 DataId 是否处于时间轴 DoT 黑名单。</summary>
    public bool IsDotBlacklisted(uint dataId) => _timeline.IsDotBlacklisted(dataId);

    /// <summary>查询给定时间轴时刻是否允许爆发：true=允许，false=禁止/窗外，null=未声明。</summary>
    public bool? BurstAllowanceAt(long timelineNowMs) => _timeline.BurstAllowanceAt(timelineNowMs);

    /// <summary>查询当前时刻是否处于不可选中、无敌或锁行动窗口。</summary>
    public bool IsDowntimeAt(long timelineNowMs) =>
        _timeline.IsInside(timelineNowMs, TimelineWindowFlags.Untargetable | TimelineWindowFlags.Invulnerable | TimelineWindowFlags.ActionLocked);

    /// <summary>返回当前正在生效的 <see cref="TimelineBurstMode.Allowed"/> 窗口结束时刻；不在允许窗内返回 null。</summary>
    public long? CurrentAllowedBurstEndMs(long timelineNowMs)
    {
        var windows = _timeline.BurstWindows;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (window.Mode == TimelineBurstMode.Allowed && timelineNowMs >= window.StartMs && timelineNowMs < window.EndMs)
                return window.EndMs;
        }

        return null;
    }

    /// <summary>返回下一个尚未开始的 <see cref="TimelineBurstMode.Allowed"/> 窗口起点；无则返回 null。</summary>
    public long? NextAllowedBurstStartMs(long timelineNowMs)
    {
        long? earliest = null;
        var windows = _timeline.BurstWindows;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (window.Mode != TimelineBurstMode.Allowed || window.StartMs <= timelineNowMs)
                continue;
            if (earliest is null || window.StartMs < earliest.Value)
                earliest = window.StartMs;
        }

        return earliest;
    }

    /// <summary>返回下一个即将进入的不可选中或无敌窗口起点；无则返回 null。</summary>
    public long? NextUntargetableStartMs(long timelineNowMs)
    {
        long? earliest = null;
        var windows = _timeline.Windows;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if ((window.Window & (TimelineWindowFlags.Untargetable | TimelineWindowFlags.Invulnerable)) == 0)
                continue;
            if (window.StartMs <= timelineNowMs)
                continue;
            if (earliest is null || window.StartMs < earliest.Value)
                earliest = window.StartMs;
        }

        return earliest;
    }

    /// <summary>查询时间轴为特定目标声明的最早离场时刻（若目标有多条声明取当前存活区间终点）。</summary>
    public long? TargetDespawnMs(uint dataId)
    {
        var targets = _timeline.Targets;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.DataId == dataId)
                return target.DespawnMs;
        }

        return null;
    }
}
