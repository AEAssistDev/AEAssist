using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.BlueMageAI.BlueMagePolicy;
using static AEAssist4.Jobs.BlueMage.BlueMageJobFacts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>青魔法师 GCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct BlueMageGcdContext
{
    public readonly ICombatFrame Frame;
    public readonly bool Forecast;
    public readonly bool HealEnabled;
    public readonly bool CleanseEnabled;
    public readonly bool MoonFluteEnabled;
    public readonly bool FinalStingEnabled;
    public readonly long WaxingLeft;
    public readonly bool ShouldUseGobskin;
    public readonly bool HasTarget;
    public readonly EntitySnapshot Target;
    public readonly ulong? Native;
    public readonly long FightRemainingMs;
    public readonly long NextDowntimeInMs;
    public readonly bool FightEnding;
    public readonly bool DowntimeImminent;
    public readonly bool TimelineBurstHold;
    public readonly bool DowntimeBurstHold;
    public readonly long GcdLeadMs;
    public readonly long TargetAvailableMs;
    public readonly bool SwiftcastActive;
    public readonly bool CannotHardcastWithoutSwiftcast;
    public readonly bool Aoe;
    public readonly bool Cleave2;
    public readonly bool HoldBurst;
    public readonly bool DotBlacklisted;
    public readonly bool BristleActive;
    public readonly bool BristlePending;
    public readonly bool HarmonizeActive;
    public readonly bool HarmonizePending;
    public readonly bool TingleActive;
    public readonly bool TinglePending;
    public readonly bool CanOpenMoonFlute;
    public readonly bool NeedsBreath;
    public readonly bool NeedsMortalFlame;
    public readonly bool NeedsSongOfTorment;
    public readonly bool TripleReadySoon;
    public readonly bool MoonFluteSoon;
    public readonly bool ReserveMpForRestore;

    public BlueMageGcdContext(
        ICombatFrame frame,
        bool forecast,
        bool healEnabled,
        bool cleanseEnabled,
        bool moonFluteEnabled,
        bool finalStingEnabled,
        long waxingLeft,
        bool shouldUseGobskin,
        bool hasTarget,
        in EntitySnapshot target,
        ulong? native,
        long fightRemainingMs,
        long nextDowntimeInMs,
        bool fightEnding,
        bool downtimeImminent,
        bool timelineBurstHold,
        bool downtimeBurstHold,
        long gcdLeadMs,
        long targetAvailableMs,
        bool swiftcastActive,
        bool cannotHardcastWithoutSwiftcast,
        bool aoe,
        bool cleave2,
        bool holdBurst,
        bool dotBlacklisted,
        bool bristleActive,
        bool bristlePending,
        bool harmonizeActive,
        bool harmonizePending,
        bool tingleActive,
        bool tinglePending,
        bool canOpenMoonFlute,
        bool needsBreath,
        bool needsMortalFlame,
        bool needsSongOfTorment,
        bool tripleReadySoon,
        bool moonFluteSoon,
        bool reserveMpForRestore)
    {
        Frame = frame;
        Forecast = forecast;
        HealEnabled = healEnabled;
        CleanseEnabled = cleanseEnabled;
        MoonFluteEnabled = moonFluteEnabled;
        FinalStingEnabled = finalStingEnabled;
        WaxingLeft = waxingLeft;
        ShouldUseGobskin = shouldUseGobskin;
        HasTarget = hasTarget;
        Target = target;
        Native = native;
        FightRemainingMs = fightRemainingMs;
        NextDowntimeInMs = nextDowntimeInMs;
        FightEnding = fightEnding;
        DowntimeImminent = downtimeImminent;
        TimelineBurstHold = timelineBurstHold;
        DowntimeBurstHold = downtimeBurstHold;
        GcdLeadMs = gcdLeadMs;
        TargetAvailableMs = targetAvailableMs;
        SwiftcastActive = swiftcastActive;
        CannotHardcastWithoutSwiftcast = cannotHardcastWithoutSwiftcast;
        Aoe = aoe;
        Cleave2 = cleave2;
        HoldBurst = holdBurst;
        DotBlacklisted = dotBlacklisted;
        BristleActive = bristleActive;
        BristlePending = bristlePending;
        HarmonizeActive = harmonizeActive;
        HarmonizePending = harmonizePending;
        TingleActive = tingleActive;
        TinglePending = tinglePending;
        CanOpenMoonFlute = canOpenMoonFlute;
        NeedsBreath = needsBreath;
        NeedsMortalFlame = needsMortalFlame;
        NeedsSongOfTorment = needsSongOfTorment;
        TripleReadySoon = tripleReadySoon;
        MoonFluteSoon = moonFluteSoon;
        ReserveMpForRestore = reserveMpForRestore;
    }

    public bool CanCast(in ActionCatalogEntry action, ulong? nativeTarget = null)
    {
        if (!Ready(Frame, in action, nativeTarget, Forecast) || !CanCastWithMovement(Frame, in action))
            return false;
        if (Forecast)
            return true;

        var castMs = SwiftcastActive ? 0L : Math.Max(0L, FrameQuery.Action(Frame, action.Key)?.CastTimeMs ?? 0L);
        var commitMs = GcdLeadMs + castMs;
        if (WaxingLeft > 0 && WaxingLeft <= commitMs + WaxingExitSafetyMs)
            return false;

        return TargetAvailableMs > commitMs + TargetExitSafetyMs;
    }

    public bool CanReachTarget(in ActionCatalogEntry action, float maxRange) =>
        IsTargetReachable(Frame, in action, in Target, maxRange, !Forecast && GcdLeadMs > 0);
}

