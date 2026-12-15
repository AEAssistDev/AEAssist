using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Monk;

namespace AEAssist.ACR.MonkAI;

/// <summary>武僧单帧 GCD 栈上求值上下文（零堆分配）。</summary>
internal readonly ref struct MonkGcdContext(
    MonkPolicy policy,
    ICombatFrame frame,
    ICallbackContext? context,
    byte level,
    in MonkGauge gauge,
    EntitySnapshot? target,
    ActionTarget hostile,
    float? distance,
    bool withinMeleeRange,
    bool meleeReachable,
    bool nativeMeleeBlocked,
    int hits,
    long gcdMs,
    long fightRemainingMs,
    long downtimeInMs,
    bool fightEnding,
    bool finalGcdBeforeEndOrDowntime,
    long firesReplyLeft,
    long windsReplyLeft,
    bool dumpSoon,
    byte pbStacks,
    bool protectPerfectBalance,
    bool hasFormless,
    bool areaOnly,
    bool useAoeCombo,
    bool useAoeFinishers,
    bool holdWindsForRof,
    bool forecast)
{
    public MonkPolicy Policy { get; } = policy;
    public ICombatFrame Frame { get; } = frame;
    public ICallbackContext? Context { get; } = context;
    public byte Level { get; } = level;
    public MonkGauge Gauge { get; } = gauge;
    public EntitySnapshot? Target { get; } = target;
    public ActionTarget Hostile { get; } = hostile;
    public float? Distance { get; } = distance;
    public bool WithinMeleeRange { get; } = withinMeleeRange;
    public bool MeleeReachable { get; } = meleeReachable;
    public bool NativeMeleeBlocked { get; } = nativeMeleeBlocked;
    public int Hits { get; } = hits;
    public long GcdMs { get; } = gcdMs;
    public long FightRemainingMs { get; } = fightRemainingMs;
    public long DowntimeInMs { get; } = downtimeInMs;
    public bool FightEnding { get; } = fightEnding;
    public bool FinalGcdBeforeEndOrDowntime { get; } = finalGcdBeforeEndOrDowntime;
    public long FiresReplyLeft { get; } = firesReplyLeft;
    public long WindsReplyLeft { get; } = windsReplyLeft;
    public bool DumpSoon { get; } = dumpSoon;
    public byte PbStacks { get; } = pbStacks;
    public bool ProtectPerfectBalance { get; } = protectPerfectBalance;
    public bool HasFormless { get; } = hasFormless;
    public bool AreaOnly { get; } = areaOnly;
    public bool UseAoeCombo { get; } = useAoeCombo;
    public bool UseAoeFinishers { get; } = useAoeFinishers;
    public bool HoldWindsForRof { get; } = holdWindsForRof;
    public bool Forecast { get; } = forecast;
}

/// <summary>武僧单帧 oGCD 栈上求值上下文（零堆分配）。</summary>
internal readonly ref struct MonkOgcdContext(
    MonkPolicy policy,
    ICombatFrame frame,
    ICallbackContext? context,
    byte level,
    in MonkGauge gauge,
    EntitySnapshot? target,
    ActionTarget hostile,
    float? distance,
    bool withinMeleeRange,
    bool meleeReachable,
    bool hasUptime,
    long gcdMs,
    long fightRemainingMs,
    long downtimeInMs,
    bool fightEnding,
    int singlePotency,
    int aoePotency,
    bool rofActive,
    bool brotherhoodActive,
    in DungeonPackMetrics pack,
    bool trashSave,
    bool bossNearlyDead,
    bool holdLongTrashBurst,
    bool holdShortTrashBurst,
    bool openerSettled,
    bool allowBurstWindow,
    bool waitForExpectedSupport,
    long rofCd,
    bool waitForBrotherhood,
    bool waitRowForRof,
    bool yieldChakraForBurst)
{
    public MonkPolicy Policy { get; } = policy;
    public ICombatFrame Frame { get; } = frame;
    public ICallbackContext? Context { get; } = context;
    public byte Level { get; } = level;
    public MonkGauge Gauge { get; } = gauge;
    public EntitySnapshot? Target { get; } = target;
    public ActionTarget Hostile { get; } = hostile;
    public float? Distance { get; } = distance;
    public bool WithinMeleeRange { get; } = withinMeleeRange;
    public bool MeleeReachable { get; } = meleeReachable;
    public bool HasUptime { get; } = hasUptime;
    public long GcdMs { get; } = gcdMs;
    public long FightRemainingMs { get; } = fightRemainingMs;
    public long DowntimeInMs { get; } = downtimeInMs;
    public bool FightEnding { get; } = fightEnding;
    public int SinglePotency { get; } = singlePotency;
    public int AoePotency { get; } = aoePotency;
    public bool RofActive { get; } = rofActive;
    public bool BrotherhoodActive { get; } = brotherhoodActive;
    public DungeonPackMetrics Pack { get; } = pack;
    public bool TrashSave { get; } = trashSave;
    public bool BossNearlyDead { get; } = bossNearlyDead;
    public bool HoldLongTrashBurst { get; } = holdLongTrashBurst;
    public bool HoldShortTrashBurst { get; } = holdShortTrashBurst;
    public bool OpenerSettled { get; } = openerSettled;
    public bool AllowBurstWindow { get; } = allowBurstWindow;
    public bool WaitForExpectedSupport { get; } = waitForExpectedSupport;
    public long RofCd { get; } = rofCd;
    public bool WaitForBrotherhood { get; } = waitForBrotherhood;
    public bool WaitRowForRof { get; } = waitRowForRof;
    public bool YieldChakraForBurst { get; } = yieldChakraForBurst;
}
