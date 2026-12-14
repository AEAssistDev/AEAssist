using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>用统一团辅状态表、时间轴爆发窗与自身双数分钟窗口确认团辅，在预计开窗前短暂保留资源。</summary>
internal readonly record struct WarriorPartyBurst(long RemainingMs, long? ExpectedInMs)
{
    private const long CycleMs = RaidBuffQuery.CycleMs;
    private const long TimelineSettledStartMs = 5_000;
    private const long MinSettledWindowMs = 15_000;
    private const long ExpectedBuffStartMs = 9_000;
    private const long ReactiveBurstEndMs = 25_000;
    private const long OnTimeBurstTailLimitMs = 36_000;
    private const long CarryHorizonMs = 24_000;

    public static WarriorPartyBurst Read(
        ICombatFrame frame,
        EntitySnapshot? target,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0,
        bool inOwnBurst = false,
        long leadMs = 0)
    {
        var effectiveLeadMs = Math.Max(0L, leadMs);
        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, target?.ObjectId);
        if (remaining > effectiveLeadMs)
            return new(remaining - effectiveLeadMs, null);

        if (target is not ({ IsBoss: true } or { IsDummy: true }) || !RaidBuffQuery.HasPartyBuffer(frame))
            return new(0, null);

        var phase = Phase(frame, effectiveLeadMs);
        if (timeline is { HasBurstWindows: true })
        {
            if (timeline.CurrentAllowedBurstEndMs(timelineNowMs) is { } burstEnd)
            {
                var windowRemaining = Math.Max(1L, burstEnd - timelineNowMs);
                if (phase is < TimelineSettledStartMs and var p && windowRemaining > MinSettledWindowMs)
                    return new(0, TimelineSettledStartMs - p);

                var endPhase = burstEnd % CycleMs;
                if (phase is { } curPhase
                    && endPhase is >= ReactiveBurstEndMs and < OnTimeBurstTailLimitMs)
                {
                    if (curPhase >= ReactiveBurstEndMs)
                    {
                        var nextAfterTail = timeline.NextAllowedBurstInMs(timelineNowMs);
                        return new(0, nextAfterTail <= CarryHorizonMs ? nextAfterTail : null);
                    }

                    windowRemaining = Math.Min(windowRemaining, ReactiveBurstEndMs - curPhase);
                }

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

    public static long? Phase(ICombatFrame frame, long leadMs = 0) =>
        frame.Encounter.CombatElapsedMs is >= 0 and { } ms ? (ms + Math.Max(0L, leadMs)) % CycleMs : null;
}
