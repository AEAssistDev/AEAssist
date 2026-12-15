using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>忍者单帧 GCD 栈上求值上下文（零堆分配）。</summary>
internal readonly ref struct NinjaGcdContext(
    NinjaPolicy policy,
    ICombatFrame frame,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    float? distance,
    bool withinMeleeRange,
    int selfHits,
    int targetAoeHits,
    bool trashDyingSave,
    bool dotonStationaryOk,
    long gcdMs,
    long fightRemainingMs,
    long downtimeInMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    bool hasTenChiJin,
    bool hasMudra,
    byte ninki,
    byte kazematoi,
    long shadowWalker,
    long kassatsu,
    byte raijuStacks,
    long raijuRemaining,
    long kamaitachiRemaining,
    long kunaiCd,
    bool expectedSoon,
    bool inBurst,
    uint combo,
    bool forecast)
{
    public NinjaPolicy Policy { get; } = policy;
    public ICombatFrame Frame { get; } = frame;
    public byte Level { get; } = level;
    public EntitySnapshot? Target { get; } = target;
    public ActionTarget Hostile { get; } = hostile;
    public float? Distance { get; } = distance;
    public bool WithinMeleeRange { get; } = withinMeleeRange;
    public int SelfHits { get; } = selfHits;
    public int TargetAoeHits { get; } = targetAoeHits;
    public bool TrashDyingSave { get; } = trashDyingSave;
    public bool DotonStationaryOk { get; } = dotonStationaryOk;
    public long GcdMs { get; } = gcdMs;
    public long FightRemainingMs { get; } = fightRemainingMs;
    public long DowntimeInMs { get; } = downtimeInMs;
    public bool DumpBeforeFightEnd { get; } = dumpBeforeFightEnd;
    public bool DowntimeSoon { get; } = downtimeSoon;
    public bool HasTenChiJin { get; } = hasTenChiJin;
    public bool HasMudra { get; } = hasMudra;
    public bool IsNinjutsuLocked => HasTenChiJin || HasMudra;
    public byte Ninki { get; } = ninki;
    public byte Kazematoi { get; } = kazematoi;
    public long ShadowWalker { get; } = shadowWalker;
    public long Kassatsu { get; } = kassatsu;
    public byte RaijuStacks { get; } = raijuStacks;
    public long RaijuRemaining { get; } = raijuRemaining;
    public long KamaitachiRemaining { get; } = kamaitachiRemaining;
    public long KunaiCd { get; } = kunaiCd;
    public bool ExpectedSoon { get; } = expectedSoon;
    public bool InBurst { get; } = inBurst;
    public uint Combo { get; } = combo;
    public bool Forecast { get; } = forecast;
}

/// <summary>忍者单帧 oGCD 栈上求值上下文（零堆分配）。</summary>
internal readonly ref struct NinjaOgcdContext(
    NinjaPolicy policy,
    ICombatFrame frame,
    IResolverContext context,
    AcrTimelineView? timeline,
    MotionStateTracker? motion,
    byte level,
    EntitySnapshot? target,
    ActionTarget hostile,
    float? distance,
    bool withinMeleeRange,
    bool meleeReachable,
    int selfHits,
    int targetAoeHits,
    int frogHits,
    long gcdMs,
    bool dumpBeforeFightEnd,
    bool downtimeSoon,
    byte ninki,
    long shadowWalker,
    bool hasHigi,
    bool hasMeisui,
    bool hasTenriReady,
    bool expectedSoon,
    bool holdBurstForRaid,
    bool inBurst,
    long kunaiCd,
    long dokumoriCd,
    long bunshinCd,
    bool burstAllowed,
    in DungeonPackMetrics pack,
    bool holdLongTrashBurst,
    bool holdShortTrashBurst)
{
    public NinjaPolicy Policy { get; } = policy;
    public ICombatFrame Frame { get; } = frame;
    public IResolverContext Context { get; } = context;
    public AcrTimelineView? Timeline { get; } = timeline;
    public MotionStateTracker? Motion { get; } = motion;
    public byte Level { get; } = level;
    public EntitySnapshot? Target { get; } = target;
    public ActionTarget Hostile { get; } = hostile;
    public float? Distance { get; } = distance;
    public bool WithinMeleeRange { get; } = withinMeleeRange;
    public bool MeleeReachable { get; } = meleeReachable;
    public int SelfHits { get; } = selfHits;
    public int TargetAoeHits { get; } = targetAoeHits;
    public int FrogHits { get; } = frogHits;
    public long GcdMs { get; } = gcdMs;
    public bool DumpBeforeFightEnd { get; } = dumpBeforeFightEnd;
    public bool DowntimeSoon { get; } = downtimeSoon;
    public byte Ninki { get; } = ninki;
    public long ShadowWalker { get; } = shadowWalker;
    public bool HasHigi { get; } = hasHigi;
    public bool HasMeisui { get; } = hasMeisui;
    public bool HasTenriReady { get; } = hasTenriReady;
    public bool ExpectedSoon { get; } = expectedSoon;
    public bool HoldBurstForRaid { get; } = holdBurstForRaid;
    public bool InBurst { get; } = inBurst;
    public long KunaiCd { get; } = kunaiCd;
    public long DokumoriCd { get; } = dokumoriCd;
    public long BunshinCd { get; } = bunshinCd;
    public bool BurstAllowed { get; } = burstAllowed;
    public DungeonPackMetrics Pack { get; } = pack;
    public bool HoldLongTrashBurst { get; } = holdLongTrashBurst;
    public bool HoldShortTrashBurst { get; } = holdShortTrashBurst;
}
