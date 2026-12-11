using AEAssist.ACR.BardAI.Core;
using AEAssist.ACR.BardAI.Rules;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Rules;

/// <summary>诗人 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
public static class BardGcdRules
{
    private const long PrePullLeadWindowMs = 800;
    private const long NormalDotRefreshMs = 4_500;
    private const long RagingDotSnapshotLeadMs = 3_000;
    private const long RagingDotSnapshotMaxRemainingMs = 25_000;
    private const long MinDotApplyLifeMs = 12_000;
    private const long MinDotApplyBeforeDowntimeMs = 9_000;
    private const long ApexRagingRemainingHoldMs = 8_000;
    private const long ApexRagingCooldownHoldMs = 12_000;
    private const long ProcExpiryUrgentMs = 5_000;

    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    public static readonly PriorityRule<BardContext>[] Rules =
    [
        new("gcd.pre-pull-guard", PrePullGuard),
        new("gcd.emergency-dot-safety", EmergencyDotSafety),
        new("gcd.burst-finishers", BurstFinishers),
        new("gcd.apex-arrow", ApexArrow),
        new("gcd.barrage-empower", BarrageEmpower),
        new("gcd.dot-maintenance", DotMaintenance),
        new("gcd.aoe-and-filler", AoeAndFiller),
    ];

    /// <summary>在给定帧上下文中按优先级链评估 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in BardContext ctx, out string? matchedRuleId)
    {
        if (!ctx.CanSubmitGcd || !ctx.Targets.HasPrimary)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<BardContext>(Rules, in ctx, out matchedRuleId);
    }

    // 1. 倒计时预拉守卫：仅在临近开怪窗口尾段提交带 PrePull 标志的首发战技，避免提前拉怪。
    private static ResolverResult PrePullGuard(in BardContext ctx)
    {
        if (!ctx.IsPrePull)
            return ResolverResult.NoDecision;

        if (ctx.PrePullOpenMs > PrePullLeadWindowMs)
            return ResolverResult.StopLane;

        var targetId = ctx.Targets.Primary.ObjectId;
        if (!ctx.DotBlocked
            && !ctx.Targets.PrimaryDotBlacklisted
            && !ctx.Targets.PrimaryDying
            && ctx.IsReady(BardAction.Stormbite))
        {
            return ctx.Gcd(BardAction.Stormbite, targetId, prePull: true);
        }

        return ctx.IsReady(BardAction.BurstShot)
            ? ctx.Gcd(BardAction.BurstShot, targetId, prePull: true)
            : ResolverResult.StopLane;
    }

    // 2. 紧急 DoT 安全续期：双 DoT 在身且即将掉线，或猛者尾段对齐高倍率快照、军神尾段防断时强制续期。
    private static ResolverResult EmergencyDotSafety(in BardContext ctx)
    {
        if (ctx.DotBlocked || ctx.Targets.PrimaryDotBlacklisted || ctx.Targets.PrimaryDying)
            return ResolverResult.NoDecision;

        var caustic = ctx.Targets.PrimaryCausticRemainingMs;
        var storm = ctx.Targets.PrimaryStormRemainingMs;
        if (caustic <= 0 || storm <= 0 || !ctx.IsReady(BardAction.IronJaws))
            return ResolverResult.NoDecision;

        if (ctx.Timeline.FightEndMs is { } fightEnd && fightEnd - ctx.TimelineNowMs < 8_000)
            return ResolverResult.NoDecision;

        if (ctx.Timeline.NextUntargetableStartMs(ctx.TimelineNowMs) is { } untargetable && untargetable - ctx.TimelineNowMs < 6_000)
            return ResolverResult.NoDecision;

        var low = Math.Min(caustic, storm);
        var safetyHit = ctx.IronJawsSafetyMs > 0 && low <= Math.Max(ctx.IronJawsSafetyMs, 3_000L);
        var ragingSnapshot = ctx.RagingRemainingMs is > 0 and <= RagingDotSnapshotLeadMs
            && low <= RagingDotSnapshotMaxRemainingMs;
        var armysSafety = ctx.ActiveSong == BardSong.ArmysPaeon
            && low <= Math.Max(3_000L, ctx.IronJawsSafetyMs);

        return safetyHit || ragingSnapshot || armysSafety
            ? ctx.Gcd(BardAction.IronJaws, ctx.Targets.Primary.ObjectId)
            : ResolverResult.NoDecision;
    }

