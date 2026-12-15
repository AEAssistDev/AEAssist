using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Reaper;

namespace AEAssist.ACR.ReaperAI;

/// <summary>钐镰客单帧 GCD 栈上求值上下文（零堆分配）。</summary>
internal readonly ref struct ReaperGcdContext(
    ICombatFrame frame,
    byte level,
    in ReaperGauge gauge,
    EntitySnapshot target,
    ActionTarget hostile,
    ulong? native,
    float? distance,
    bool withinMelee,
    bool withinRanged,
    bool moving,
    bool saveTrashBurst,
    bool packDying,
    int circleHits,
    int coneHits,
    long fightRemainingMs,
    long downtimeInMs,
    bool fightEnding,
    bool downtimeSoon,
    long nextGcdMs,
    bool inBurst,
    long arcaneCircleCd,
    long ddRemaining,
    bool recentlyAppliedDd,
    bool enshrouded,
    bool hasExecutioner,
    bool hasSoulReaver,
    long perfectioLeft,
    bool forecast)
{
    public ICombatFrame Frame { get; } = frame;
    public byte Level { get; } = level;
    public ReaperGauge Gauge { get; } = gauge;
    public EntitySnapshot Target { get; } = target;
    public ActionTarget Hostile { get; } = hostile;
    public ulong? Native { get; } = native;
    public float? Distance { get; } = distance;
    public bool WithinMelee { get; } = withinMelee;
    public bool WithinRanged { get; } = withinRanged;
    public bool Moving { get; } = moving;
    public bool SaveTrashBurst { get; } = saveTrashBurst;
    public bool PackDying { get; } = packDying;
    public int CircleHits { get; } = circleHits;
    public int ConeHits { get; } = coneHits;
    public long FightRemainingMs { get; } = fightRemainingMs;
    public long DowntimeInMs { get; } = downtimeInMs;
    public bool FightEnding { get; } = fightEnding;
    public bool DowntimeSoon { get; } = downtimeSoon;
    public long NextGcdMs { get; } = nextGcdMs;
    public bool InBurst { get; } = inBurst;
    public long ArcaneCircleCd { get; } = arcaneCircleCd;
    public long DdRemaining { get; } = ddRemaining;
    public bool RecentlyAppliedDd { get; } = recentlyAppliedDd;
    public bool Enshrouded { get; } = enshrouded;
    public bool HasExecutioner { get; } = hasExecutioner;
    public bool HasSoulReaver { get; } = hasSoulReaver;
    public bool IsPostComboLocked => Enshrouded || HasExecutioner || HasSoulReaver;
    public long PerfectioLeft { get; } = perfectioLeft;
    public bool Forecast { get; } = forecast;
}

/// <summary>钐镰客单帧 oGCD 栈上求值上下文（零堆分配）。</summary>
internal readonly ref struct ReaperOgcdContext(
    ICombatFrame frame,
    ICallbackContext? context,
    byte level,
    in ReaperGauge gauge,
    EntitySnapshot target,
    ActionTarget hostile,
    ulong? native,
    float? distance,
    bool withinMelee,
    bool withinRanged,
    bool packDying,
    int circleHits,
    int coneHits,
    long fightRemainingMs,
    bool fightEnding,
    bool downtimeSoon,
    bool downtimeBurstHold,
    bool timelineBurstHold,
    long arcaneCircleLeft,
    bool inBurst,
    long arcaneCircleCd,
    long nextAllowedBurst,
    long ddRemaining,
    bool enshrouded,
    bool hasReaverOrExecutioner,
    bool hasPerfectio)
{
    public ICombatFrame Frame { get; } = frame;
    public ICallbackContext? Context { get; } = context;
    public byte Level { get; } = level;
    public ReaperGauge Gauge { get; } = gauge;
    public EntitySnapshot Target { get; } = target;
    public ActionTarget Hostile { get; } = hostile;
    public ulong? Native { get; } = native;
    public float? Distance { get; } = distance;
    public bool WithinMelee { get; } = withinMelee;
    public bool WithinRanged { get; } = withinRanged;
    public bool PackDying { get; } = packDying;
    public int CircleHits { get; } = circleHits;
    public int ConeHits { get; } = coneHits;
    public long FightRemainingMs { get; } = fightRemainingMs;
    public bool FightEnding { get; } = fightEnding;
    public bool DowntimeSoon { get; } = downtimeSoon;
    public bool DowntimeBurstHold { get; } = downtimeBurstHold;
    public bool TimelineBurstHold { get; } = timelineBurstHold;
    public long ArcaneCircleLeft { get; } = arcaneCircleLeft;
    public bool InBurst { get; } = inBurst;
    public long ArcaneCircleCd { get; } = arcaneCircleCd;
    public long NextAllowedBurst { get; } = nextAllowedBurst;
    public long DdRemaining { get; } = ddRemaining;
    public bool Enshrouded { get; } = enshrouded;
    public bool HasReaverOrExecutioner { get; } = hasReaverOrExecutioner;
    public bool HasPerfectio { get; } = hasPerfectio;
}
