using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>单帧只读骑士 GCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct PaladinGcdContext(
    ICombatFrame frame,
    IResolverContext context,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    float? distance,
    bool withinMeleeRange,
    bool withinRangedReach,
    bool withinSpellRange,
    int hits,
    long gcdMs,
    long fightRemainingMs,
    long downtimeInMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    long fightOrFlightRemainingMs,
    long requiescatRemainingMs,
    int requiescatStacks,
    bool inOwnBurst,
    PartyBurstWindow raid)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly byte Level = level;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly float? Distance = distance;
    public readonly bool WithinMeleeRange = withinMeleeRange;
    public readonly bool WithinRangedReach = withinRangedReach;
    public readonly bool WithinSpellRange = withinSpellRange;
    public readonly int Hits = hits;
    public readonly long GcdMs = gcdMs;
    public readonly long FightRemainingMs = fightRemainingMs;
    public readonly long DowntimeInMs = downtimeInMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly long FightOrFlightRemainingMs = fightOrFlightRemainingMs;
    public readonly long RequiescatRemainingMs = requiescatRemainingMs;
    public readonly int RequiescatStacks = requiescatStacks;
    public readonly bool InOwnBurst = inOwnBurst;
    public readonly PartyBurstWindow Raid = raid;
}

/// <summary>单帧只读骑士 oGCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct PaladinOgcdContext(
    ICombatFrame frame,
    IResolverContext context,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    float? distance,
    bool withinMeleeRange,
    bool melee,
    bool hasUptime,
    int hits,
    long gcdMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    long fightOrFlightRemainingMs,
    int requiescatStacks,
    PartyBurstWindow raid,
    bool isSettled,
    bool holdBurstForDyingTrash)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly byte Level = level;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly float? Distance = distance;
    public readonly bool WithinMeleeRange = withinMeleeRange;
    public readonly bool Melee = melee;
    public readonly bool HasUptime = hasUptime;
    public readonly int Hits = hits;
    public readonly long GcdMs = gcdMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly long FightOrFlightRemainingMs = fightOrFlightRemainingMs;
    public readonly int RequiescatStacks = requiescatStacks;
    public readonly PartyBurstWindow Raid = raid;
    public readonly bool IsSettled = isSettled;
    public readonly bool HoldBurstForDyingTrash = holdBurstForDyingTrash;
}