    // 3. 高威力爆发终结技：返场余音 / 共鸣箭 / 爆裂箭；优先抢救即将过期的爆裂箭，并尽量对齐爆发窗口。
    private static ResolverResult BurstFinishers(in BardContext ctx)
    {
        var targetId = ctx.Targets.Primary.ObjectId;
        var inBurst = ctx.RagingRemainingMs > 0
            || ctx.BattleVoiceRemainingMs > 0
            || ctx.RadiantFinaleRemainingMs > 0;
        var burstSoon = !ctx.BurstBlocked
            && !ctx.Runtime.IsBurstLockedForRecovery(ctx.SampledAtMs)
            && !ctx.IsBlocked(BardAction.RagingStrikes)
            && ctx.TimelineBurstAllowed
            && ctx.CooldownRemainingMs(BardAction.RagingStrikes) <= 7_500;

        // 爆裂箭预备仅 10 秒：临期时最优先兑现。
        if (ctx.BlastArrowRemainingMs is > 0 and <= ProcExpiryUrgentMs && ctx.IsReady(BardAction.BlastArrow))
            return ctx.Gcd(BardAction.BlastArrow, targetId);

        if (ctx.RadiantEncoreRemainingMs > 0
            && (inBurst || !burstSoon || ctx.RadiantEncoreRemainingMs <= ProcExpiryUrgentMs)
            && ctx.IsReady(BardAction.RadiantEncore))
        {
            return ctx.Gcd(BardAction.RadiantEncore, targetId);
        }

        if (ctx.BlastArrowRemainingMs > 0
            && (inBurst || !burstSoon || ctx.BlastArrowRemainingMs <= ProcExpiryUrgentMs)
            && ctx.IsReady(BardAction.BlastArrow))
        {
            return ctx.Gcd(BardAction.BlastArrow, targetId);
        }

        if (ctx.ResonantArrowRemainingMs > 0
            && (inBurst || !burstSoon || ctx.ResonantArrowRemainingMs <= ProcExpiryUrgentMs)
            && ctx.IsReady(BardAction.ResonantArrow))
        {
            return ctx.Gcd(BardAction.ResonantArrow, targetId);
        }

        return ResolverResult.NoDecision;
    }

    // 4. 绝峰箭：受留绝峰开关约束；满 100 灵魂之声防溢出，或 >= 80 对齐猛者尾段；遵循 8s/12s 暂缓门以保证爆裂箭落入猛者。
    private static ResolverResult ApexArrow(in BardContext ctx)
    {
        if (ctx.HoldApex || ctx.SoulVoice < 80 || !ctx.IsReady(BardAction.ApexArrow))
            return ResolverResult.NoDecision;

        var fightEndingSoon = ctx.Timeline.FightEndMs is { } fightEnd
            && fightEnd - ctx.TimelineNowMs < 8_000;
        var ragingCd = ctx.CooldownRemainingMs(BardAction.RagingStrikes);
        var burstWillOpen = !ctx.BurstBlocked
            && !ctx.Runtime.IsBurstLockedForRecovery(ctx.SampledAtMs)
            && !ctx.IsBlocked(BardAction.RagingStrikes)
            && !fightEndingSoon;

        if (burstWillOpen)
        {
            if (ctx.RagingRemainingMs >= ApexRagingRemainingHoldMs && ctx.SoulVoice < 100)
                return ResolverResult.NoDecision;

            var windowOpenOrOpening = ctx.TimelineBurstAllowed
                || (ctx.Timeline.NextAllowedBurstStartMs(ctx.TimelineNowMs) is { } nextStart
                    && nextStart - ctx.TimelineNowMs < ApexRagingCooldownHoldMs);
            if (ctx.RagingRemainingMs == 0 && ctx.SoulVoice < 100 && ragingCd < ApexRagingCooldownHoldMs && windowOpenOrOpening)
                return ResolverResult.NoDecision;
        }

        if (ctx.SoulVoice >= 100
            || (ctx.SoulVoice >= 80 && ctx.RagingRemainingMs is > 0 and < ApexRagingRemainingHoldMs)
            || fightEndingSoon)
        {
            return ctx.Gcd(BardAction.ApexArrow, ctx.Targets.Primary.ObjectId);
        }

        return ResolverResult.NoDecision;
    }

