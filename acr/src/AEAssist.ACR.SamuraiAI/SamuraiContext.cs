using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>武士单帧 GCD 求值上下文（栈上只读引用结构体，热路径零堆分配）。</summary>
internal readonly ref struct SamuraiGcdContext
{
    public SamuraiGcdContext(
        AcrTimelineView timeline,
        ICombatFrame frame,
        ICallbackContext? context,
        byte level,
        EntitySnapshot? target,
        ActionTarget hostile,
        float? distance,
        bool withinMelee,
        bool meleeReach,
        bool moving,
        int circleHits,
        int gokenHits,
        bool useAoeRotation,
        bool useAoeIaijutsu,
        bool packDying,
        bool skipTrashHiganbana,
        long gcdMs,
        long timelineNowMs,
        long fightRemainingMs,
        long downtimeInMs,
        bool dumpBeforeFightEnd,
        bool downtimeSoon,
        SamuraiSen sen,
        int senCount,
        SamuraiKaeshi kaeshi,
        bool hasMeikyo,
        bool hasTendo,
        bool hasFugetsu,
        bool hasFuka,
        bool inOwnBurst,
        PartyBurstWindow raid,
        bool expectedSoon,
        bool needsHiganbana,
        bool forecast)
    {
        Timeline = timeline;
        Frame = frame;
        Context = context;
        Level = level;
        Target = target;
        Hostile = hostile;
        Distance = distance;
        WithinMelee = withinMelee;
        MeleeReach = meleeReach;
        Moving = moving;
        CircleHits = circleHits;
        GokenHits = gokenHits;
        UseAoeRotation = useAoeRotation;
        UseAoeIaijutsu = useAoeIaijutsu;
        PackDying = packDying;
        SkipTrashHiganbana = skipTrashHiganbana;
        GcdMs = gcdMs;
        TimelineNowMs = timelineNowMs;
        FightRemainingMs = fightRemainingMs;
        DowntimeInMs = downtimeInMs;
        DumpBeforeFightEnd = dumpBeforeFightEnd;
        DowntimeSoon = downtimeSoon;
        Sen = sen;
        SenCount = senCount;
        Kaeshi = kaeshi;
        HasMeikyo = hasMeikyo;
        HasTendo = hasTendo;
        HasFugetsu = hasFugetsu;
        HasFuka = hasFuka;
        InOwnBurst = inOwnBurst;
        Raid = raid;
        ExpectedSoon = expectedSoon;
        NeedsHiganbana = needsHiganbana;
        Forecast = forecast;
    }

    public readonly AcrTimelineView Timeline;
    public readonly ICombatFrame Frame;
    public readonly ICallbackContext? Context;
    public readonly byte Level;
    public readonly EntitySnapshot? Target;
    public readonly ActionTarget Hostile;
    public readonly float? Distance;
    public readonly bool WithinMelee;
    public readonly bool MeleeReach;
    public readonly bool Moving;
    public readonly int CircleHits;
    public readonly int GokenHits;
    public readonly bool UseAoeRotation;
    public readonly bool UseAoeIaijutsu;
    public readonly bool PackDying;
    public readonly bool SkipTrashHiganbana;
    public readonly long GcdMs;
    public readonly long TimelineNowMs;
    public readonly long FightRemainingMs;
    public readonly long DowntimeInMs;
    public readonly bool DumpBeforeFightEnd;
    public readonly bool DowntimeSoon;
    public readonly SamuraiSen Sen;
    public readonly int SenCount;
    public readonly SamuraiKaeshi Kaeshi;
    public readonly bool HasMeikyo;
    public readonly bool HasTendo;
    public readonly bool HasFugetsu;
    public readonly bool HasFuka;
    public readonly bool InOwnBurst;
    public readonly PartyBurstWindow Raid;
    public readonly bool ExpectedSoon;
    public readonly bool NeedsHiganbana;
    public readonly bool Forecast;
}

/// <summary>武士单帧 oGCD 求值上下文（栈上只读引用结构体，热路径零堆分配）。</summary>
internal readonly ref struct SamuraiOgcdContext
{
    public SamuraiOgcdContext(
        SamuraiPolicy policy,
        AcrTimelineView timeline,
        ICombatFrame frame,
        IResolverContext? context,
        byte level,
        bool hasTargetOrUptime,
        EntitySnapshot? target,
        ActionTarget hostile,
        float? distance,
        bool withinMelee,
        bool melee,
        bool hasUptime,
        int circleHits,
        int gokenHits,
        long gcdMs,
        long timelineNowMs,
        long fightRemainingMs,
        long downtimeInMs,
        bool dumpBeforeFightEnd,
        bool downtimeSoon,
        byte kenki,
        byte meditation,
        SamuraiSen sen,
        int senCount,
        bool hasMeikyo,
        bool hasTendo,
        bool hasFugetsu,
        bool hasZanshinReady,
        bool inOwnBurst,
        PartyBurstWindow raid,
        bool expectedSoon,
        bool saveTrashBurst,
        bool packDying,
        bool skipTrashHiganbana)
    {
        Policy = policy;
        Timeline = timeline;
        Frame = frame;
        Context = context;
        Level = level;
        HasTargetOrUptime = hasTargetOrUptime;
        Target = target;
        Hostile = hostile;
        Distance = distance;
        WithinMelee = withinMelee;
        Melee = melee;
        HasUptime = hasUptime;
        CircleHits = circleHits;
        GokenHits = gokenHits;
        GcdMs = gcdMs;
        TimelineNowMs = timelineNowMs;
        FightRemainingMs = fightRemainingMs;
        DowntimeInMs = downtimeInMs;
        DumpBeforeFightEnd = dumpBeforeFightEnd;
        DowntimeSoon = downtimeSoon;
        Kenki = kenki;
        Meditation = meditation;
        Sen = sen;
        SenCount = senCount;
        HasMeikyo = hasMeikyo;
        HasTendo = hasTendo;
        HasFugetsu = hasFugetsu;
        HasZanshinReady = hasZanshinReady;
        InOwnBurst = inOwnBurst;
        Raid = raid;
        ExpectedSoon = expectedSoon;
        SaveTrashBurst = saveTrashBurst;
        PackDying = packDying;
        SkipTrashHiganbana = skipTrashHiganbana;
    }

    public readonly SamuraiPolicy Policy;
    public readonly AcrTimelineView Timeline;
    public readonly ICombatFrame Frame;
    public readonly IResolverContext? Context;
    public readonly byte Level;
    public readonly bool HasTargetOrUptime;
    public readonly EntitySnapshot? Target;
    public readonly ActionTarget Hostile;
    public readonly float? Distance;
    public readonly bool WithinMelee;
    public readonly bool Melee;
    public readonly bool HasUptime;
    public readonly int CircleHits;
    public readonly int GokenHits;
    public readonly long GcdMs;
    public readonly long TimelineNowMs;
    public readonly long FightRemainingMs;
    public readonly long DowntimeInMs;
    public readonly bool DumpBeforeFightEnd;
    public readonly bool DowntimeSoon;
    public readonly byte Kenki;
    public readonly byte Meditation;
    public readonly SamuraiSen Sen;
    public readonly int SenCount;
    public readonly bool HasMeikyo;
    public readonly bool HasTendo;
    public readonly bool HasFugetsu;
    public readonly bool HasZanshinReady;
    public readonly bool InOwnBurst;
    public readonly PartyBurstWindow Raid;
    public readonly bool ExpectedSoon;
    public readonly bool SaveTrashBurst;
    public readonly bool PackDying;
    public readonly bool SkipTrashHiganbana;
}
