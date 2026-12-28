using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;

namespace AEAssist.ACR.MachinistAI;

/// <summary>按当前帧的实时窗边界预测爆发许可。留资源可以等预告，推迟已能出手的动作则需要确定的窗口。</summary>
internal static class MachinistBurstForecast
{
    public static bool Allows(in MachinistContext ctx, long atMs) => AllowanceAt(in ctx, atMs) == true;

    public static bool MayOpen(in MachinistContext ctx, long atMs) => AllowanceAt(in ctx, atMs) != false;

    // 复唱可能落在禁止段里。只检查有机会重新开窗的边界，列表不要求按时间排序。
    public static long? FirstOpportunity(in MachinistContext ctx, long fromMs, long throughMs)
    {
        if (MayOpen(in ctx, fromMs))
            return fromMs;
        if (ctx.Policy.TimelineSource?.Current is not { PhaseGraph: null } schedule)
            return null;

        long? first = null;
        var windows = schedule.BurstWindows;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            var start = window.Mode == TimelineBurstMode.Allowed ? window.StartMs : window.EndMs;
            if (start > fromMs && start <= throughMs && start < (first ?? long.MaxValue) && MayOpen(in ctx, start))
                first = start;
        }
        return first;
    }

    // 比较立即施放与推迟一拍的复唱。两条时序等到同一次开窗后，后续机会相同。
    public static bool CanDelayWildfire(in MachinistContext ctx, long delayMs)
    {
        var schedule = ctx.Policy.TimelineSource?.Current;
        if (ctx.Timeline.HasBurstWindows && schedule?.PhaseGraph is not null)
            return false;

        const long recast = MachinistJobFacts.BurstRecastMs;
        var early = ctx.TimelineNowMs;
        var late = early + delayMs;
        // 已知回场时，停手只切开可结算的区间。无法确定回场时刻时仍以本段可打时间为限。
        var remaining = Math.Min(ctx.FightRemainingMs, ctx.TargetDespawnRemainingMs);
        var downtime = ctx.NextDowntimeInMs;
        if (downtime < remaining && (!ctx.Timeline.HasFacts || ctx.DowntimeEndInMs(downtime) is null))
            remaining = downtime;
        var latest = remaining >= long.MaxValue - early ? long.MaxValue
            : early + remaining - MachinistPolicy.DowntimeWildfireMinMs;
        var liveEnd = ctx.Timeline.CurrentAllowedBurstEndMs(early);
        while (latest - early >= recast)
        {
            // 同一连续许可内只需检查窗尾。跳过两条时序都能赶上的整轮，循环次数由窗口数限制。
            var close = NextBurstClose(schedule, early, liveEnd);
            if (ctx.Timeline.NextDowntimeStartMs(ctx.TimelineNowMs, early) is { } stop)
                close = Math.Min(close, stop - MachinistPolicy.DowntimeWildfireMinMs + 1);
            if (close == long.MaxValue || close > latest)
                return latest == long.MaxValue || (latest - early) % recast >= late - early;

            var skip = Math.Max(0L, close - 1 - late) / recast * recast;
            early += skip;
            late += skip;
            if (latest - early < recast)
                break;

            // 若推迟期间存在更早的机会，晚开也必须能赶上，且目标能撑到结算。
            var through = late + Math.Min(recast, latest - late);
            var next = FirstOpportunity(in ctx, early + recast, through);
            while (next is { } at && WaitForUptime(in ctx, at) is { } resume)
                next = resume <= through ? FirstOpportunity(in ctx, resume, through) : null;
            if (next is null)
                break;
            if (latest - late < recast)
                return false;
            late += recast;
            if (next == late)
                break;
            if (!Allows(in ctx, late) || WaitForUptime(in ctx, late) is not null)
                return false;
            early = next.Value;
        }
        return true;
    }

    // 复唱落在停手期间，或剩余可打时间不足以结算时，改从整段停手结束处找机会。
    private static long? WaitForUptime(in MachinistContext ctx, long atMs)
    {
        var now = ctx.TimelineNowMs;
        if (ctx.Timeline.DowntimeEndMs(now, atMs) is { } end)
            return end;
        return ctx.Timeline.NextDowntimeStartMs(now, atMs) is { } stop && stop - atMs < MachinistPolicy.DowntimeWildfireMinMs
            ? ctx.Timeline.DowntimeEndMs(now, stop) ?? long.MaxValue
            : null;
    }

    private static long NextBurstClose(TimelineSchedule? schedule, long afterMs, long? liveEnd)
    {
        var close = liveEnd > afterMs ? liveEnd.Value : long.MaxValue;
        if (schedule is null)
            return close;

        var windows = schedule.BurstWindows;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            var edge = window.Mode == TimelineBurstMode.Allowed ? window.EndMs : window.StartMs;
            if (edge > afterMs && edge < close)
                close = edge;
        }
        return close;
    }

    private static bool? AllowanceAt(in MachinistContext ctx, long atMs)
    {
        var source = ctx.Policy.TimelineSource;
        if (source is null || source.BurstState is not { IsLive: true } live)
            return ctx.Timeline.IsBurstAllowed(atMs);

        var now = ctx.TimelineNowMs;
        var delay = atMs - now;
        if (delay <= 0)
            return live.Policy != TimelineBurstPolicy.Forbidden;

        if (live.Policy == TimelineBurstPolicy.Allowed)
        {
            if (delay <= live.WindowRemainingMs)
                return delay < live.WindowRemainingMs;
        }
        else if (live.Policy == TimelineBurstPolicy.Forbidden)
        {
            // 动态压爆发优先于静态表。下窗只预告起点，不能据此断言它能持续到任意时刻。
            if (live.NextWindowInMs == long.MaxValue || delay < live.NextWindowInMs)
                return false;
            if (delay == live.NextWindowInMs)
                return true;
        }

        // 阶段切换可能改变后续窗口。只用全局轴上可确认的独立区间，禁止窗优先。
        if (source.Current is not { PhaseGraph: null, BurstWindows: { Count: > 0 } windows })
            return null;

        var hasAllowed = false;
        var allowed = false;
        var newWindow = false;
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (window.Mode == TimelineBurstMode.Forbidden)
            {
                if (atMs >= window.StartMs && atMs < window.EndMs)
                    return false;
                // 同一条全局允许窗可能被禁止段切开，解禁后是独立的新窗口。
                newWindow |= window.StartMs - now == live.WindowRemainingMs && atMs >= window.EndMs;
                continue;
            }
            hasAllowed = true;
            if (atMs < window.StartMs || atMs >= window.EndMs)
                continue;
            allowed = true;
            newWindow |= window.StartMs - now > live.WindowRemainingMs;
        }
        // 实时窗被截短后，静态表中原有的长窗不能单独证明还可继续使用。
        if (!hasAllowed)
            return null;
        return allowed && (live.Policy != TimelineBurstPolicy.Allowed || newWindow);
    }
}
