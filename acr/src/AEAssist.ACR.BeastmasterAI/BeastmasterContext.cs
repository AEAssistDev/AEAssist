using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师 GCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct BeastmasterGcdContext
{
    public readonly ICombatFrame Frame;
    public readonly IResolverContext? ResolverContext;
    public readonly BeastmasterDefense Defense;
    public readonly byte Level;
    public readonly bool CanAttack;
    public readonly EntitySnapshot? Target;
    public readonly float? Distance;
    public readonly bool WithinMeleeRange;
    public readonly float EffectiveCaptureRange;
    public readonly ActionTarget Hostile;
    public readonly bool PackDying;
    public readonly BeastmasterGauge? Gauge;
    public readonly uint ComboLastActionId;

    public BeastmasterGcdContext(
        ICombatFrame frame,
        IResolverContext? resolverContext,
        BeastmasterDefense defense,
        byte level,
        bool canAttack,
        EntitySnapshot? target,
        float? distance,
        bool withinMeleeRange,
        float effectiveCaptureRange,
        ActionTarget hostile,
        bool packDying,
        BeastmasterGauge? gauge,
        uint comboLastActionId)
    {
        Frame = frame;
        ResolverContext = resolverContext;
        Defense = defense;
        Level = level;
        CanAttack = canAttack;
        Target = target;
        Distance = distance;
        WithinMeleeRange = withinMeleeRange;
        EffectiveCaptureRange = effectiveCaptureRange;
        Hostile = hostile;
        PackDying = packDying;
        Gauge = gauge;
        ComboLastActionId = comboLastActionId;
    }
}

/// <summary>驯兽师 oGCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct BeastmasterOgcdContext
{
    public readonly ICombatFrame Frame;
    public readonly IResolverContext? ResolverContext;
    public readonly byte Level;
    public readonly EntitySnapshot? Target;
    public readonly float? Distance;
    public readonly bool Melee;
    public readonly ActionTarget Hostile;
    public readonly int Hits;
    public readonly bool PackDying;
    public readonly long GcdMs;
    public readonly long FightRemainingMs;
    public readonly bool DumpBeforeFightEnd;
    public readonly bool CanTargetHostileOgcd;
    public readonly float RangeMargin;
    public readonly BeastmasterGauge? Gauge;
    public readonly bool HasFamiliar;
    public readonly PartyBurstWindow Raid;
    public readonly bool ExpectedSoon;
    public readonly bool CanSpendKinship;

    public BeastmasterOgcdContext(
        ICombatFrame frame,
        IResolverContext? resolverContext,
        byte level,
        EntitySnapshot? target,
        float? distance,
        bool melee,
        ActionTarget hostile,
        int hits,
        bool packDying,
        long gcdMs,
        long fightRemainingMs,
        bool dumpBeforeFightEnd,
        bool canTargetHostileOgcd,
        float rangeMargin,
        BeastmasterGauge? gauge,
        bool hasFamiliar,
        in PartyBurstWindow raid,
        bool expectedSoon,
        bool canSpendKinship)
    {
        Frame = frame;
        ResolverContext = resolverContext;
        Level = level;
        Target = target;
        Distance = distance;
        Melee = melee;
        Hostile = hostile;
        Hits = hits;
        PackDying = packDying;
        GcdMs = gcdMs;
        FightRemainingMs = fightRemainingMs;
        DumpBeforeFightEnd = dumpBeforeFightEnd;
        CanTargetHostileOgcd = canTargetHostileOgcd;
        RangeMargin = rangeMargin;
        Gauge = gauge;
        HasFamiliar = hasFamiliar;
        Raid = raid;
        ExpectedSoon = expectedSoon;
        CanSpendKinship = canSpendKinship;
    }
}
