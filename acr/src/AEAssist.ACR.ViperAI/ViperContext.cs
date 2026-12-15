using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士单帧 GCD 求值上下文（栈上只读引用结构体，热路径零堆分配）。</summary>
internal readonly ref struct ViperGcdContext
{
    public ViperGcdContext(
        ViperPolicy policy,
        ICombatFrame frame,
        ICallbackContext? context,
        byte level,
        in ViperGauge gauge,
        bool hasTarget,
        in EntitySnapshot target,
        ActionTarget hostile,
        ulong? native,
        bool withinMelee,
        bool withinFollowup,
        bool withinRanged,
        bool meleeReach,
        int aoeHits,
        bool aoe,
        bool packDying,
        bool saveTrashBurst,
        long gcdMs,
        long fightRemainingMs,
        long downtimeInMs,
        bool dumpBeforeFightEnd,
        bool downtimeSoon,
        bool timelineBurstHold,
        long huntersInstinctMs,
        long swiftscaledMs,
        bool needHuntersInstinct,
        bool needSwiftscaled,
        long reawakenedMs,
        long readyToReawakenMs,
        PartyBurstWindow raid,
        bool hasPartyOrTimelineBurst,
        byte coilCap,
        bool canWeaveFollowup,
        bool inReawakenWindow,
        bool allowStandardGcd,
        bool allowMeleeOrAoe,
        bool forecast)
    {
        Policy = policy;
        Frame = frame;
        Context = context;
        Level = level;
        Gauge = gauge;
        HasTarget = hasTarget;
        Target = target;
        Hostile = hostile;
        Native = native;
        WithinMelee = withinMelee;
        WithinFollowup = withinFollowup;
        WithinRanged = withinRanged;
        MeleeReach = meleeReach;
        AoeHits = aoeHits;
        Aoe = aoe;
        PackDying = packDying;
        SaveTrashBurst = saveTrashBurst;
        GcdMs = gcdMs;
        FightRemainingMs = fightRemainingMs;
        DowntimeInMs = downtimeInMs;
        DumpBeforeFightEnd = dumpBeforeFightEnd;
        DowntimeSoon = downtimeSoon;
        TimelineBurstHold = timelineBurstHold;
        HuntersInstinctMs = huntersInstinctMs;
        SwiftscaledMs = swiftscaledMs;
        NeedHuntersInstinct = needHuntersInstinct;
        NeedSwiftscaled = needSwiftscaled;
        ReawakenedMs = reawakenedMs;
        ReadyToReawakenMs = readyToReawakenMs;
        Raid = raid;
        HasPartyOrTimelineBurst = hasPartyOrTimelineBurst;
        CoilCap = coilCap;
        CanWeaveFollowup = canWeaveFollowup;
        InReawakenWindow = inReawakenWindow;
        AllowStandardGcd = allowStandardGcd;
        AllowMeleeOrAoe = allowMeleeOrAoe;
        Forecast = forecast;
    }

    public readonly ViperPolicy Policy;
    public readonly ICombatFrame Frame;
    public readonly ICallbackContext? Context;
    public readonly byte Level;
    public readonly ViperGauge Gauge;
    public readonly bool HasTarget;
    public readonly EntitySnapshot Target;
    public readonly ActionTarget Hostile;
    public readonly ulong? Native;
    public readonly bool WithinMelee;
    public readonly bool WithinFollowup;
    public readonly bool WithinRanged;
    public readonly bool MeleeReach;
    public readonly int AoeHits;
    public readonly bool Aoe;
    public readonly bool PackDying;
    public readonly bool SaveTrashBurst;
    public readonly long GcdMs;
    public readonly long FightRemainingMs;
    public readonly long DowntimeInMs;
    public readonly bool DumpBeforeFightEnd;
    public readonly bool DowntimeSoon;
    public readonly bool TimelineBurstHold;
    public readonly long HuntersInstinctMs;
    public readonly long SwiftscaledMs;
    public readonly bool NeedHuntersInstinct;
    public readonly bool NeedSwiftscaled;
    public readonly long ReawakenedMs;
    public readonly long ReadyToReawakenMs;
    public readonly PartyBurstWindow Raid;
    public readonly bool HasPartyOrTimelineBurst;
    public readonly byte CoilCap;
    public readonly bool CanWeaveFollowup;
    public readonly bool InReawakenWindow;
    public readonly bool AllowStandardGcd;
    public readonly bool AllowMeleeOrAoe;
    public readonly bool Forecast;
}

/// <summary>蝰蛇剑士单帧 oGCD 求值上下文（栈上只读引用结构体，热路径零堆分配）。</summary>
internal readonly ref struct ViperOgcdContext
{
    public ViperOgcdContext(
        ICombatFrame frame,
        IResolverContext? context,
        byte level,
        in ViperGauge gauge,
        bool hasTarget,
        in EntitySnapshot target,
        ActionTarget hostile,
        ulong? native,
        bool withinFollowup,
        bool withinRanged,
        bool meleeReach,
        int aoeHits,
        long reawakenedMs,
        long readyToReawakenMs,
        byte maxTribute,
        bool inReawakenWindow,
        long fightRemainingMs,
        bool timelineBurstHold,
        bool downtimeBurstHold,
        PartyBurstWindow raid,
        bool ireWindowReady,
        bool canGainCoilSafely,
        bool packDying)
    {
        Frame = frame;
        Context = context;
        Level = level;
        Gauge = gauge;
        HasTarget = hasTarget;
        Target = target;
        Hostile = hostile;
        Native = native;
        WithinFollowup = withinFollowup;
        WithinRanged = withinRanged;
        MeleeReach = meleeReach;
        AoeHits = aoeHits;
        ReawakenedMs = reawakenedMs;
        ReadyToReawakenMs = readyToReawakenMs;
        MaxTribute = maxTribute;
        InReawakenWindow = inReawakenWindow;
        FightRemainingMs = fightRemainingMs;
        TimelineBurstHold = timelineBurstHold;
        DowntimeBurstHold = downtimeBurstHold;
        Raid = raid;
        IreWindowReady = ireWindowReady;
        CanGainCoilSafely = canGainCoilSafely;
        PackDying = packDying;
    }

    public readonly ICombatFrame Frame;
    public readonly IResolverContext? Context;
    public readonly byte Level;
    public readonly ViperGauge Gauge;
    public readonly bool HasTarget;
    public readonly EntitySnapshot Target;
    public readonly ActionTarget Hostile;
    public readonly ulong? Native;
    public readonly bool WithinFollowup;
    public readonly bool WithinRanged;
    public readonly bool MeleeReach;
    public readonly int AoeHits;
    public readonly long ReawakenedMs;
    public readonly long ReadyToReawakenMs;
    public readonly byte MaxTribute;
    public readonly bool InReawakenWindow;
    public readonly long FightRemainingMs;
    public readonly bool TimelineBurstHold;
    public readonly bool DowntimeBurstHold;
    public readonly PartyBurstWindow Raid;
    public readonly bool IreWindowReady;
    public readonly bool CanGainCoilSafely;
    public readonly bool PackDying;
}
