using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>单帧只读绝枪战士 GCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct GunbreakerGcdContext(
    ICombatFrame frame,
    IResolverContext context,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    bool withinMeleeRange,
    bool withinRangedReach,
    long gcdMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    byte ammo,
    byte ammoStep,
    int baseCap,
    long bloodfestLeftMs,
    bool inNoMercy,
    long noMercyCdMs,
    bool noMercySoon,
    long readyToBreakMs,
    long readyToReignMs,
    PartyBurstWindow raid,
    bool expectedSoon,
    ActionCatalogEntry? combo,
    bool comboWouldOvercap,
    bool doubleDownReady,
    bool gnashingReady,
    bool reignReady,
    bool sonicBreakReady,
    ActionCatalogEntry? spender)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly byte Level = level;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly bool WithinMeleeRange = withinMeleeRange;
    public readonly bool WithinRangedReach = withinRangedReach;
    public readonly long GcdMs = gcdMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly byte Ammo = ammo;
    public readonly byte AmmoStep = ammoStep;
    public readonly int BaseCap = baseCap;
    public readonly long BloodfestLeftMs = bloodfestLeftMs;
    public readonly bool InNoMercy = inNoMercy;
    public readonly long NoMercyCdMs = noMercyCdMs;
    public readonly bool NoMercySoon = noMercySoon;
    public readonly long ReadyToBreakMs = readyToBreakMs;
    public readonly long ReadyToReignMs = readyToReignMs;
    public readonly PartyBurstWindow Raid = raid;
    public readonly bool ExpectedSoon = expectedSoon;
    public readonly ActionCatalogEntry? Combo = combo;
    public readonly bool ComboWouldOvercap = comboWouldOvercap;
    public readonly bool DoubleDownReady = doubleDownReady;
    public readonly bool GnashingReady = gnashingReady;
    public readonly bool ReignReady = reignReady;
    public readonly bool SonicBreakReady = sonicBreakReady;
    public readonly ActionCatalogEntry? Spender = spender;
}

/// <summary>单帧只读绝枪战士 oGCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct GunbreakerOgcdContext(
    ICombatFrame frame,
    IResolverContext context,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    bool withinMeleeRange,
    bool withinBloodfestRange,
    bool melee,
    bool hasUptime,
    int hits,
    long gcdMs,
    long fightRemainingMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    bool inNoMercy,
    long noMercyCdMs,
    bool readyToReign,
    bool openerWaitingForRaidBuff,
    bool waitingForImminentRaidBuff,
    bool timelineBurstHold,
    bool downtimeBurstHold,
    bool holdBurstForDyingTrash,
    bool isSettled,
    ResolverResult? continuation)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly byte Level = level;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly bool WithinMeleeRange = withinMeleeRange;
    public readonly bool WithinBloodfestRange = withinBloodfestRange;
    public readonly bool Melee = melee;
    public readonly bool HasUptime = hasUptime;
    public readonly int Hits = hits;
    public readonly long GcdMs = gcdMs;
    public readonly long FightRemainingMs = fightRemainingMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly bool InNoMercy = inNoMercy;
    public readonly long NoMercyCdMs = noMercyCdMs;
    public readonly bool ReadyToReign = readyToReign;
    public readonly bool OpenerWaitingForRaidBuff = openerWaitingForRaidBuff;
    public readonly bool WaitingForImminentRaidBuff = waitingForImminentRaidBuff;
    public readonly bool TimelineBurstHold = timelineBurstHold;
    public readonly bool DowntimeBurstHold = downtimeBurstHold;
    public readonly bool HoldBurstForDyingTrash = holdBurstForDyingTrash;
    public readonly bool IsSettled = isSettled;
    public readonly ResolverResult? Continuation = continuation;
}
