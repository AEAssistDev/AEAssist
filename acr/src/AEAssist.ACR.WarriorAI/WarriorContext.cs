using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>单帧只读战士 GCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct WarriorGcdContext(
    ICombatFrame frame,
    IResolverContext context,
    EntitySnapshot? target,
    ActionTarget hostile,
    bool withinRangedReach,
    long gcdMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    long? releaseRemainingMs,
    int releaseStacks,
    long tempestRemainingMs,
    PartyBurstWindow raid,
    bool expectedSoon,
    bool roomBeforeRelease,
    bool infuriateNeedsRoom,
    bool infuriateAtMax,
    bool holdNonExpiringRend,
    bool overflow,
    ActionCatalogEntry? combo,
    bool ruinationReady,
    bool rendReady,
    ActionCatalogEntry? chaos,
    ActionCatalogEntry? spender,
    long chaosRemainingMs)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly bool WithinRangedReach = withinRangedReach;
    public readonly long GcdMs = gcdMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly long? ReleaseRemainingMs = releaseRemainingMs;
    public readonly int ReleaseStacks = releaseStacks;
    public readonly long TempestRemainingMs = tempestRemainingMs;
    public readonly PartyBurstWindow Raid = raid;
    public readonly bool ExpectedSoon = expectedSoon;
    public readonly bool RoomBeforeRelease = roomBeforeRelease;
    public readonly bool InfuriateNeedsRoom = infuriateNeedsRoom;
    public readonly bool InfuriateAtMax = infuriateAtMax;
    public readonly bool HoldNonExpiringRend = holdNonExpiringRend;
    public readonly bool Overflow = overflow;
    public readonly ActionCatalogEntry? Combo = combo;
    public readonly bool RuinationReady = ruinationReady;
    public readonly bool RendReady = rendReady;
    public readonly ActionCatalogEntry? Chaos = chaos;
    public readonly ActionCatalogEntry? Spender = spender;
    public readonly long ChaosRemainingMs = chaosRemainingMs;
}

/// <summary>单帧只读战士 oGCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct WarriorOgcdContext(
    ICombatFrame frame,
    IResolverContext context,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    bool withinMeleeRange,
    bool withinRangedReach,
    bool melee,
    bool hasUptime,
    int hits,
    long gcdMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    bool releasing,
    bool canApplyTempest,
    bool hasTempest,
    byte? beast,
    PartyBurstWindow raid,
    bool expectedSoon,
    bool isSettled,
    bool holdBurstForDyingTrash,
    bool roomBeforeRelease)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly byte Level = level;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly bool WithinMeleeRange = withinMeleeRange;
    public readonly bool WithinRangedReach = withinRangedReach;
    public readonly bool Melee = melee;
    public readonly bool HasUptime = hasUptime;
    public readonly int Hits = hits;
    public readonly long GcdMs = gcdMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly bool Releasing = releasing;
    public readonly bool CanApplyTempest = canApplyTempest;
    public readonly bool HasTempest = hasTempest;
    public readonly byte? Beast = beast;
    public readonly PartyBurstWindow Raid = raid;
    public readonly bool ExpectedSoon = expectedSoon;
    public readonly bool IsSettled = isSettled;
    public readonly bool HoldBurstForDyingTrash = holdBurstForDyingTrash;
    public readonly bool RoomBeforeRelease = roomBeforeRelease;
}
