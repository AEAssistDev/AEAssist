using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.DancerAI;

/// <summary>舞者 GCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct DancerGcdContext
{
    public readonly ICombatFrame Frame;
    public readonly byte Level;
    public readonly DancerGauge Gauge;
    public readonly EntitySnapshot Target;
    public readonly ulong? Native;
    public readonly bool Forecast;
    public readonly long NextGcdMs;
    public readonly long FightRemainingMs;
    public readonly long NextDowntimeInMs;
    public readonly bool FightEnding;
    public readonly bool DowntimeImminent;
    public readonly bool DowntimeDanceHold;
    public readonly bool TimelineBurstHold;
    public readonly bool InBurst;
    public readonly long TechCd;
    public readonly bool TargetInFinishRange;
    public readonly int SelfHits;
    public readonly bool AoeFiller;
    public readonly bool SaveDying;
    public readonly long StarfallLeft;
    public readonly long TillanaLeft;
    public readonly long DawnLeft;
    public readonly long FinishingMoveLeft;
    public readonly long LastDanceLeft;
    public readonly long FlowLeft;
    public readonly long SymmetryLeft;
    public readonly long ComboRemainingMs;

    public DancerGcdContext(
        ICombatFrame frame,
        byte level,
        DancerGauge gauge,
        in EntitySnapshot target,
        ulong? native,
        bool forecast,
        long nextGcdMs,
        long fightRemainingMs,
        long nextDowntimeInMs,
        bool fightEnding,
        bool downtimeImminent,
        bool downtimeDanceHold,
        bool timelineBurstHold,
        bool inBurst,
        long techCd,
        bool targetInFinishRange,
        int selfHits,
        bool aoeFiller,
        bool saveDying,
        long starfallLeft,
        long tillanaLeft,
        long dawnLeft,
        long finishingMoveLeft,
        long lastDanceLeft,
        long flowLeft,
        long symmetryLeft,
        long comboRemainingMs)
    {
        Frame = frame;
        Level = level;
        Gauge = gauge;
        Target = target;
        Native = native;
        Forecast = forecast;
        NextGcdMs = nextGcdMs;
        FightRemainingMs = fightRemainingMs;
        NextDowntimeInMs = nextDowntimeInMs;
        FightEnding = fightEnding;
        DowntimeImminent = downtimeImminent;
        DowntimeDanceHold = downtimeDanceHold;
        TimelineBurstHold = timelineBurstHold;
        InBurst = inBurst;
        TechCd = techCd;
        TargetInFinishRange = targetInFinishRange;
        SelfHits = selfHits;
        AoeFiller = aoeFiller;
        SaveDying = saveDying;
        StarfallLeft = starfallLeft;
        TillanaLeft = tillanaLeft;
        DawnLeft = dawnLeft;
        FinishingMoveLeft = finishingMoveLeft;
        LastDanceLeft = lastDanceLeft;
        FlowLeft = flowLeft;
        SymmetryLeft = symmetryLeft;
        ComboRemainingMs = comboRemainingMs;
    }
}

/// <summary>舞者 oGCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct DancerOgcdContext
{
    public readonly ICombatFrame Frame;
    public readonly byte Level;
    public readonly DancerGauge Gauge;
    public readonly bool AutoPartner;
    public readonly bool AutoImprovisation;
    public readonly bool AutoInterrupt;
    public readonly bool AllowIdle;
    public readonly long ImprovisationLeft;
    public readonly bool HasTarget;
    public readonly EntitySnapshot Target;
    public readonly ulong? Native;
    public readonly bool CanRunCombatTargetOgcd;
    public readonly long FightRemainingMs;
    public readonly bool SaveDying;
    public readonly bool FightEnding;
    public readonly bool DowntimeImminent;
    public readonly bool DowntimeBurstHold;
    public readonly bool TimelineBurstHold;
    public readonly long TechBuffLeft;
    public readonly long RawTechCd;
    public readonly long TechCd;
    public readonly bool TechReadySoon;
    public readonly bool InBurst;
    public readonly bool FanDanceReady;
    public readonly long FourfoldLeft;
    public readonly bool FanDanceFourReady;

    public DancerOgcdContext(
        ICombatFrame frame,
        byte level,
        DancerGauge gauge,
        bool autoPartner,
        bool autoImprovisation,
        bool autoInterrupt,
        bool allowIdle,
        long improvisationLeft,
        bool hasTarget,
        in EntitySnapshot target,
        ulong? native,
        bool canRunCombatTargetOgcd,
        long fightRemainingMs,
        bool saveDying,
        bool fightEnding,
        bool downtimeImminent,
        bool downtimeBurstHold,
        bool timelineBurstHold,
        long techBuffLeft,
        long rawTechCd,
        long techCd,
        bool techReadySoon,
        bool inBurst,
        bool fanDanceReady,
        long fourfoldLeft,
        bool fanDanceFourReady)
    {
        Frame = frame;
        Level = level;
        Gauge = gauge;
        AutoPartner = autoPartner;
        AutoImprovisation = autoImprovisation;
        AutoInterrupt = autoInterrupt;
        AllowIdle = allowIdle;
        ImprovisationLeft = improvisationLeft;
        HasTarget = hasTarget;
        Target = target;
        Native = native;
        CanRunCombatTargetOgcd = canRunCombatTargetOgcd;
        FightRemainingMs = fightRemainingMs;
        SaveDying = saveDying;
        FightEnding = fightEnding;
        DowntimeImminent = downtimeImminent;
        DowntimeBurstHold = downtimeBurstHold;
        TimelineBurstHold = timelineBurstHold;
        TechBuffLeft = techBuffLeft;
        RawTechCd = rawTechCd;
        TechCd = techCd;
        TechReadySoon = techReadySoon;
        InBurst = inBurst;
        FanDanceReady = fanDanceReady;
        FourfoldLeft = fourfoldLeft;
        FanDanceFourReady = fanDanceFourReady;
    }
}
