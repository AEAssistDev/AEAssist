using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>
/// 全职业共享的只读时间轴投影：封装宿主 <see cref="ICombatTimeline"/>，按引用对比按需刷新，
/// 稳态热路径每帧零堆分配；统一提供终战倒计时、停手窗口、允许爆发窗口与 DoT 黑名单查询。
/// </summary>
public sealed class AcrTimelineView
{
    private TimelineSchedule? _source;
    private CombatTimeline _timeline = CombatTimeline.Empty;

    /// <summary>当前时间轴是否包含有效的副本阶段或事件事实。</summary>
    public bool HasFacts => _timeline.HasFacts;

    /// <summary>时间轴是否显式声明了任何爆发窗口。</summary>
    public bool HasBurstWindows => _timeline.BurstWindows.Count > 0;

    /// <summary>时间轴预计战斗结束时刻（毫秒，未声明时为 null）。</summary>
    public long? FightEndMs => _timeline.FightEndMs;

    /// <summary>按引用比较刷新时间轴投影；底层快照未变更时零分配直接返回。</summary>
    public void Refresh(ICombatTimeline? source)
    {
        var schedule = source?.Current;
        if (ReferenceEquals(schedule, _source))
            return;

        SetSchedule(schedule);
    }

    /// <summary>显式替换底层时间轴快照（传入 null 回退为空时间轴）。</summary>
    public void SetSchedule(TimelineSchedule? schedule)
    {
        if (ReferenceEquals(schedule, _source))
            return;

        _source = schedule;
        _timeline = CombatTimeline.FromSchedule(schedule);
    }

    /// <summary>重置时间轴投影状态。</summary>
    public void Reset()
    {
        _source = null;
        _timeline = CombatTimeline.Empty;
    }

    /// <summary>计算距离预计战斗结束的剩余毫秒数（未声明时返回 <see cref="long.MaxValue"/>）。</summary>
    public long FightRemainingMs(long timelineNowMs) =>
        _timeline.FightEndMs is { } fightEnd ? Math.Max(0, fightEnd - timelineNowMs) : long.MaxValue;

    /// <summary>指定敌人 DataId 是否处于时间轴 DoT 黑名单中。</summary>
    public bool IsDotBlacklisted(uint dataId) => _timeline.IsDotBlacklisted(dataId);

    /// <summary>查询给定时间轴时刻是否允许爆发：true=允许，false=禁止或窗外，null=未声明。</summary>
    public bool? BurstAllowanceAt(long timelineNowMs) => _timeline.BurstAllowanceAt(timelineNowMs);

    /// <summary>判断给定时刻是否允许开启爆发（未声明爆发窗时视为允许，含明确 <see cref="TimelineBurstMode.Allowed"/> 窗口）。</summary>
    public bool IsBurstAllowed(long timelineNowMs) => _timeline.BurstAllowanceAt(timelineNowMs) != false;

    /// <summary>查询当前时刻是否处于不可选中、无敌或行动锁定窗口。</summary>
    public bool IsDowntimeAt(long timelineNowMs) =>
        _timeline.IsInside(
            timelineNowMs,
            TimelineWindowFlags.Untargetable | TimelineWindowFlags.Invulnerable | TimelineWindowFlags.ActionLocked);

    /// <summary>返回当前正在生效的 <see cref="TimelineBurstMode.Allowed"/> 窗口结束时刻；不在允许窗内时返回 null。</summary>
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

    /// <summary>返回距离下一个尚未开始的允许爆发窗口的剩余毫秒数；无未来允许窗时返回 <see cref="long.MaxValue"/>。</summary>
    public long NextAllowedBurstInMs(long timelineNowMs) =>
        NextAllowedBurstStartMs(timelineNowMs) is { } start ? Math.Max(0, start - timelineNowMs) : long.MaxValue;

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

    /// <summary>返回距离下一个不可选中/无敌停手窗口的剩余毫秒数；若当前已在停手窗内返回 0，无未来停手窗返回 <see cref="long.MaxValue"/>。</summary>
    public long NextDowntimeInMs(long timelineNowMs)
    {
        if (_timeline.IsInside(timelineNowMs, TimelineWindowFlags.Untargetable | TimelineWindowFlags.Invulnerable))
            return 0;

        return NextUntargetableStartMs(timelineNowMs) is { } start ? Math.Max(0, start - timelineNowMs) : long.MaxValue;
    }

    /// <summary>查询时间轴为特定目标声明的最早离场时刻（未知返回 null）。</summary>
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
