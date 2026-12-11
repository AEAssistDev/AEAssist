using AEAssist.ACR.BardAI.Core;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Rules;

/// <summary>诗人 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
public static class BardOgcdRules
{
    private const long PotionWindowTailMs = 10_000;
    private const long BurstWindowMinTailMs = 8_000;
    private const long SidewinderHoldForBurstMs = 5_000;
    private const long HeartbreakPoolBeforeBurstMs = 15_000;
    private const long HeartbreakNearCapMs = 3_500;
    private const long PreCutFlushLeadMs = 3_000;

    /// <summary>自顶向下求值的静态 oGCD 优先级规则表。</summary>
    public static readonly PriorityRule<BardContext>[] Rules =
    [
        new("ogcd.pre-pull-guard", PrePullGuard),
        new("ogcd.defensive-request", DefensiveRequest),
        new("ogcd.burst-potion", BurstPotion),
        new("ogcd.pre-cut-pitch-perfect", PreCutPitchPerfectFlush),
        new("ogcd.song-cycle", SongCycle),
        new("ogcd.burst-head", BurstHeadAlignment),
        new("ogcd.pitch-perfect", PitchPerfect),
        new("ogcd.empyreal-arrow", EmpyrealArrow),
        new("ogcd.sidewinder", Sidewinder),
        new("ogcd.heartbreak-or-rain-of-death", HeartbreakOrRainOfDeath),
    ];

    /// <summary>在给定帧上下文中按优先级链评估 oGCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in BardContext ctx, out string? matchedRuleId)
    {
        if (!ctx.CanSubmitOgcd)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<BardContext>(Rules, in ctx, out matchedRuleId);
    }

    // 0. 倒计时预拉期间禁止提交任何战歌、爆发或伤害能力技。
    private static ResolverResult PrePullGuard(in BardContext ctx) =>
        ctx.IsPrePull ? ResolverResult.StopLane : ResolverResult.NoDecision;

    // 1. 优先响应时间轴/手动触发的防御请求。
    private static ResolverResult DefensiveRequest(in BardContext ctx) =>
        BardDefensiveRules.TryResolveRequestedDefensive(in ctx, out var action)
            ? ctx.Ogcd(action, ActionTarget.Self)
            : ResolverResult.NoDecision;

    // 2. 爆发药：响应手动/时间轴爆发药触发，或在开启自动爆发药时对齐双团辅（或单开猛者）且受 2000ms 防重交保护。
    private static ResolverResult BurstPotion(in BardContext ctx)
    {
        if (!ctx.Targets.HasPrimary
            || ctx.HasPotionBuff
            || ctx.Runtime.IsPotionOnHold(ctx.SampledAtMs)
            || FrameQuery.RecentlyUsedAction(ctx.Frame, BardActions.PotionKey, BardRuntimeState.PotionHoldMs))
        {
            return ResolverResult.NoDecision;
        }

        var potion = FrameQuery.Action(ctx.Frame, BardActions.PotionKey);
        if (potion is not { Availability: Availability.Available, IsUnlocked: true, IsUsable: true, ResolvedId: not (null or 0u) })
            return ResolverResult.NoDecision;

        if (ctx.Control.HasRequestedPotion(ctx.SampledAtMs))
            return IntentBuild.Potion(BardActions.PotionKey);

        if (!ctx.AutoPotionEnabled
            || ctx.BurstBlocked
            || !ctx.TimelineBurstAllowed
            || ctx.Runtime.IsBurstLockedForRecovery(ctx.SampledAtMs))
        {
            return ResolverResult.NoDecision;
        }

        var alignedWithRaidBuffs = ctx.BattleVoiceRemainingMs >= PotionWindowTailMs
            && ctx.RadiantFinaleRemainingMs >= PotionWindowTailMs;
        var fallbackAligned = (ctx.IsBlocked(BardAction.BattleVoice) || ctx.IsBlocked(BardAction.RadiantFinale))
            && ctx.RagingRemainingMs >= PotionWindowTailMs;

        return alignedWithRaidBuffs || fallbackAligned
            ? IntentBuild.Potion(BardActions.PotionKey)
            : ResolverResult.NoDecision;
    }