/// <summary>青魔法师 oGCD 优先级链只读帧上下文（栈上值类型，零堆分配）。</summary>
internal readonly ref struct BlueMageOgcdContext
{
    public readonly BlueMagePolicy Policy;
    public readonly ICombatFrame Frame;
    public readonly ICallbackContext? CallbackContext;
    public readonly byte Level;
    public readonly int? CircleHits;
    public readonly bool HealEnabled;
    public readonly long WaxingLeft;
    public readonly bool CanRunSurpanakhaChain;
    public readonly bool CanRunCombatOgcd;
    public readonly EntitySnapshot Target;
    public readonly ulong? Native;
    public readonly long FightRemainingMs;
    public readonly long NextDowntimeInMs;
    public readonly bool FightEnding;
    public readonly bool DowntimeImminent;
    public readonly bool TimelineBurstHold;
    public readonly bool DowntimeBurstHold;
    public readonly bool HoldBurst;
    public readonly bool DotBlacklisted;
    public readonly bool MoonFluteAvailable;
    public readonly bool HoldForMoonFlute;
    public readonly bool SpendMajorBurst;
    public readonly bool AoeEnabled;

    public BlueMageOgcdContext(
        BlueMagePolicy policy,
        ICombatFrame frame,
        ICallbackContext? callbackContext,
        byte level,
        int? circleHits,
        bool healEnabled,
        long waxingLeft,
        bool canRunSurpanakhaChain,
        bool canRunCombatOgcd,
        in EntitySnapshot target,
        ulong? native,
        long fightRemainingMs,
        long nextDowntimeInMs,
        bool fightEnding,
        bool downtimeImminent,
        bool timelineBurstHold,
        bool downtimeBurstHold,
        bool holdBurst,
        bool dotBlacklisted,
        bool moonFluteAvailable,
        bool holdForMoonFlute,
        bool spendMajorBurst,
        bool aoeEnabled)
    {
        Policy = policy;
        Frame = frame;
        CallbackContext = callbackContext;
        Level = level;
        CircleHits = circleHits;
        HealEnabled = healEnabled;
        WaxingLeft = waxingLeft;
        CanRunSurpanakhaChain = canRunSurpanakhaChain;
        CanRunCombatOgcd = canRunCombatOgcd;
        Target = target;
        Native = native;
        FightRemainingMs = fightRemainingMs;
        NextDowntimeInMs = nextDowntimeInMs;
        FightEnding = fightEnding;
        DowntimeImminent = downtimeImminent;
        TimelineBurstHold = timelineBurstHold;
        DowntimeBurstHold = downtimeBurstHold;
        HoldBurst = holdBurst;
        DotBlacklisted = dotBlacklisted;
        MoonFluteAvailable = moonFluteAvailable;
        HoldForMoonFlute = holdForMoonFlute;
        SpendMajorBurst = spendMajorBurst;
        AoeEnabled = aoeEnabled;
    }
}
