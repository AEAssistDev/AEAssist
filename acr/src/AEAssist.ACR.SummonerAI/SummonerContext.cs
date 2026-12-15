using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Summoner;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>
/// 召唤师单帧栈上求值上下文（<c>readonly ref struct</c>）：聚合帧快照、量谱、
/// 目标与范围命中、时间轴窗口及爆发状态，供 GCD/oGCD 优先级链零分配读取。
/// </summary>
internal readonly ref struct SummonerContext
{
    private SummonerContext(
        ICombatFrame frame,
        ICallbackContext? callbackContext,
        SummonerPolicy policy,
        byte level,
        SummonerGauge gauge,
        bool forecast,
        bool isPrecombat,
        bool isCountdown,
        bool hasTarget,
        EntitySnapshot target,
        ulong? nativeTarget,
        int hits5,
        int hits8,
        int? presetHits8,
        bool moving,
        bool cannotHardcast,
        bool swift,
        bool canCast,
        long nowMs,
        long fightRemainingMs,
        long nextDowntimeInMs,
        bool fightEnding,
        bool downtimeImminent,
        bool timelineBurstHold,
        bool downtimeBurstHold,
        long nextAllowedBurstInMs,
        bool saveBurst,
        DungeonPackMetrics pack,
        bool holdDungeonBurst,
        bool holdDyingBossBurst,
        bool holdLongBurst,
        bool slipstreamWindowValid,
        bool slipstreamSafe,
        bool holdForSlipstream,
        bool canSpendCrimsonStrikeNow,
        bool holdForCrimsonStrike,
        long rawSearingCd,
        long searingCd,
        bool searingReady,
        bool waitForAllySearing)
    {
        Frame = frame;
        CallbackContext = callbackContext;
        Policy = policy;
        HasState = true;
        Level = level;
        Gauge = gauge;
        Forecast = forecast;
        IsPrecombat = isPrecombat;
        IsCountdown = isCountdown;
        HasTarget = hasTarget;
        Target = target;
        NativeTarget = nativeTarget;
        Hits5 = hits5;
        Hits8 = hits8;
        PresetHits8 = presetHits8;
        Moving = moving;
        CannotHardcast = cannotHardcast;
        Swift = swift;
        CanCast = canCast;
        NowMs = nowMs;
        FightRemainingMs = fightRemainingMs;
        NextDowntimeInMs = nextDowntimeInMs;
        FightEnding = fightEnding;
        DowntimeImminent = downtimeImminent;
        TimelineBurstHold = timelineBurstHold;
        DowntimeBurstHold = downtimeBurstHold;
        NextAllowedBurstInMs = nextAllowedBurstInMs;
        SaveBurst = saveBurst;
        Pack = pack;
        HoldDungeonBurst = holdDungeonBurst;
        HoldDyingBossBurst = holdDyingBossBurst;
        HoldLongBurst = holdLongBurst;
        SlipstreamWindowValid = slipstreamWindowValid;
        SlipstreamSafe = slipstreamSafe;
        HoldForSlipstream = holdForSlipstream;
        CanSpendCrimsonStrikeNow = canSpendCrimsonStrikeNow;
        HoldForCrimsonStrike = holdForCrimsonStrike;
        RawSearingCd = rawSearingCd;
        SearingCd = searingCd;
        SearingReady = searingReady;
        WaitForAllySearing = waitForAllySearing;
    }

    public ICombatFrame Frame { get; }
    public ICallbackContext? CallbackContext { get; }
    public SummonerPolicy Policy { get; }
    public bool HasState { get; }
    public byte Level { get; }
    public SummonerGauge Gauge { get; }
    public bool Forecast { get; }
    public bool IsPrecombat { get; }
    public bool IsCountdown { get; }
    public bool HasTarget { get; }
    public EntitySnapshot Target { get; }
    public ulong? NativeTarget { get; }
    public int Hits5 { get; }
    public int Hits8 { get; }
    public int? PresetHits8 { get; }
    public bool Moving { get; }
    public bool CannotHardcast { get; }
    public bool Swift { get; }
    public bool CanCast { get; }
    public long NowMs { get; }
    public long FightRemainingMs { get; }
    public long NextDowntimeInMs { get; }
    public bool FightEnding { get; }
    public bool DowntimeImminent { get; }
    public bool TimelineBurstHold { get; }
    public bool DowntimeBurstHold { get; }
    public long NextAllowedBurstInMs { get; }
    public bool SaveBurst { get; }
    public DungeonPackMetrics Pack { get; }
    public bool HoldDungeonBurst { get; }
    public bool HoldDyingBossBurst { get; }
    public bool HoldLongBurst { get; }
    public bool SlipstreamWindowValid { get; }
    public bool SlipstreamSafe { get; }
    public bool HoldForSlipstream { get; }
    public bool CanSpendCrimsonStrikeNow { get; }
    public bool HoldForCrimsonStrike { get; }
    public long RawSearingCd { get; }
    public long SearingCd { get; }
    public bool SearingReady { get; }
    public bool WaitForAllySearing { get; }

    /// <summary>构建用于 GCD 优先级评估的单帧上下文。</summary>
    public static SummonerContext ForGcd(
        ICombatFrame frame,
        SummonerPolicy policy,
        byte level,
        SummonerGauge gauge,
        EntitySnapshot? aimedAt,
        int? circleHits5,
        int? circleHits8,
        bool forecast,
        ICallbackContext? context)
    {
        var moving = frame.Player.IsMoving == true;
        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var swift = SummonerPolicy.Remaining(frame, SwiftcastStatus) > 0;
        var canCast = !cannotHardcast || swift;
        var isPrecombat = frame.Encounter.InCombat != true && !frame.IsProactiveAttack;
        if (isPrecombat)
        {
            var isCountdown = TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown;
            return new SummonerContext(
                frame, context, policy, level, gauge, forecast,
                isPrecombat: true, isCountdown: isCountdown,
                hasTarget: false, default, null, 0, 0, circleHits8,
                moving, cannotHardcast, swift, canCast,
                nowMs: 0, fightRemainingMs: long.MaxValue, nextDowntimeInMs: long.MaxValue,
                fightEnding: false, downtimeImminent: false, timelineBurstHold: false,
                downtimeBurstHold: false, nextAllowedBurstInMs: long.MaxValue,
                saveBurst: true, default,
                holdDungeonBurst: false, holdDyingBossBurst: false, holdLongBurst: false,
                slipstreamWindowValid: false, slipstreamSafe: false, holdForSlipstream: false,
                canSpendCrimsonStrikeNow: false, holdForCrimsonStrike: false,
                rawSearingCd: 0, searingCd: 0, searingReady: false, waitForAllySearing: false);
        }

        if (!SummonerPolicy.TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            return new SummonerContext(
                frame, context, policy, level, gauge, forecast,
                isPrecombat: false, isCountdown: false,
                hasTarget: false, default, null, 0, 0, circleHits8,
                moving, cannotHardcast, swift, canCast,
                nowMs: 0, fightRemainingMs: long.MaxValue, nextDowntimeInMs: long.MaxValue,
                fightEnding: false, downtimeImminent: false, timelineBurstHold: false,
                downtimeBurstHold: false, nextAllowedBurstInMs: long.MaxValue,
                saveBurst: true, default,
                holdDungeonBurst: false, holdDyingBossBurst: false, holdLongBurst: false,
                slipstreamWindowValid: false, slipstreamSafe: false, holdForSlipstream: false,
                canSpendCrimsonStrikeNow: false, holdForCrimsonStrike: false,
                rawSearingCd: 0, searingCd: 0, searingReady: false, waitForAllySearing: false);
        }

        policy.RefreshTimeline();
        var nowMs = policy.TimelineNowMs(frame);
        var fightRemainingMs = policy.Timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = policy.Timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= SummonerPolicy.FightEndDumpMs;
        var hits5 = SummonerPolicy.CircleHits(frame, target, SplashRadius, circleHits5);
        var hits8 = SummonerPolicy.CircleHits(frame, target, UmbralFlareRadius, circleHits8);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, SummonerSettings.DungeonSaveBurst, true);
        var pack = policy.MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();
        var holdDyingBossBurst = SummonerPolicy.IsDyingDungeonBoss(frame, target, pack, fightRemainingMs, saveBurst);
        var holdLongBurst = holdDungeonBurst || holdDyingBossBurst;
        var timelineBurstHold = policy.IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var nextAllowedBurstInMs = policy.Timeline.NextAllowedBurstInMs(nowMs);

        var nextGcdMs = Math.Max(0, forecast ? frame.ExecutionWindow.GcdRemainingMs ?? 0 : 0);
        var slipstreamWindowValid = !holdDungeonBurst
            && (fightRemainingMs >= 6_000 || fightRemainingMs == long.MaxValue)
            && (nextDowntimeInMs == long.MaxValue || nextDowntimeInMs >= 6_000);
        var slipstreamSafe = swift || (!cannotHardcast && slipstreamWindowValid);
        var garudaFavorLeft = SummonerPolicy.Remaining(frame, GarudasFavorStatus);
        var holdForSlipstream = garudaFavorLeft > nextGcdMs + 2_500
            && slipstreamWindowValid
            && (SummonerPolicy.HasStatus(frame, GarudasFavorStatus) || SummonerPolicy.Ready(frame, Slipstream, native, forecast));
        var crimsonStrikeLeft = SummonerPolicy.Remaining(frame, CrimsonStrikeReadyStatus);
        var canSpendCrimsonStrikeNow = SummonerPolicy.Ready(frame, CrimsonStrike, native, forecast)
            && SummonerPolicy.CanReachMelee(frame, target);
        var holdForCrimsonStrike = canSpendCrimsonStrikeNow
            || (crimsonStrikeLeft > nextGcdMs + 2_500 && crimsonStrikeLeft <= 30_000);

        return new SummonerContext(
            frame, context, policy, level, gauge, forecast,
            isPrecombat: false, isCountdown: false,
            hasTarget: true, target, native, hits5, hits8, circleHits8,
            moving, cannotHardcast, swift, canCast,
            nowMs, fightRemainingMs, nextDowntimeInMs,
            fightEnding, downtimeImminent: nextDowntimeInMs is > 0 and <= SummonerPolicy.DowntimeDumpMs,
            timelineBurstHold, downtimeBurstHold: false, nextAllowedBurstInMs,
            saveBurst, pack, holdDungeonBurst, holdDyingBossBurst, holdLongBurst,
            slipstreamWindowValid, slipstreamSafe, holdForSlipstream,
            canSpendCrimsonStrikeNow, holdForCrimsonStrike,
            rawSearingCd: 0, searingCd: 0, searingReady: false, waitForAllySearing: false);
    }

    /// <summary>构建用于 oGCD 优先级评估的单帧上下文。</summary>
    public static SummonerContext ForOgcd(
        ICombatFrame frame,
        SummonerPolicy policy,
        byte level,
        SummonerGauge gauge,
        EntitySnapshot target,
        ulong? native,
        int? circleHits5,
        int? circleHits8,
        ICallbackContext? context)
    {
        policy.RefreshTimeline();
        var nowMs = policy.TimelineNowMs(frame);
        var fightRemainingMs = policy.Timeline.FightRemainingMs(nowMs);
        var nextDowntimeInMs = policy.Timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= SummonerPolicy.FightEndDumpMs;
        var downtimeImminent = nextDowntimeInMs is > 0 and <= SummonerPolicy.DowntimeDumpMs;
        var timelineBurstHold = policy.IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = nextDowntimeInMs is > 0 and <= 10_000;
        var nextAllowedBurstInMs = policy.Timeline.NextAllowedBurstInMs(nowMs);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, SummonerSettings.DungeonSaveBurst, true);
        var pack = policy.MeasurePack(frame, in target);
        var holdDungeonBurst = pack.IsDungeonTrash && saveBurst && !pack.HasHealthyPack();
        var holdDyingBossBurst = SummonerPolicy.IsDyingDungeonBoss(frame, target, pack, fightRemainingMs, saveBurst);
        var holdLongBurst = holdDungeonBurst || holdDyingBossBurst;

        var rawSearingCd = SummonerPolicy.SearingLightCooldown(frame);
        var searingCd = policy.EffectiveSearingLightCooldown(rawSearingCd, nowMs, fightRemainingMs);
        var searingReady = !frame.BurstDisabled && level >= SearingLightLevel && SummonerPolicy.Ready(frame, SearingLight);
        var waitForAllySearing = !frame.BurstDisabled
            && PartyBuffOverlapQuery.HasOtherPartyMemberBuff(frame, SearingLightStatus, searingReady ? 0 : rawSearingCd);

        var hits5 = SummonerPolicy.CircleHits(frame, target, SplashRadius, circleHits5);
        var moving = frame.Player.IsMoving == true;
        var cannotHardcast = FrameQuery.CannotHardcast(frame);
        var swift = SummonerPolicy.Remaining(frame, SwiftcastStatus) > 0;
        var slipstreamWindowValid = !holdDungeonBurst
            && (fightRemainingMs >= 6_000 || fightRemainingMs == long.MaxValue)
            && (nextDowntimeInMs == long.MaxValue || nextDowntimeInMs >= 6_000);

        return new SummonerContext(
            frame, context, policy, level, gauge, forecast: false,
            isPrecombat: false, isCountdown: false,
            hasTarget: true, target, native, hits5, hits8: 0, circleHits8,
            moving, cannotHardcast, swift, canCast: !cannotHardcast || swift,
            nowMs, fightRemainingMs, nextDowntimeInMs,
            fightEnding, downtimeImminent, timelineBurstHold, downtimeBurstHold, nextAllowedBurstInMs,
            saveBurst, pack, holdDungeonBurst, holdDyingBossBurst, holdLongBurst,
            slipstreamWindowValid, slipstreamSafe: false, holdForSlipstream: false,
            canSpendCrimsonStrikeNow: false, holdForCrimsonStrike: false,
            rawSearingCd, searingCd, searingReady, waitForAllySearing);
    }
}