    // 3. 切歌前完美音调泄栈：放浪神即将切走、收到强切命令或 Boss 即将离场时至少 1 层诗心先打 PP 再切歌。
    private static ResolverResult PreCutPitchPerfectFlush(in BardContext ctx)
    {
        if (!ctx.Targets.HasPrimary
            || ctx.ActiveSong != BardSong.WanderersMinuet
            || ctx.Repertoire < 1
            || !ctx.IsReady(BardAction.PitchPerfect))
        {
            return ResolverResult.NoDecision;
        }

        var manualCutPending = ctx.Control.TryResolveRequestedSongCut(
            ctx.SampledAtMs, ctx.ActiveSong, ctx.Runtime.LastNonEmptySong, out _);
        var imminentExpiry = ctx.SongRemainingMs <= PreCutFlushLeadMs;
        var imminentCut = ctx.Runtime.IsSongCutDue(ctx.ActiveSong, ctx.SongRemainingMs, ctx.SampledAtMs, extraLeadMs: 800);
        var imminentDowntime = ctx.Timeline.NextUntargetableStartMs(ctx.TimelineNowMs) is { } untargetable
            && untargetable - ctx.TimelineNowMs <= 2_500;

        return manualCutPending || imminentExpiry || imminentCut || imminentDowntime
            ? ctx.Ogcd(BardAction.PitchPerfect, ActionTarget.ForObjectId(ctx.Targets.Primary.ObjectId))
            : ResolverResult.NoDecision;
    }

    // 4. 战歌循环 WM -> MB -> AP（43s / 43s / 34s）：优先响应强切战歌命令，无歌立即开唱，零空档。
    private static ResolverResult SongCycle(in BardContext ctx)
    {
        if ((!ctx.Targets.HasPrimary && ctx.Frame.Encounter.InCombat != true)
            || ctx.Runtime.RecentlySubmittedSong(ctx.SampledAtMs))
        {
            return ResolverResult.NoDecision;
        }

        if (ctx.Control.TryResolveRequestedSongCut(
                ctx.SampledAtMs, ctx.ActiveSong, ctx.Runtime.LastNonEmptySong, out var requestedSong))
        {
            var requestedAction = ToSongAction(requestedSong);
            if (ctx.IsReady(requestedAction))
                return ctx.Ogcd(requestedAction, ActionTarget.Self);
        }

        if (ctx.ActiveSong == BardSong.None)
        {
            var firstSong = NextSongInCycle(ctx.Runtime.LastNonEmptySong);
            var secondSong = NextSongInCycle(firstSong);
            var thirdSong = NextSongInCycle(secondSong);

            var first = ToSongAction(firstSong);
            var second = ToSongAction(secondSong);
            var third = ToSongAction(thirdSong);

            if (ctx.IsReady(first))
                return ctx.Ogcd(first, ActionTarget.Self);
            if (ctx.IsReady(second))
                return ctx.Ogcd(second, ActionTarget.Self);
            if (ctx.IsReady(third))
                return ctx.Ogcd(third, ActionTarget.Self);
            return ResolverResult.NoDecision;
        }

        if (!ctx.Runtime.IsSongCutDue(ctx.ActiveSong, ctx.SongRemainingMs, ctx.SampledAtMs))
            return ResolverResult.NoDecision;

        var nextSong = NextSongInCycle(ctx.ActiveSong);
        var nextAction = ToSongAction(nextSong);
        if (ctx.IsReady(nextAction))
            return ctx.Ogcd(nextAction, ActionTarget.Self);

        // 若首选下一首因 CD/禁令未就绪且当前歌即将彻底断档，退回其余可用战歌以保持零断档。
        if (ctx.SongRemainingMs <= 1_500)
        {
            var fallbackSong = NextSongInCycle(nextSong);
            var fallbackAction = ToSongAction(fallbackSong);
            if (fallbackSong != ctx.ActiveSong && ctx.IsReady(fallbackAction))
                return ctx.Ogcd(fallbackAction, ActionTarget.Self);
        }

        return ResolverResult.NoDecision;
    }

