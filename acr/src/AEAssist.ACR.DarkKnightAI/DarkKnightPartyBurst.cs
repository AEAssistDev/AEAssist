using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>用统一团辅状态表、时间轴爆发窗与自身双数分钟窗口确认团辅，在预计开窗前短暂保留资源。</summary>
internal readonly record struct DarkKnightPartyBurst(long RemainingMs, long? ExpectedInMs)
{
    private const long CycleMs = RaidBuffQuery.CycleMs;
    private const long TimelineSettledStartMs = 5_000;
    private const long ExpectedBuffStartMs = 5_000;
    private const long ReactiveBurstEndMs = 25_000;
    private const long CarryHorizonMs = 15_000;

    public static DarkKnightPartyBurst Read(
        ICombatFrame frame,
        EntitySnapshot? target,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0,
        bool inOwnBurst = false)
    {
        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, target?.ObjectId);
        if (remaining > 0)
            return new(remaining, null);

        if (target is not ({ IsBoss: true } or { IsDummy: true }) || !RaidBuffQuery.HasPartyBuffer(frame))
            return new(0, null);

        var phase = Phase(frame);
        if (timeline is { HasBurstWindows: true })
        {
            if (timeline.CurrentAllowedBurstEndMs(timelineNowMs) is { } burstEnd)
            {
                var windowRemaining = Math.Max(1L, burstEnd - timelineNowMs);
                if (phase is < TimelineSettledStartMs and var p && windowRemaining > CarryHorizonMs)
                    return new(0, TimelineSettledStartMs - p);
                return new(windowRemaining, null);
            }

            var nextIn = timeline.NextAllowedBurstInMs(timelineNowMs);
            return new(0, nextIn <= CarryHorizonMs ? nextIn : null);
        }

        if (phase is not { } currentPhase)
            return new(0, null);

        if (inOwnBurst && currentPhase is >= ExpectedBuffStartMs and < ReactiveBurstEndMs)
            return new(ReactiveBurstEndMs - currentPhase, null);

        var until = ExpectedBuffStartMs - currentPhase;
        if (until <= 0)
            until += CycleMs;
        return new(0, until <= CarryHorizonMs ? until : null);
    }

    public bool ExpectedSoon(long gcdMs) => ExpectedInMs <= 2 * gcdMs;

    public bool CanCarry(long duration, long margin) =>
        ExpectedInMs is { } until && duration > until + margin;

    public static long? Phase(ICombatFrame frame) =>
        frame.Encounter.CombatElapsedMs is >= 0 and { } ms ? ms % CycleMs : null;
}