    // 5. 纷乱箭强化：>=3 目标优先影噬箭，否则优先三段辉煌箭。
    private static ResolverResult BarrageEmpower(in BardContext ctx)
    {
        if (!ctx.HasBarrage)
            return ResolverResult.NoDecision;

        var targetId = ctx.Targets.Primary.ObjectId;
        if (!ctx.Frame.AoeDisabled && ctx.Targets.AoeCircleCount >= 3 && ctx.IsReady(BardAction.Shadowbite))
            return ctx.Gcd(BardAction.Shadowbite, targetId);

        if (ctx.IsReady(BardAction.RefulgentArrow))
            return ctx.Gcd(BardAction.RefulgentArrow, targetId);

        if (!ctx.Frame.AoeDisabled && ctx.Targets.AoeCircleCount >= 2 && ctx.IsReady(BardAction.Shadowbite))
            return ctx.Gcd(BardAction.Shadowbite, targetId);

        return ResolverResult.NoDecision;
    }

    // 6. 双目标 DoT 施加与维护：尊重 DoT 开关、限时抑制、TTK/停手与时间轴黑名单。
    private static ResolverResult DotMaintenance(in BardContext ctx)
    {
        if (ctx.DotBlocked)
            return ResolverResult.NoDecision;

        if (ctx.Timeline.FightEndMs is { } fightEnd && fightEnd - ctx.TimelineNowMs < MinDotApplyLifeMs)
            return ResolverResult.NoDecision;

        if (ctx.Timeline.NextUntargetableStartMs(ctx.TimelineNowMs) is { } untargetable
            && untargetable - ctx.TimelineNowMs < MinDotApplyBeforeDowntimeMs)
        {
            return ResolverResult.NoDecision;
        }

        if (!ctx.Targets.PrimaryDotBlacklisted && !ctx.Targets.PrimaryDying)
        {
            var primaryResult = TryMaintainDots(
                in ctx,
                ctx.Targets.Primary.ObjectId,
                ctx.Targets.PrimaryCausticRemainingMs,
                ctx.Targets.PrimaryStormRemainingMs,
                targetOverride: null);
            if (primaryResult.Outcome != ResolverOutcome.NoDecision)
                return primaryResult;
        }

        if (!ctx.SecondaryDotBlocked && ctx.Targets.HasSecondaryDotTarget && ctx.Targets.AoeCircleCount <= 2)
        {
            var secondaryId = ctx.Targets.SecondaryDotTarget.ObjectId;
            var secondaryResult = TryMaintainDots(
                in ctx,
                secondaryId,
                ctx.Targets.SecondaryCausticRemainingMs,
                ctx.Targets.SecondaryStormRemainingMs,
                targetOverride: secondaryId);
            if (secondaryResult.Outcome != ResolverOutcome.NoDecision)
                return secondaryResult;
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult TryMaintainDots(
        in BardContext ctx,
        ulong targetId,
        long causticMs,
        long stormMs,
        ulong? targetOverride)
    {
        if (causticMs > 0 && stormMs > 0)
        {
            if (Math.Min(causticMs, stormMs) <= NormalDotRefreshMs && ctx.IsReady(BardAction.IronJaws, targetOverride))
                return ctx.Gcd(BardAction.IronJaws, targetId);
            return ResolverResult.NoDecision;
        }

        if (stormMs == 0 && ctx.IsReady(BardAction.Stormbite, targetOverride))
            return ctx.Gcd(BardAction.Stormbite, targetId);

        if (causticMs == 0 && ctx.IsReady(BardAction.CausticBite, targetOverride))
            return ctx.Gcd(BardAction.CausticBite, targetId);

        return ResolverResult.NoDecision;
    }

    // 7. AoE 与常规触发填充：影噬箭 (>=2 圆) -> 百首龙牙箭 (>=2 扇) -> 辉煌箭 (鹰眼) -> 爆发射击保底。
    private static ResolverResult AoeAndFiller(in BardContext ctx)
    {
        var targetId = ctx.Targets.Primary.ObjectId;
        if (!ctx.Frame.AoeDisabled && ctx.Targets.AoeCircleCount >= 2 && ctx.IsReady(BardAction.Shadowbite))
            return ctx.Gcd(BardAction.Shadowbite, targetId);

        if (!ctx.Frame.AoeDisabled && ctx.Targets.AoeConeCount >= 2 && ctx.IsReady(BardAction.Ladonsbite))
            return ctx.Gcd(BardAction.Ladonsbite, targetId);

        if (ctx.IsReady(BardAction.RefulgentArrow))
            return ctx.Gcd(BardAction.RefulgentArrow, targetId);

        return ctx.IsReady(BardAction.BurstShot)
            ? ctx.Gcd(BardAction.BurstShot, targetId)
            : ResolverResult.NoDecision;
    }
}