    // 5. 爆发窗头四件对齐：猛者强击 -> 战斗之声 -> 光明神的最终乐章 -> 纷乱箭。
    private static ResolverResult BurstHeadAlignment(in BardContext ctx)
    {
        if (!ctx.Targets.HasPrimary
            || ctx.BurstBlocked
            || !ctx.TimelineBurstAllowed
            || ctx.Runtime.IsBurstLockedForRecovery(ctx.SampledAtMs))
        {
            return ResolverResult.NoDecision;
        }

        if (ctx.Timeline.CurrentAllowedBurstEndMs(ctx.TimelineNowMs) is { } winEnd
            && winEnd - ctx.TimelineNowMs < BurstWindowMinTailMs
            && ctx.RagingRemainingMs == 0
            && ctx.BattleVoiceRemainingMs == 0)
        {
            return ResolverResult.NoDecision;
        }

        var openerDelayReady = ctx.Runtime.HasOpenedBurstOnce
            || ctx.Timeline.HasBurstWindows
            || ctx.TimelineNowMs >= ctx.OpenerRagingDelayMs;

        if (openerDelayReady
            && ctx.IsReady(BardAction.RagingStrikes)
            && !FrameQuery.RecentlyUsedAction(ctx.Frame, BardActions.Of(BardAction.RagingStrikes).Key, 1_500)
            && (ctx.ActiveSong != BardSong.None || !AnySongReady(in ctx)))
        {
            return ctx.Ogcd(BardAction.RagingStrikes, ActionTarget.Self);
        }

        var ragingJustPressed = FrameQuery.RecentlyUsedAction(ctx.Frame, BardActions.Of(BardAction.RagingStrikes).Key, 1_500);
        if (ctx.IsReady(BardAction.BattleVoice)
            && !FrameQuery.RecentlyUsedAction(ctx.Frame, BardActions.Of(BardAction.BattleVoice).Key, 1_500)
            && ((ctx.RagingRemainingMs > 0 && !ragingJustPressed) || ctx.IsBlocked(BardAction.RagingStrikes)))
        {
            return ctx.Ogcd(BardAction.BattleVoice, ActionTarget.Self);
        }

        if (ctx.CodaCount >= 1
            && ctx.IsReady(BardAction.RadiantFinale)
            && !FrameQuery.RecentlyUsedAction(ctx.Frame, BardActions.Of(BardAction.RadiantFinale).Key, 1_500)
            && (ctx.BattleVoiceRemainingMs > 0 || ctx.IsBlocked(BardAction.BattleVoice))
            && (ctx.RagingRemainingMs > 0 || ctx.IsBlocked(BardAction.RagingStrikes)))
        {
            return ctx.Ogcd(BardAction.RadiantFinale, ActionTarget.Self);
        }

        var bvSettled = ctx.BattleVoiceRemainingMs > 0
            || ctx.IsBlocked(BardAction.BattleVoice)
            || ctx.CooldownRemainingMs(BardAction.BattleVoice) > 5_000;
        var rfSettled = ctx.RadiantFinaleRemainingMs > 0
            || ctx.CodaCount == 0
            || ctx.IsBlocked(BardAction.RadiantFinale)
            || ctx.CooldownRemainingMs(BardAction.RadiantFinale) > 5_000;

        if (!ctx.HasBarrage
            && ctx.ResonantArrowRemainingMs == 0
            && ctx.IsReady(BardAction.Barrage)
            && !FrameQuery.RecentlyUsedAction(ctx.Frame, BardActions.Of(BardAction.Barrage).Key, 1_500)
            && ((ctx.RagingRemainingMs > 0 && bvSettled && rfSettled)
                || (ctx.IsBlocked(BardAction.RagingStrikes) && ctx.IsBlocked(BardAction.BattleVoice))))
        {
            return ctx.Ogcd(BardAction.Barrage, ActionTarget.Self);
        }

        return ResolverResult.NoDecision;
    }

    // 6. 满 3 层诗心立即打完美音调。
    private static ResolverResult PitchPerfect(in BardContext ctx) =>
        ctx.Targets.HasPrimary
        && ctx.ActiveSong == BardSong.WanderersMinuet
        && ctx.Repertoire >= 3
        && ctx.IsReady(BardAction.PitchPerfect)
            ? ctx.Ogcd(BardAction.PitchPerfect, ActionTarget.ForObjectId(ctx.Targets.Primary.ObjectId))
            : ResolverResult.NoDecision;

