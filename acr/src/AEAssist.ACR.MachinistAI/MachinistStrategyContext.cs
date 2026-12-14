using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士单帧零分配策略上下文：聚合时间轴前瞻、团辅窗口与剩余可战斗时长。</summary>
internal readonly ref struct MachinistStrategyContext
{
    public const long PartySupportStartMs = 5_000;
    public const long PartySupportDurationMs = 20_000;
    public const long PartySupportEndMs = PartySupportStartMs + PartySupportDurationMs;

    public MachinistStrategyContext(
        ICombatFrame frame,
        AcrTimelineView timeline,
        long timelineNowMs,
        ulong targetObjectId,
        uint targetDataId,
        long forecastLeadMs = 0)
    {
        var leadMs = Math.Max(0L, forecastLeadMs);
        var effectiveNowMs = timelineNowMs + leadMs;
        TimelineNowMs = timelineNowMs;
        HasTimelineFacts = timeline.HasFacts;
        HasTimelineBurstWindows = timeline.HasBurstWindows;
        TimelineBurstAllowed = timeline.IsBurstAllowed(effectiveNowMs);
        IsDotBlacklisted = timeline.IsDotBlacklisted(targetDataId);
        FightRemainingMs = timeline.FightRemainingMs(effectiveNowMs);
        NextDowntimeInMs = timeline.NextDowntimeInMs(effectiveNowMs);
        var targetDespawnRemainingMs = timeline.TargetDespawnMs(targetDataId) is { } despawnMs
            ? Math.Max(0L, despawnMs - effectiveNowMs)
            : long.MaxValue;
        EffectiveRemainingMs = Math.Min(FightRemainingMs, Math.Min(NextDowntimeInMs, targetDespawnRemainingMs));

        HasPartyBuffer = RaidBuffQuery.HasPartyBuffer(frame);
        HasPartyCoordination = HasPartyBuffer || HasTimelineBurstWindows;
        RaidBuffRemainingMs = Math.Max(0, RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId, excludePlayerSource: true) - leadMs);

        var hasCombatClock = frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is >= 0;
        var cycleInSupport = false;
        var cycleTimeToNextSupport = long.MaxValue;
        if (HasPartyBuffer && hasCombatClock)
        {
            var phase = effectiveNowMs % RaidBuffQuery.CycleMs;
            if (phase >= PartySupportStartMs && phase < PartySupportEndMs)
            {
                cycleInSupport = true;
                cycleTimeToNextSupport = 0;
            }
            else
            {
                cycleTimeToNextSupport = phase < PartySupportStartMs
                    ? PartySupportStartMs - phase
                    : RaidBuffQuery.CycleMs + PartySupportStartMs - phase;
            }
        }

        var timelineInBurst = HasTimelineBurstWindows && timeline.CurrentAllowedBurstEndMs(effectiveNowMs) is not null;
        var timelineTimeToNextBurst = HasTimelineBurstWindows
            ? (timelineInBurst ? 0L : timeline.NextAllowedBurstInMs(effectiveNowMs))
            : long.MaxValue;

        InSupportWindow = RaidBuffRemainingMs > 0 || cycleInSupport || (!HasPartyBuffer && timelineInBurst);
        TimeToNextSupportMs = RaidBuffRemainingMs > 0
            ? 0L
            : HasPartyBuffer && hasCombatClock
                ? cycleTimeToNextSupport
                : timelineTimeToNextBurst;
    }

    public long TimelineNowMs { get; }
    public bool HasTimelineFacts { get; }
    public bool HasTimelineBurstWindows { get; }
    public bool TimelineBurstAllowed { get; }
    public bool IsDotBlacklisted { get; }
    public long FightRemainingMs { get; }
    public long NextDowntimeInMs { get; }
    public long EffectiveRemainingMs { get; }
    public bool HasPartyBuffer { get; }
    public bool HasPartyCoordination { get; }
    public long RaidBuffRemainingMs { get; }
    public bool InSupportWindow { get; }
    public long TimeToNextSupportMs { get; }
}
