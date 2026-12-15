using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>赤魔法师 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class RedMageOgcdRules
{
    private const long ChargeOvercapBufferMs = 5_000;

    /// <summary>自顶向下求值的静态 oGCD 优先级规则表。</summary>
    public static readonly PriorityRule<RedMageContext>[] Rules =
    [
        new("rdm.ogcd.embolden", EmboldenRule),
        new("rdm.ogcd.second-blade-weave", SecondBladeWeave),
        new("rdm.ogcd.manafication", ManaficationRule),
        new("rdm.ogcd.sustained-short-cd", SustainedShortCd),
        new("rdm.ogcd.vice-of-thorns", ViceOfThornsRule),
        new("rdm.ogcd.prefulgence", PrefulgenceRule),
        new("rdm.ogcd.short-cd", ShortCd),
        new("rdm.ogcd.weave-shift", WeaveShift),
        new("rdm.ogcd.acceleration", AccelerationRule),
        new("rdm.ogcd.engagement", EngagementRule),
        new("rdm.ogcd.displacement", DisplacementRule),
        new("rdm.ogcd.corps-a-corps", CorpsACorpsRule),
        new("rdm.ogcd.swiftcast", SwiftcastRule),
    ];

    /// <summary>按优先级链评估赤魔法师 oGCD 动作，并输出命中的稳定规则标识。</summary>
    public static ResolverResult Evaluate(in RedMageContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<RedMageContext>(Rules, in ctx, out matchedRuleId);

    // 1. 鼓励：避开队友同源鼓励与时间轴禁爆发/停手窗口，开窗即织入以覆盖整轮近战与能力技爆发。
    private static ResolverResult EmboldenRule(in RedMageContext ctx)
    {
        var waitForBlade = ctx.Policy.CountdownPull && ctx.Level >= ManaficationLevel && !ctx.Policy.FirstBlade && ctx.NowMs < 12_000;
        var bladeWindow = ctx.Frame.ExecutionWindow;
        var secondWeaveClose = Math.Max(600L, bladeWindow.WeaveLockBudgetMs ?? 600)
            + (bladeWindow.EstimatedLatencyMs ?? 0) + (bladeWindow.SafetyMarginMs ?? 0);
        var lateSecond = ctx.SecondBlade && ctx.EmboldenCdMs == 0
            && !ctx.ReadyOnTarget(Fleche) && !ctx.ReadyOnTarget(ContreSixte)
            && RedMagePolicy.ShortCooldownSoon(ctx.Frame, EnchantedRedoublementRecastMs)
            && bladeWindow.GcdRemainingMs is { } bladeLeft && bladeLeft <= EnchantedMeleeShortRecastMs / 2
            && bladeLeft >= secondWeaveClose;
        var rangedBurst = ctx.IsRepeatBurstWindow && ctx.EmboldenReady && !ctx.InCombo && ctx.ReadySelf(Manafication)
            && !ctx.CanReach(EnchantedRiposte, MeleeRange)
            && ctx.CanReach(RangedRiposte, SpellRange);

        if ((!ctx.IsRepeatBurstWindow || ctx.ThirdBlade || lateSecond || rangedBurst)
            && !waitForBlade && ctx.EmboldenReady && !ctx.HoldDungeonBurst && !ctx.WaitForAllyEmbolden
            && !ctx.TimelineBurstHold && !ctx.DowntimeBurstHold && ctx.FightRemainingMs > 8_000)
        {
            return SelfAbility(Embolden, allowIdle: true);
        }

        return ResolverResult.NoDecision;
    }

    // 1.5. 第二剑单插保护：仅织入已就绪的短 CD 能力技，否则留到第三剑后双插鼓励 + 魔元化。
    private static ResolverResult SecondBladeWeave(in RedMageContext ctx)
    {
        if (!ctx.SecondBladeEmboldenHold)
            return ResolverResult.NoDecision;

        if (ctx.ReadyOnTarget(Fleche))
            return Strike(Fleche);
        if (ctx.ReadyOnTarget(ContreSixte))
            return Strike(ContreSixte);

        return ResolverResult.NoDecision;
    }

    // 2. 魔元化：单窗口常规开启或双决断第三剑后与鼓励对齐，禁爆发/停手/道中残血保留。
    private static ResolverResult ManaficationRule(in RedMageContext ctx)
    {
        if (ctx.SecondBladeEmboldenHold || !ctx.CanAttemptManafication)
            return ResolverResult.NoDecision;

        return ctx.ReadySelf(Manafication)
            ? SelfAbility(Manafication)
            : ResolverResult.NoDecision;
    }

    // 2.5. 持续战斗 30s 后优先消化短 CD（飞刺/六分反击），但不抢第三剑双插或即将过期的触发。
    private static ResolverResult SustainedShortCd(in RedMageContext ctx)
    {
        if (ctx.SecondBladeEmboldenHold || ctx.HoldForPairedManafication)
            return ResolverResult.NoDecision;

        if (ctx.Sustained
            && !(ctx.IsRepeatBurstWindow && ctx.ThirdBlade && ctx.EmboldenLeftMs > 0 && ctx.Swordplay == 0)
            && RedMagePolicy.Remaining(ctx.Frame, ThornedFlourishStatus) is not (> 0 and <= 2_000)
            && RedMagePolicy.Remaining(ctx.Frame, PrefulgenceReadyStatus) is not (> 0 and <= 2_000))
        {
            if (ctx.Level >= FlecheLevel && ctx.ReadyOnTarget(Fleche))
                return Strike(Fleche);
            if (ctx.Level >= ContreSixteLevel && ctx.ReadyOnTarget(ContreSixte))
                return Strike(ContreSixte);
        }

        return ResolverResult.NoDecision;
    }

    // 3a. 荆棘环绕（鼓励附带）：四人本残血收尾且余量充足时留给下一波怪群。
    private static ResolverResult ViceOfThornsRule(in RedMageContext ctx)
    {
        if (ctx.SecondBladeEmboldenHold || ctx.HoldForPairedManafication)
            return ResolverResult.NoDecision;

        var thornedLeft = RedMagePolicy.Remaining(ctx.Frame, ThornedFlourishStatus);
        return thornedLeft > 0
            && ctx.Level >= ViceOfThornsLevel
            && ctx.ReadyOnTarget(ViceOfThorns)
            && (!ctx.HoldDungeonBurst || thornedLeft <= 6_000)
            ? Strike(ViceOfThorns)
            : ResolverResult.NoDecision;
    }

    // 3b. 光芒四射（魔元化附带）：对齐爆发窗口或临期抢救，四人本濒死波次留给下一波。
    private static ResolverResult PrefulgenceRule(in RedMageContext ctx)
    {
        if (ctx.SecondBladeEmboldenHold || ctx.HoldForPairedManafication)
            return ResolverResult.NoDecision;

        var prefulgenceLeft = RedMagePolicy.Remaining(ctx.Frame, PrefulgenceReadyStatus);
        return prefulgenceLeft > 0
            && ctx.Level >= PrefulgenceLevel
            && ctx.ReadyOnTarget(Prefulgence)
            && (!ctx.DyingDungeonTrash || prefulgenceLeft <= 6_000)
            && (ctx.InBurst || ctx.DowntimeImminent || prefulgenceLeft <= 6_000 || ctx.EmboldenCdMs > 10_000 || ctx.FightRemainingMs <= 6_000)
            ? Strike(Prefulgence)
            : ResolverResult.NoDecision;
    }

    // 4. 飞刺与六分反击：高威力短冷却，卡 CD 释放。
    private static ResolverResult ShortCd(in RedMageContext ctx)
    {
        if (ctx.SecondBladeEmboldenHold || ctx.HoldForPairedManafication)
            return ResolverResult.NoDecision;

        if (ctx.Level >= FlecheLevel && ctx.ReadyOnTarget(Fleche))
            return Strike(Fleche);
        if (ctx.Level >= ContreSixteLevel && ctx.ReadyOnTarget(ContreSixte))
            return Strike(ContreSixte);

        return ResolverResult.NoDecision;
    }

    // 5a. 用促进或即刻调整插槽对齐即将转好的短 CD（避免延后空转）。
    private static ResolverResult WeaveShift(in RedMageContext ctx)
    {
        if (!CanEvaluateLateOgcd(in ctx))
            return ResolverResult.NoDecision;

        var reserveThirdBladeDoubleWeave = IsReserveThirdBladeDoubleWeave(in ctx);
        var nextGcdEntersMelee = IsNextGcdEnteringMelee(in ctx);
        var canShift = ctx.Sustained && !ctx.InCombo && ctx.Swordplay == 0 && !ctx.Dualcast && !ctx.Accel
            && !RedMagePolicy.HasStatus(ctx.Frame, GrandImpactReadyStatus) && !ctx.Swift && !ctx.DowntimeImminent
            && !reserveThirdBladeDoubleWeave && !nextGcdEntersMelee;

        if (canShift && !ctx.HoldDungeonBurst && NeedsInstantWindow(ctx.Frame, ctx.Level))
        {
            if (ctx.Level >= GrandImpactLevel && ctx.ReadySelf(Acceleration))
                return SelfAbility(Acceleration);
            if (ctx.Level >= SwiftcastLevel && ctx.ReadySelf(Swiftcast))
                return SelfAbility(Swiftcast);
            if (ctx.Level >= AccelerationLevel && ctx.ReadySelf(Acceleration))
                return SelfAbility(Acceleration);
        }

        return ResolverResult.NoDecision;
    }

    // 5b. 促进：不覆盖已有促进/显贵冲击/连续咏唱，防满层溢出或服务爆发/移动。
    private static ResolverResult AccelerationRule(in RedMageContext ctx)
    {
        if (!CanEvaluateLateOgcd(in ctx))
            return ResolverResult.NoDecision;

        var reserveThirdBladeDoubleWeave = IsReserveThirdBladeDoubleWeave(in ctx);
        if (reserveThirdBladeDoubleWeave
            || (ctx.IsRepeatBurstWindow && ctx.EmboldenLeftMs == 0 && ctx.EmboldenCdMs <= 8_000)
            || ctx.HoldDungeonBurst
            || ctx.Level < AccelerationLevel
            || ctx.Accel
            || RedMagePolicy.HasStatus(ctx.Frame, GrandImpactReadyStatus)
            || ctx.Dualcast
            || !ctx.ReadySelf(Acceleration))
        {
            return ResolverResult.NoDecision;
        }

        var hasReadyInstantForMovement = HasReadyInstantForMovement(in ctx);
        var nextGcdEntersMelee = IsNextGcdEnteringMelee(in ctx);
        var needProc = !RedMagePolicy.HasStatus(ctx.Frame, VerfireReadyStatus)
            && !RedMagePolicy.HasStatus(ctx.Frame, VerstoneReadyStatus);
        var safeBeforeDowntime = ctx.NextDowntimeInMs <= 0 || ctx.NextDowntimeInMs > 16_000;
        var aoe2 = ctx.CircleHits >= 2 && !ctx.InCombo && ctx.Swordplay == 0 && !nextGcdEntersMelee;
        var capSoon = WillCap(ctx.Frame, Acceleration, 2_500);
        var spareCharge = FrameQuery.Action(ctx.Frame, Acceleration.Key) is { CurrentCharges: >= 2 };
        var preDowntime = ctx.NextDowntimeInMs is > 5_500 and <= 10_000 && !ctx.InCombo && !nextGcdEntersMelee;

        if (!(ctx.Moving && hasReadyInstantForMovement)
            && ((ctx.Moving && !hasReadyInstantForMovement) || (safeBeforeDowntime && (ctx.InBurst || aoe2
                || (!ctx.Policy.CountdownPull && !ctx.Sustained && (capSoon || (spareCharge && needProc)))
                || (capSoon && !RedMagePolicy.ShortCooldownSoon(ctx.Frame, 12_000)))) || preDowntime))
        {
            return SelfAbility(Acceleration, allowIdle: ctx.Moving && !hasReadyInstantForMovement);
        }

        return ResolverResult.NoDecision;
    }

    // 6a. 交剑：爆发期/停手前倾泻，平时保留一层防溢出；原地释放不受移动禁用位移影响。
    private static ResolverResult EngagementRule(in RedMageContext ctx)
    {
        if (!CanEvaluateLateOgcd(in ctx))
            return ResolverResult.NoDecision;

        var canEngage = ctx.Policy.AutoEngage
            && ctx.Level >= EngagementLevel
            && ctx.ReadyOnTarget(Engagement)
            && RedMagePolicy.CanSpendCharge(ctx.Frame, Engagement, ctx.Policy.ReserveDisplace)
            && ctx.CanReach(Engagement, MeleeRange);

        return canEngage && (ctx.InBurst || ctx.DowntimeImminent || WillCap(ctx.Frame, Engagement, ChargeOvercapBufferMs))
            ? Strike(Engagement)
            : ResolverResult.NoDecision;
    }

    // 6b. 移转：移动中默认锁住带强制位移的后跳；开启且安全时在爆发期或防溢出窗口释放。
    private static ResolverResult DisplacementRule(in RedMageContext ctx)
    {
        if (!CanEvaluateLateOgcd(in ctx))
            return ResolverResult.NoDecision;

        var holdDisplacementWhileMoving = SettingQuery.ReadBoolOrDefault(
            ctx.ResolverContext, RedMageSettings.HoldDisplacementWhileMoving, ctx.Policy.HoldDisplacementWhileMoving);
        var blockMovementDisplacement = ctx.Moving && holdDisplacementWhileMoving;

        var safeBackdash = ctx.Frame.WorldHints.IsBackdashSafe != false
            && ctx.Frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement;

        return ctx.Policy.AutoDisplace
            && !blockMovementDisplacement
            && safeBackdash
            && ctx.ReadyOnTarget(Displacement)
            && RedMagePolicy.CanSpendCharge(ctx.Frame, Displacement, ctx.Policy.ReserveDisplace)
            && ctx.CanReach(Displacement, DisplacementRange)
            && (ctx.InBurst || ctx.DowntimeImminent || WillCap(ctx.Frame, Displacement, ChargeOvercapBufferMs))
            ? Strike(Displacement)
            : ResolverResult.NoDecision;
    }

    // 6c. 短兵相接：移动中默认锁住带强制位移的突进；开启且安全时在爆发期或防溢出窗口释放。
    private static ResolverResult CorpsACorpsRule(in RedMageContext ctx)
    {
        if (!CanEvaluateLateOgcd(in ctx))
            return ResolverResult.NoDecision;

        var holdDisplacementWhileMoving = SettingQuery.ReadBoolOrDefault(
            ctx.ResolverContext, RedMageSettings.HoldDisplacementWhileMoving, ctx.Policy.HoldDisplacementWhileMoving);
        var blockMovementDisplacement = ctx.Moving && holdDisplacementWhileMoving;

        var safeDash = ctx.Frame.WorldHints.IsDashSafe != false
            && ctx.Frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement;

        var canCorps = ctx.Policy.AutoCorps
            && !blockMovementDisplacement
            && safeDash
            && ctx.Level >= CorpsACorpsLevel
            && ctx.ReadyOnTarget(CorpsACorps)
            && RedMagePolicy.CanSpendCharge(ctx.Frame, CorpsACorps, ctx.Policy.ReserveCorps)
            && ctx.CanReach(CorpsACorps, SpellRange);

        return canCorps && (ctx.InBurst || ctx.DowntimeImminent || WillCap(ctx.Frame, CorpsACorps, ChargeOvercapBufferMs))
            ? Strike(CorpsACorps)
            : ResolverResult.NoDecision;
    }

    // 7. 即刻咏唱：移动救场或将 360p 激荡转化为 440p 赤暴雷/赤暴风（站定前瞻下一发确需读条才释放）。
    private static ResolverResult SwiftcastRule(in RedMageContext ctx)
    {
        if (!CanEvaluateLateOgcd(in ctx))
            return ResolverResult.NoDecision;

        if ((ctx.IsRepeatBurstWindow && (ctx.EmboldenLeftMs > 0 || ctx.EmboldenCdMs <= 8_000))
            || ctx.DyingDungeonTrash
            || ctx.Level < SwiftcastLevel
            || ctx.Dualcast
            || ctx.Accel
            || RedMagePolicy.HasStatus(ctx.Frame, GrandImpactReadyStatus)
            || ctx.ManaStacks >= ManaStacksCap
            || ctx.Combo != 0
            || ctx.Swift
            || !ctx.ReadySelf(Swiftcast))
        {
            return ResolverResult.NoDecision;
        }

        var hasReadyInstantForMovement = HasReadyInstantForMovement(in ctx);
        if (ctx.Moving && hasReadyInstantForMovement)
            return ResolverResult.NoDecision;

        var nextGcdNeedsCast = true;
        if (!ctx.Moving)
        {
            var nextGcd = ctx.Policy.PickGcd(
                ctx.Frame, ctx.AimedAt, ctx.CircleHitsInput, coneHits: null, forecast: true, context: ctx.ResolverContext);
            nextGcdNeedsCast = !IsForecastGcdInstant(ctx.Frame, in nextGcd);
        }

        if ((ctx.Moving && !hasReadyInstantForMovement)
            || (nextGcdNeedsCast && (ctx.InBurst || (!ctx.Policy.CountdownPull && !ctx.Sustained && ctx.Level < FlecheLevel && ctx.EmboldenCdMs > 40_000))))
        {
            return SelfAbility(Swiftcast, allowIdle: ctx.Moving && !hasReadyInstantForMovement);
        }

        return ResolverResult.NoDecision;
    }

    private static bool CanEvaluateLateOgcd(in RedMageContext ctx) =>
        !ctx.SecondBladeEmboldenHold && !ctx.HoldForPairedManafication && !ctx.HoldForImminentShortCd;

    private static bool IsReserveThirdBladeDoubleWeave(in RedMageContext ctx) =>
        ctx.IsRepeatBurstWindow && ctx.ThirdBlade && (ctx.EmboldenLeftMs > 0 || ctx.EmboldenCdMs == 0) && ctx.Swordplay == 0;

    private static bool IsNextGcdEnteringMelee(in RedMageContext ctx)
    {
        var entryMana = RedMagePolicy.MeleeEntryManaCost(ctx.Level);
        var holdMeleeForEmbolden = ctx.IsRepeatBurstWindow
            ? !ctx.Frame.BurstDisabled && ctx.EmboldenCdMs <= 40_000
                && ctx.EmboldenCdMs > RedMagePolicy.ThirdBladeWeaveLeadMs(ctx.Frame)
                && Math.Min(ctx.WhiteMana, ctx.BlackMana) < 100
            : !ctx.ManaficationRange && !ctx.Frame.BurstDisabled && !ctx.FightEnding && !ctx.DowntimeImminent
                && ctx.EmboldenLeftMs == 0 && ctx.RaidBuffLeftMs == 0 && ctx.EmboldenCdMs <= 15_000
                && Math.Min(ctx.WhiteMana, ctx.BlackMana) < 82 && Math.Max(ctx.WhiteMana, ctx.BlackMana) < 92;
        return Math.Min(ctx.WhiteMana, ctx.BlackMana) >= entryMana && !holdMeleeForEmbolden;
    }

    private static bool HasReadyInstantForMovement(in RedMageContext ctx)
    {
        var gcdLeadMs = Math.Max(0L, ctx.Frame.ExecutionWindow.GcdRemainingMs ?? 0L);
        var dualcastReadyForNextGcd = ctx.DualcastRemainingMs > gcdLeadMs;
        var swiftReadyForNextGcd = ctx.SwiftcastRemainingMs > gcdLeadMs;
        var accelReadyForNextGcd = ctx.AccelerationRemainingMs > gcdLeadMs;
        var grandImpactReadyForNextGcd = RedMagePolicy.Remaining(ctx.Frame, GrandImpactReadyStatus) > gcdLeadMs
            && ctx.Level >= GrandImpactLevel
            && ctx.ReadyOnTarget(GrandImpact, forecast: true);

        var bladeRange = ctx.ManaficationRange ? SpellRange : MeleeRange;
        var firstBlade = ctx.ManaficationRange ? RangedRiposte : EnchantedRiposte;
        var secondBladeAction = ctx.ManaficationRange ? RangedZwerchhau : EnchantedZwerchhau;
        var thirdBladeAction = ctx.ManaficationRange ? RangedRedoublement : EnchantedRedoublement;

        var canEnterMeleeNow = ctx.ShouldEnterMelee
            && ((ctx.OgcdAoeMelee && ctx.CanReach(EnchantedMoulinet, MoulinetRange)
                    && ctx.ReadyOnTarget(EnchantedMoulinet, forecast: true))
                || (ctx.CanReach(firstBlade, bladeRange)
                    && ctx.ReadyOnTarget(firstBlade, forecast: true)));

        return dualcastReadyForNextGcd
            || swiftReadyForNextGcd
            || accelReadyForNextGcd
            || grandImpactReadyForNextGcd
            || (ctx.Combo == Scorch.CanonicalId && ctx.Level >= ResolutionLevel && ctx.ReadyOnTarget(Resolution, forecast: true))
            || ((ctx.Combo == Verflare.CanonicalId || ctx.Combo == Verholy.CanonicalId)
                && ctx.Level >= ScorchLevel && ctx.ReadyOnTarget(Scorch, forecast: true))
            || (ctx.ManaStacks >= ManaStacksCap && ctx.Level >= VerflareLevel
                && (ctx.ReadyOnTarget(Verflare, forecast: true) || (ctx.Level >= VerholyLevel && ctx.ReadyOnTarget(Verholy, forecast: true))))
            || (ctx.Combo == EnchantedMoulinetDeux.CanonicalId
                && ctx.CanReach(EnchantedMoulinetTrois, MoulinetRange)
                && ctx.ReadyOnTarget(EnchantedMoulinetTrois, forecast: true))
            || (ctx.Combo == EnchantedMoulinet.CanonicalId
                && ctx.CanReach(EnchantedMoulinetDeux, MoulinetRange)
                && ctx.ReadyOnTarget(EnchantedMoulinetDeux, forecast: true))
            || ((ctx.Combo == EnchantedZwerchhau.CanonicalId || ctx.Combo == Zwerchhau.CanonicalId)
                && ctx.Level >= RedoublementLevel
                && ctx.CanReach(thirdBladeAction, bladeRange)
                && ctx.ReadyOnTarget(thirdBladeAction, forecast: true))
            || ((ctx.Combo == EnchantedRiposte.CanonicalId || ctx.Combo == Riposte.CanonicalId)
                && ctx.Level >= ZwerchhauLevel
                && ctx.CanReach(secondBladeAction, bladeRange)
                && ctx.ReadyOnTarget(secondBladeAction, forecast: true))
            || canEnterMeleeNow;
    }

    private static bool NeedsInstantWindow(ICombatFrame frame, byte level)
    {
        var window = frame.ExecutionWindow;
        var left = window.GcdRemainingMs ?? 0;
        var lockMs = Math.Max(600L, window.WeaveLockBudgetMs ?? 600);
        var weaveClose = lockMs + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        if (left < weaveClose || frame.Player.IsCasting == true)
            return false;

        var gcd = Math.Clamp(window.GcdDurationMs ?? 2500, 1500L, 2500L);
        var nextWeave = left + gcd + lockMs;

        static bool WouldDrift(ICombatFrame f, long l, long wClose, long nWeave, ActionCatalogEntry action) =>
            FrameQuery.Action(f, action.Key) is { IsUnlocked: true, CooldownRemainingMs: > 0 and var cd }
            && cd > l - wClose && nWeave - cd > 1_700;

        return (level >= FlecheLevel && WouldDrift(frame, left, weaveClose, nextWeave, Fleche))
            || (!frame.AoeDisabled && level >= ContreSixteLevel && WouldDrift(frame, left, weaveClose, nextWeave, ContreSixte));
    }

    private static bool IsForecastGcdInstant(ICombatFrame frame, in ResolverResult nextGcd)
    {
        if (nextGcd.Outcome != ResolverOutcome.Execute)
            return true;

        var key = nextGcd.Intent.ActionKey;
        if (FrameQuery.Action(frame, key)?.CastTimeMs is { } castMs)
            return castMs <= 0;

        return key == GrandImpact.Key
            || key == EnchantedRiposte.Key || key == RangedRiposte.Key || key == Riposte.Key
            || key == EnchantedZwerchhau.Key || key == RangedZwerchhau.Key || key == Zwerchhau.Key
            || key == EnchantedRedoublement.Key || key == RangedRedoublement.Key || key == Redoublement.Key
            || key == EnchantedMoulinet.Key || key == EnchantedMoulinetDeux.Key || key == EnchantedMoulinetTrois.Key || key == Moulinet.Key
            || key == Verflare.Key || key == Verholy.Key || key == Scorch.Key || key == Resolution.Key
            || key == EnchantedReprise.Key || key == Reprise.Key;
    }

    private static bool WillCap(ICombatFrame frame, ActionCatalogEntry action, long withinMs) =>
        FrameQuery.Action(frame, action.Key) is
        {
            CurrentCharges: { } current,
            MaximumCharges: { } maximum,
            NextChargeRemainingMs: var nextMs
        }
        && (current >= maximum || (current == maximum - 1 && nextMs <= withinMs));

    private static ResolverResult SelfAbility(ActionCatalogEntry action, bool allowIdle = false) =>
        ResolverResult.Execute(IntentBuild.Ogcd(action.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = allowIdle });

    private static ResolverResult Strike(ActionCatalogEntry action) => IntentBuild.Ogcd(action.Key);
}