    // 7. 战歌激活期间九天连箭卡 CD 即用。
    private static ResolverResult EmpyrealArrow(in BardContext ctx) =>
        ctx.Targets.HasPrimary
        && ctx.ActiveSong != BardSong.None
        && ctx.IsReady(BardAction.EmpyrealArrow)
            ? ctx.Ogcd(BardAction.EmpyrealArrow, ActionTarget.ForObjectId(ctx.Targets.Primary.ObjectId))
            : ResolverResult.NoDecision;

    // 8. 侧风诱导箭卡 CD 使用（起手或爆发前 5 秒内稍作对齐）。
    private static ResolverResult Sidewinder(in BardContext ctx)
    {
        if (!ctx.Targets.HasPrimary || !ctx.IsReady(BardAction.Sidewinder))
            return ResolverResult.NoDecision;

        var holdForImminentBurst = !ctx.BurstBlocked
            && !ctx.Runtime.IsBurstLockedForRecovery(ctx.SampledAtMs)
            && ctx.TimelineBurstAllowed
            && !ctx.IsBlocked(BardAction.RagingStrikes)
            && ctx.RagingRemainingMs == 0
            && ctx.CooldownRemainingMs(BardAction.RagingStrikes) <= SidewinderHoldForBurstMs;

        return holdForImminentBurst
            ? ResolverResult.NoDecision
            : ctx.Ogcd(BardAction.Sidewinder, ActionTarget.ForObjectId(ctx.Targets.Primary.ObjectId));
    }

    // 9. 碎心箭 / 死亡箭雨（>=2 目标用箭雨）：满层防溢出、爆发期内全倾泻、远离爆发窗卡 CD 消费。
    private static ResolverResult HeartbreakOrRainOfDeath(in BardContext ctx)
    {
        if (!ctx.Targets.HasPrimary)
            return ResolverResult.NoDecision;

        var action = !ctx.Frame.AoeDisabled
            && ctx.Targets.AoeCircleCount >= 2
            && ctx.IsReady(BardAction.RainOfDeath)
                ? BardAction.RainOfDeath
                : BardAction.HeartbreakShot;

        if (!ctx.IsReady(action))
            return ResolverResult.NoDecision;

        ref readonly var entry = ref BardActions.EntryOf(action);
        var state = FrameQuery.Action(ctx.Frame, entry.Key);
        var charges = state?.CurrentCharges ?? 1;
        var maxCharges = state?.MaximumCharges ?? 3;
        var nextChargeMs = state?.NextChargeRemainingMs ?? long.MaxValue;

        var inBurst = ctx.RagingRemainingMs > 0
            || ctx.BattleVoiceRemainingMs > 0
            || ctx.RadiantFinaleRemainingMs > 0;
        var burstFarOrDisabled = ctx.BurstBlocked
            || ctx.IsBlocked(BardAction.RagingStrikes)
            || ctx.Runtime.IsBurstLockedForRecovery(ctx.SampledAtMs)
            || ctx.CooldownRemainingMs(BardAction.RagingStrikes) > HeartbreakPoolBeforeBurstMs;
        var preventOvercap = charges >= maxCharges
            || (charges >= maxCharges - 1 && nextChargeMs <= HeartbreakNearCapMs);

        return preventOvercap || inBurst || burstFarOrDisabled
            ? ctx.Ogcd(action, ActionTarget.ForObjectId(ctx.Targets.Primary.ObjectId))
            : ResolverResult.NoDecision;
    }

    private static BardSong NextSongInCycle(BardSong current) => current switch
    {
        BardSong.WanderersMinuet => BardSong.MagesBallad,
        BardSong.MagesBallad => BardSong.ArmysPaeon,
        _ => BardSong.WanderersMinuet,
    };

    private static BardAction ToSongAction(BardSong song) => song switch
    {
        BardSong.WanderersMinuet => BardAction.WanderersMinuet,
        BardSong.MagesBallad => BardAction.MagesBallad,
        _ => BardAction.ArmysPaeon,
    };

    private static bool AnySongReady(in BardContext ctx) =>
        ctx.IsReady(BardAction.WanderersMinuet)
        || ctx.IsReady(BardAction.MagesBallad)
        || ctx.IsReady(BardAction.ArmysPaeon);
}
