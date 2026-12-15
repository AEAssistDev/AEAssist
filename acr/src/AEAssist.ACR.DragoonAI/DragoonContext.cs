using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>龙骑士单帧 GCD 求值上下文（栈上只读引用结构体，热路径零堆分配）。</summary>
internal readonly ref struct DragoonGcdContext
{
    public DragoonGcdContext(
        DragoonPolicy policy,
        AcrTimelineView timeline,
        ICombatFrame frame,
        ICallbackContext? context,
        byte level,
        in EntitySnapshot target,
        float? distance,
        ulong? native,
        EntitySnapshot? aimedAt,
        bool aoe,
        uint comboAction,
        bool draconianFire,
        bool meleeReach,
        bool saveBurst,
        long gcdMs,
        long nowMs,
        long fightRemainingMs,
        long downtimeInMs,
        bool forecast)
    {
        Policy = policy;
        Timeline = timeline;
        Frame = frame;
        Context = context;
        Level = level;
        Target = target;
        Distance = distance;
        Native = native;
        AimedAt = aimedAt;
        Aoe = aoe;
        ComboAction = comboAction;
        DraconianFire = draconianFire;
        MeleeReach = meleeReach;
        SaveBurst = saveBurst;
        GcdMs = gcdMs;
        NowMs = nowMs;
        FightRemainingMs = fightRemainingMs;
        DowntimeInMs = downtimeInMs;
        Forecast = forecast;
    }

    public readonly DragoonPolicy Policy;
    public readonly AcrTimelineView Timeline;
    public readonly ICombatFrame Frame;
    public readonly ICallbackContext? Context;
    public readonly byte Level;
    public readonly EntitySnapshot Target;
    public readonly float? Distance;
    public readonly ulong? Native;
    public readonly EntitySnapshot? AimedAt;
    public readonly bool Aoe;
    public readonly uint ComboAction;
    public readonly bool DraconianFire;
    public readonly bool MeleeReach;
    public readonly bool SaveBurst;
    public readonly long GcdMs;
    public readonly long NowMs;
    public readonly long FightRemainingMs;
    public readonly long DowntimeInMs;
    public readonly bool Forecast;
}

/// <summary>龙骑士单帧 oGCD 求值上下文（栈上只读引用结构体，热路径零堆分配）。</summary>
internal readonly ref struct DragoonOgcdContext
{
    public DragoonOgcdContext(
        ICombatFrame frame,
        ICallbackContext? context,
        byte level,
        in DragoonGauge gauge,
        in EntitySnapshot target,
        float? distance,
        ulong? native,
        bool aoe,
        uint comboAction,
        long fightRemainingMs,
        long downtimeInMs,
        bool fightEnding,
        bool downtimeImminent,
        bool downtimeBurstHold,
        bool litanyBurstHold,
        bool shortBurstHold,
        bool trashSave,
        bool holdLongTrashBurst,
        bool holdShortTrashBurst,
        bool isDyingPack,
        bool openerWaitingPowerSurge,
        bool openerEarlyForLitany,
        long lanceChargeLeft,
        long battleLitanyLeft,
        long lifeLeft,
        bool inHighBuff,
        long lanceChargeCd,
        long battleLitanyCd,
        long geirskogulCd,
        bool hasPartyLitany,
        long lifeSurgeLeft,
        long starcrossLeft,
        long nastrondLeft,
        long dragonsFlightLeft,
        long diveReadyLeft,
        bool holdJumpMoving,
        bool stardiverSingleWeaveBusy,
        bool dashSafe,
        bool waitForLitany,
        bool waitForLanceCharge,
        bool waitForCoreBuffs,
        long battleLitanyWaitUntilReadyMs)
    {
        Frame = frame;
        Context = context;
        Level = level;
        Gauge = gauge;
        Target = target;
        Distance = distance;
        Native = native;
        Aoe = aoe;
        ComboAction = comboAction;
        FightRemainingMs = fightRemainingMs;
        DowntimeInMs = downtimeInMs;
        FightEnding = fightEnding;
        DowntimeImminent = downtimeImminent;
        DowntimeBurstHold = downtimeBurstHold;
        LitanyBurstHold = litanyBurstHold;
        ShortBurstHold = shortBurstHold;
        TrashSave = trashSave;
        HoldLongTrashBurst = holdLongTrashBurst;
        HoldShortTrashBurst = holdShortTrashBurst;
        IsDyingPack = isDyingPack;
        OpenerWaitingPowerSurge = openerWaitingPowerSurge;
        OpenerEarlyForLitany = openerEarlyForLitany;
        LanceChargeLeft = lanceChargeLeft;
        BattleLitanyLeft = battleLitanyLeft;
        LifeLeft = lifeLeft;
        InHighBuff = inHighBuff;
        LanceChargeCd = lanceChargeCd;
        BattleLitanyCd = battleLitanyCd;
        GeirskogulCd = geirskogulCd;
        HasPartyLitany = hasPartyLitany;
        LifeSurgeLeft = lifeSurgeLeft;
        StarcrossLeft = starcrossLeft;
        NastrondLeft = nastrondLeft;
        DragonsFlightLeft = dragonsFlightLeft;
        DiveReadyLeft = diveReadyLeft;
        HoldJumpMoving = holdJumpMoving;
        StardiverSingleWeaveBusy = stardiverSingleWeaveBusy;
        DashSafe = dashSafe;
        WaitForLitany = waitForLitany;
        WaitForLanceCharge = waitForLanceCharge;
        WaitForCoreBuffs = waitForCoreBuffs;
        BattleLitanyWaitUntilReadyMs = battleLitanyWaitUntilReadyMs;
    }

    public readonly ICombatFrame Frame;
    public readonly ICallbackContext? Context;
    public readonly byte Level;
    public readonly DragoonGauge Gauge;
    public readonly EntitySnapshot Target;
    public readonly float? Distance;
    public readonly ulong? Native;
    public readonly bool Aoe;
    public readonly uint ComboAction;
    public readonly long FightRemainingMs;
    public readonly long DowntimeInMs;
    public readonly bool FightEnding;
    public readonly bool DowntimeImminent;
    public readonly bool DowntimeBurstHold;
    public readonly bool LitanyBurstHold;
    public readonly bool ShortBurstHold;
    public readonly bool TrashSave;
    public readonly bool HoldLongTrashBurst;
    public readonly bool HoldShortTrashBurst;
    public readonly bool IsDyingPack;
    public readonly bool OpenerWaitingPowerSurge;
    public readonly bool OpenerEarlyForLitany;
    public readonly long LanceChargeLeft;
    public readonly long BattleLitanyLeft;
    public readonly long LifeLeft;
    public readonly bool InHighBuff;
    public readonly long LanceChargeCd;
    public readonly long BattleLitanyCd;
    public readonly long GeirskogulCd;
    public readonly bool HasPartyLitany;
    public readonly long LifeSurgeLeft;
    public readonly long StarcrossLeft;
    public readonly long NastrondLeft;
    public readonly long DragonsFlightLeft;
    public readonly long DiveReadyLeft;
    public readonly bool HoldJumpMoving;
    public readonly bool StardiverSingleWeaveBusy;
    public readonly bool DashSafe;
    public readonly bool WaitForLitany;
    public readonly bool WaitForLanceCharge;
    public readonly bool WaitForCoreBuffs;
    public readonly long BattleLitanyWaitUntilReadyMs;
}
