using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士当前目标与原生目标准入只读快照。</summary>
internal readonly record struct MachinistAttackContext(EntitySnapshot Target, byte Level, ulong? NativeTarget);

/// <summary>机工士单帧零分配策略上下文：聚合时间轴前瞻、团辅窗口与剩余可战斗时长。</summary>
internal readonly ref struct MachinistContext
{
    public const long PartySupportStartMs = 5_000;
    public const long PartySupportDurationMs = 20_000;
    public const long PartySupportEndMs = PartySupportStartMs + PartySupportDurationMs;

    public MachinistContext(
        ICombatFrame frame,
        AcrTimelineView timeline,
        long timelineNowMs,
        ulong targetObjectId,
        uint targetDataId,
        long forecastLeadMs = 0,
        long? cachedRaidRemainingMs = null)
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
        var rawRaidBuffRemainingMs = cachedRaidRemainingMs
            ?? RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId, excludePlayerSource: true);
        RaidBuffRemainingMs = Math.Max(0, rawRaidBuffRemainingMs - leadMs);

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

/// <summary>机工士 GCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct MachinistGcdContext
{
    public readonly ICombatFrame Frame;
    public readonly MachinistAttackContext Attack;
    public readonly MachinistConeCoverage Coverage;
    public readonly ReadOnlySpan<EntitySnapshot> Enemies;
    public readonly MachinistContext Strategy;
    public readonly DungeonPackMetrics Pack;
    public readonly bool SaveBurst;
    public readonly bool WildfireBossOnly;
    public readonly long? ForecastMs;
    public readonly long NextGcdMs;
    public readonly ActionCatalogEntry? Filler;
    public readonly bool FillerReady;
    public readonly long ReassembleRemainingMs;
    public readonly bool Reassembled;
    public readonly long FullMetalRemainingMs;
    public readonly bool FullMetal;
    public readonly bool EndDumpFullMetal;
    public readonly bool HoldFullMetalForSupport;
    public readonly long ComboDeadlineMs;
    public readonly ActionCatalogEntry? Tool;

    public MachinistGcdContext(
        ICombatFrame frame,
        in MachinistAttackContext attack,
        in MachinistConeCoverage coverage,
        ReadOnlySpan<EntitySnapshot> enemies,
        in MachinistContext strategy,
        in DungeonPackMetrics pack,
        bool saveBurst,
        bool wildfireBossOnly,
        long? forecastMs,
        long nextGcdMs,
        ActionCatalogEntry? filler,
        bool fillerReady,
        long reassembleRemainingMs,
        bool reassembled,
        long fullMetalRemainingMs,
        bool fullMetal,
        bool endDumpFullMetal,
        bool holdFullMetalForSupport,
        long comboDeadlineMs,
        ActionCatalogEntry? tool)
    {
        Frame = frame;
        Attack = attack;
        Coverage = coverage;
        Enemies = enemies;
        Strategy = strategy;
        Pack = pack;
        SaveBurst = saveBurst;
        WildfireBossOnly = wildfireBossOnly;
        ForecastMs = forecastMs;
        NextGcdMs = nextGcdMs;
        Filler = filler;
        FillerReady = fillerReady;
        ReassembleRemainingMs = reassembleRemainingMs;
        Reassembled = reassembled;
        FullMetalRemainingMs = fullMetalRemainingMs;
        FullMetal = fullMetal;
        EndDumpFullMetal = endDumpFullMetal;
        HoldFullMetalForSupport = holdFullMetalForSupport;
        ComboDeadlineMs = comboDeadlineMs;
        Tool = tool;
    }
}

/// <summary>机工士 oGCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct MachinistOgcdContext
{
    public readonly ICombatFrame Frame;
    public readonly bool AutoInterrupt;
    public readonly bool HasAttack;
    public readonly MachinistAttackContext Attack;
    public readonly MachinistConeCoverage Coverage;
    public readonly MachinistContext Strategy;
    public readonly DungeonPackMetrics Pack;
    public readonly bool SaveBurst;
    public readonly bool WildfireBossOnly;
    public readonly bool SaveDyingTrash;
    public readonly bool Burst;
    public readonly bool Overheated;
    public readonly bool FreeHeat;
    public readonly bool FullMetal;
    public readonly bool CanHeat;
    public readonly bool WildfireUp;
    public readonly bool CanSummon;
    public readonly bool SummonNow;
    public readonly bool PreventBatteryOvercap;
    public readonly int Battery;
    public readonly ActionCatalogEntry? NextGcd;
    public readonly bool PairWithWildfire;
    public readonly long HeatDeadlineMs;
    public readonly bool ComboDuringHeat;
    public readonly bool StandaloneHeat;
    public readonly bool NeedsChargeDrain;
    public readonly ActionCatalogEntry? NextHeatGcd;
    public readonly bool CanReassemble;
    public readonly ActionStateSnapshot? FirstCharge;
    public readonly ActionStateSnapshot? SecondCharge;
    public readonly bool FirstReady;
    public readonly bool SecondReady;

    public MachinistOgcdContext(
        ICombatFrame frame,
        bool autoInterrupt,
        bool hasAttack,
        in MachinistAttackContext attack,
        in MachinistConeCoverage coverage,
        in MachinistContext strategy,
        in DungeonPackMetrics pack,
        bool saveBurst,
        bool wildfireBossOnly,
        bool saveDyingTrash,
        bool burst,
        bool overheated,
        bool freeHeat,
        bool fullMetal,
        bool canHeat,
        bool wildfireUp,
        bool canSummon,
        bool summonNow,
        bool preventBatteryOvercap,
        int battery,
        ActionCatalogEntry? nextGcd,
        bool pairWithWildfire,
        long heatDeadlineMs,
        bool comboDuringHeat,
        bool standaloneHeat,
        bool needsChargeDrain,
        ActionCatalogEntry? nextHeatGcd,
        bool canReassemble,
        ActionStateSnapshot? firstCharge,
        ActionStateSnapshot? secondCharge,
        bool firstReady,
        bool secondReady)
    {
        Frame = frame;
        AutoInterrupt = autoInterrupt;
        HasAttack = hasAttack;
        Attack = attack;
        Coverage = coverage;
        Strategy = strategy;
        Pack = pack;
        SaveBurst = saveBurst;
        WildfireBossOnly = wildfireBossOnly;
        SaveDyingTrash = saveDyingTrash;
        Burst = burst;
        Overheated = overheated;
        FreeHeat = freeHeat;
        FullMetal = fullMetal;
        CanHeat = canHeat;
        WildfireUp = wildfireUp;
        CanSummon = canSummon;
        SummonNow = summonNow;
        PreventBatteryOvercap = preventBatteryOvercap;
        Battery = battery;
        NextGcd = nextGcd;
        PairWithWildfire = pairWithWildfire;
        HeatDeadlineMs = heatDeadlineMs;
        ComboDuringHeat = comboDuringHeat;
        StandaloneHeat = standaloneHeat;
        NeedsChargeDrain = needsChargeDrain;
        NextHeatGcd = nextHeatGcd;
        CanReassemble = canReassemble;
        FirstCharge = firstCharge;
        SecondCharge = secondCharge;
        FirstReady = firstReady;
        SecondReady = secondReady;
    }
}
