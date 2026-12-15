using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>单帧只读暗黑骑士 GCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct DarkKnightGcdContext(
    ICombatFrame frame,
    IResolverContext context,
    EntitySnapshot? target,
    ActionTarget hostile,
    bool withinRangedReach,
    long gcdMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    byte blood,
    long? deliriumNewRemainingMs,
    int deliriumNewStacks,
    int deliriumOldStacks,
    PartyBurstWindow raid,
    bool expectedSoon,
    ActionCatalogEntry? combo,
    bool comboBloodOverflow,
    bool bloodWeaponOverflow,
    bool disesteemReady,
    long scornRemainingMs,
    ActionCatalogEntry? delirium3Step,
    ActionCatalogEntry? bloodSpender,
    bool holdBurstForDyingTrash,
    bool roomBeforeBurst)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly bool WithinRangedReach = withinRangedReach;
    public readonly long GcdMs = gcdMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly byte Blood = blood;
    public readonly long? DeliriumNewRemainingMs = deliriumNewRemainingMs;
    public readonly int DeliriumNewStacks = deliriumNewStacks;
    public readonly int DeliriumOldStacks = deliriumOldStacks;
    public readonly PartyBurstWindow Raid = raid;
    public readonly bool ExpectedSoon = expectedSoon;
    public readonly ActionCatalogEntry? Combo = combo;
    public readonly bool ComboBloodOverflow = comboBloodOverflow;
    public readonly bool BloodWeaponOverflow = bloodWeaponOverflow;
    public readonly bool DisesteemReady = disesteemReady;
    public readonly long ScornRemainingMs = scornRemainingMs;
    public readonly ActionCatalogEntry? Delirium3Step = delirium3Step;
    public readonly ActionCatalogEntry? BloodSpender = bloodSpender;
    public readonly bool HoldBurstForDyingTrash = holdBurstForDyingTrash;
    public readonly bool RoomBeforeBurst = roomBeforeBurst;
}

/// <summary>单帧只读暗黑骑士 oGCD 决策上下文（零堆分配栈结构体）。</summary>
internal readonly ref struct DarkKnightOgcdContext(
    ICombatFrame frame,
    IResolverContext context,
    AcrTimelineView? timeline,
    long timelineNowMs,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    bool withinMeleeRange,
    bool withinRangedReach,
    bool withinLineLength,
    bool melee,
    bool hasUptime,
    int hits,
    long gcdMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    bool isDungeonTrash,
    bool holdBurstForDyingTrash,
    long darksideMs,
    bool hasDarkArts,
    byte blood,
    uint mp,
    bool inOwnBurst,
    PartyBurstWindow raid,
    bool expectedSoon,
    ActionCatalogEntry? darksideAction,
    bool needInitialDarkside,
    bool urgentDarkside,
    bool nearMpCap,
    bool isSettled)
{
    public readonly ICombatFrame Frame = frame;
    public readonly IResolverContext Context = context;
    public readonly AcrTimelineView? Timeline = timeline;
    public readonly long TimelineNowMs = timelineNowMs;
    public readonly byte Level = level;
    public readonly EntitySnapshot? Target = target;
    public readonly ActionTarget Hostile = hostile;
    public readonly bool WithinMeleeRange = withinMeleeRange;
    public readonly bool WithinRangedReach = withinRangedReach;
    public readonly bool WithinLineLength = withinLineLength;
    public readonly bool Melee = melee;
    public readonly bool HasUptime = hasUptime;
    public readonly int Hits = hits;
    public readonly long GcdMs = gcdMs;
    public readonly bool DumpBeforeFightEnd = dumpBeforeFightEnd;
    public readonly bool DowntimeSoon = downtimeSoon;
    public readonly bool IsDungeonTrash = isDungeonTrash;
    public readonly bool HoldBurstForDyingTrash = holdBurstForDyingTrash;
    public readonly long DarksideMs = darksideMs;
    public readonly bool HasDarkArts = hasDarkArts;
    public readonly byte Blood = blood;
    public readonly uint Mp = mp;
    public readonly bool InOwnBurst = inOwnBurst;
    public readonly PartyBurstWindow Raid = raid;
    public readonly bool ExpectedSoon = expectedSoon;
    public readonly ActionCatalogEntry? DarksideAction = darksideAction;
    public readonly bool NeedInitialDarkside = needInitialDarkside;
    public readonly bool UrgentDarkside = urgentDarkside;
    public readonly bool NearMpCap = nearMpCap;
    public readonly bool IsSettled = isSettled;
}
