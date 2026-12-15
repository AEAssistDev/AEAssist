using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.RedMage.RedMageActions;
using static AEAssist4.Jobs.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>赤魔法师 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class RedMageGcdRules
{
    private const long UrgentProcMs = 4_500;

    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    public static readonly PriorityRule<RedMageContext>[] Rules =
    [
        new("rdm.gcd.precombat", Precombat),
        new("rdm.gcd.finisher", Finisher),
        new("rdm.gcd.melee-combo", MeleeCombo),
        new("rdm.gcd.countdown-grand-impact", CountdownGrandImpact),
        new("rdm.gcd.urgent-grand-impact", UrgentGrandImpact),
        new("rdm.gcd.dualcast", Dualcast),
        new("rdm.gcd.melee-entry", MeleeEntry),
        new("rdm.gcd.grand-impact", GrandImpactRule),
        new("rdm.gcd.enchanted-reprise", EnchantedRepriseRule),
        new("rdm.gcd.aoe-starter", AoeStarter),
        new("rdm.gcd.proc-starter", ProcStarter),
        new("rdm.gcd.jolt-starter", JoltStarter),
        new("rdm.gcd.riposte-fallback", RiposteFallback),
    ];

    /// <summary>按优先级链评估赤魔法师 GCD 动作，并输出命中的稳定规则标识。</summary>
    public static ResolverResult Evaluate(in RedMageContext ctx, out string? matchedRuleId)
    {
        if ((!ctx.Forecast && !ctx.Frame.ExecutionWindow.CanSubmitGcd) || ctx.HoldForDualcastPending)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<RedMageContext>(Rules, in ctx, out matchedRuleId);
    }

    // 0. 脱战且非主动攻击：按目标进战状态执行开怪前衔接 GCD。
    private static ResolverResult Precombat(in RedMageContext ctx)
    {
        if (!ctx.IsPrecombatGcd)
            return ResolverResult.NoDecision;

        var frame = ctx.Frame;
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown || ctx.Target.InCombat != true)
            return ResolverResult.NoDecision;

        var level = ctx.Level;
        var gauge = ctx.Gauge;
        var native = ctx.NativeTarget;

        if (ctx.GrandImpactLeftMs > 0 && level >= GrandImpactLevel && RedMagePolicy.Ready(frame, GrandImpact, native))
            return Hit(GrandImpact);

        if (ctx.Dualcast || ctx.Swift || ctx.Accel)
        {
            if (ctx.AoeSpell || (ctx.AoeCleave2 && ctx.Accel && !ctx.Dualcast))
            {
                if (level >= ImpactLevel && RedMagePolicy.Ready(frame, Impact, native))
                    return Hit(Impact);
                if (level >= ScatterLevel && RedMagePolicy.Ready(frame, Scatter, native))
                    return Hit(Scatter);
            }

            if (RedMagePolicy.PickDualcastSpell(
                    frame, level, gauge.WhiteMana, gauge.BlackMana,
                    ctx.VerfireLeftMs, ctx.VerstoneLeftMs, native, forecast: false) is { } instantSpell)
                return Hit(instantSpell);
        }

        if (ctx.CannotHardcast)
            return ResolverResult.NoDecision;

        if (ctx.AoeSpell && RedMagePolicy.PickAoeStarter(
                frame, level, gauge.WhiteMana, gauge.BlackMana, native, forecast: false) is { } aoeStarter)
            return Hit(aoeStarter);

        if (RedMagePolicy.PickSingleProc(
                frame, level, gauge.WhiteMana, gauge.BlackMana,
                ctx.VerfireLeftMs, ctx.VerstoneLeftMs, native, forecast: false) is { } procSpell)
            return Hit(procSpell);

        return RedMagePolicy.PickJolt(frame, level, native, forecast: false) is { } jolt
            ? Hit(jolt)
            : ResolverResult.NoDecision;
    }

    // 1. 决断 / 焦热 / 赤核爆 / 赤神圣收尾连击优先完成（含禁用 AoE 保护与低蓝等跳保护）。
    private static ResolverResult Finisher(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd)
            return ResolverResult.NoDecision;

        var level = ctx.Level;
        if (ctx.Combo == Scorch.CanonicalId && level >= ResolutionLevel)
        {
            if (ctx.CanUse(Resolution))
                return Hit(Resolution);
            if (ctx.GrandImpactLeftMs is > 0 and <= 2_500 && level >= GrandImpactLevel && ctx.CanUse(GrandImpact))
                return Hit(GrandImpact);
            if (ctx.Mp < 400)
                return ResolverResult.NoDecision;
        }

        if ((ctx.Combo == Verflare.CanonicalId || ctx.Combo == Verholy.CanonicalId) && level >= ScorchLevel)
        {
            if (ctx.CanUse(Scorch))
                return Hit(Scorch);
            if (ctx.GrandImpactLeftMs is > 0 and <= 2_500 && level >= GrandImpactLevel && ctx.CanUse(GrandImpact))
                return Hit(GrandImpact);
            if (ctx.Mp < 400)
                return ResolverResult.NoDecision;
        }

        if (ctx.ManaStacks >= ManaStacksCap && level >= VerflareLevel)
        {
            if (RedMagePolicy.PickFinisher(
                    ctx.Frame, level, ctx.WhiteMana, ctx.BlackMana,
                    ctx.VerfireLeftMs, ctx.VerstoneLeftMs, ctx.NativeTarget, ctx.Forecast) is { } finisher)
                return Hit(finisher);
        }

        return ResolverResult.NoDecision;
    }

    // 2. 已开启的魔法剑技连击优先打完（含魔元化远程段与魔划圆斩三段）。
    private static ResolverResult MeleeCombo(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp)
            return ResolverResult.NoDecision;

        var bladeRange = ctx.ManaficationRange ? SpellRange : MeleeRange;
        var second = ctx.ManaficationRange ? RangedZwerchhau : EnchantedZwerchhau;
        var third = ctx.ManaficationRange ? RangedRedoublement : EnchantedRedoublement;

        if (ctx.Combo == EnchantedMoulinetDeux.CanonicalId
            && ctx.CanReach(EnchantedMoulinetTrois, MoulinetRange)
            && ctx.CanUse(EnchantedMoulinetTrois))
            return Hit(EnchantedMoulinetTrois);

        if (ctx.Combo == EnchantedMoulinet.CanonicalId
            && ctx.CanReach(EnchantedMoulinetDeux, MoulinetRange)
            && ctx.CanUse(EnchantedMoulinetDeux))
            return Hit(EnchantedMoulinetDeux);

        if ((ctx.Combo == EnchantedZwerchhau.CanonicalId || ctx.Combo == Zwerchhau.CanonicalId)
            && ctx.Level >= RedoublementLevel
            && ctx.CanReach(third, bladeRange)
            && ctx.CanUse(third))
            return Hit(third);

        if ((ctx.Combo == EnchantedRiposte.CanonicalId || ctx.Combo == Riposte.CanonicalId)
            && ctx.Level >= ZwerchhauLevel
            && ctx.CanReach(second, bladeRange)
            && ctx.CanUse(second))
            return Hit(second);

        return ResolverResult.NoDecision;
    }

    // 2.5. 自定义起手前 10 秒内优先消耗非连咏状态下的显贵冲击。
    private static ResolverResult CountdownGrandImpact(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp)
            return ResolverResult.NoDecision;

        return ctx.Policy.CountdownPull && ctx.NowMs < 10_000 && !ctx.Dualcast && IsGrandImpactReady(in ctx)
            ? Hit(GrandImpact)
            : ResolverResult.NoDecision;
    }

    // 3. 临期显贵冲击或短冷却能力技待织入时优先使用瞬发显贵冲击打开插槽。
    private static ResolverResult UrgentGrandImpact(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp || !IsGrandImpactReady(in ctx))
            return ResolverResult.NoDecision;

        var shortCdWaiting = !ctx.Dualcast && !ctx.Swift && !ctx.Accel
            && RedMagePolicy.ShortCooldownSoonOrReady(ctx.Frame, 2_200);
        return ctx.GrandImpactLeftMs <= UrgentProcMs || shortCdWaiting
            ? Hit(GrandImpact)
            : ResolverResult.NoDecision;
    }

    // 4. 消耗连续咏唱 / 促进 / 即刻咏唱打出瞬发高威长读条魔法（双决断爆发期内魔法剑连击优先于促进消费）。
    private static ResolverResult Dualcast(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp)
            return ResolverResult.NoDecision;

        var spendAccelNow = ctx.Accel && !(ctx.EmboldenLeftMs > 0 && ctx.Swordplay > 0);
        if (!ctx.Dualcast && !ctx.Swift && !spendAccelNow)
            return ResolverResult.NoDecision;

        if (ctx.AoeSpell || (ctx.AoeCleave2 && ctx.Accel && !ctx.Dualcast))
        {
            if (ctx.Level >= ImpactLevel && ctx.CanUse(Impact))
                return Hit(Impact);
            if (ctx.Level >= ScatterLevel && ctx.CanUse(Scatter))
                return Hit(Scatter);
        }

        return RedMagePolicy.PickDualcastSpell(
                ctx.Frame, ctx.Level, ctx.WhiteMana, ctx.BlackMana,
                ctx.VerfireLeftMs, ctx.VerstoneLeftMs, ctx.NativeTarget, ctx.Forecast) is { } longSpell
            ? Hit(longSpell)
            : ResolverResult.NoDecision;
    }

    // 5. 进近战魔法剑连击（魔法剑术充能 / 爆发期 / 终战停手 / 防止魔元溢出）。
    private static ResolverResult MeleeEntry(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp || !ctx.ShouldEnterMelee)
            return ResolverResult.NoDecision;

        if (IsGrandImpactReady(in ctx)
            && ((ctx.CircleHits >= 2 && ctx.GrandImpactLeftMs <= 13_500)
                || (ctx.EmboldenLeftMs == 0 && ctx.Swordplay == 0 && ctx.GrandImpactLeftMs <= 10_000)
                || ctx.Policy.NoTargetBeforeProcExpires(ctx.NowMs, ctx.GrandImpactLeftMs, ctx.Frame.ExecutionWindow.GcdRemainingMs ?? 0)))
        {
            return Hit(GrandImpact);
        }

        if (ctx.AoeMelee && ctx.CanReach(EnchantedMoulinet, MoulinetRange) && ctx.CanUse(EnchantedMoulinet))
            return Hit(EnchantedMoulinet);

        var first = ctx.ManaficationRange ? RangedRiposte : EnchantedRiposte;
        var bladeRange = ctx.ManaficationRange ? SpellRange : MeleeRange;
        return ctx.CanReach(first, bladeRange) && ctx.CanUse(first)
            ? Hit(first)
            : ResolverResult.NoDecision;
    }

    // 6. 显贵冲击（600p 瞬发，不消耗连续咏唱且提供双插能力技窗口）。
    private static ResolverResult GrandImpactRule(in RedMageContext ctx) =>
        !ctx.IsPrecombatGcd && !ctx.HoldFinisherForMp && IsGrandImpactReady(in ctx)
            ? Hit(GrandImpact)
            : ResolverResult.NoDecision;

    // 7. 移动、禁读条或终战最后时刻用魔续斩兜底，避免断 GCD。
    private static ResolverResult EnchantedRepriseRule(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp)
            return ResolverResult.NoDecision;

        return ctx.CanUse(EnchantedReprise)
            && ctx.WhiteMana >= RepriseManaCost
            && ctx.BlackMana >= RepriseManaCost
            && (ctx.CannotHardcast || (ctx.FightEnding && ctx.FightRemainingMs <= 2_600))
            ? Hit(EnchantedReprise)
            : ResolverResult.NoDecision;
    }

    // 8a. 群体读条起步：赤震雷 / 赤烈风。
    private static ResolverResult AoeStarter(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp || ctx.CannotHardcast || !ctx.AoeSpell)
            return ResolverResult.NoDecision;

        return RedMagePolicy.PickAoeStarter(
                ctx.Frame, ctx.Level, ctx.WhiteMana, ctx.BlackMana, ctx.NativeTarget, ctx.Forecast) is { } aoeStarter
            ? Hit(aoeStarter)
            : ResolverResult.NoDecision;
    }

    // 8b. 单体触发消耗：平衡消耗赤火炎 / 赤飞石。
    private static ResolverResult ProcStarter(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp || ctx.CannotHardcast)
            return ResolverResult.NoDecision;

        return RedMagePolicy.PickSingleProc(
                ctx.Frame, ctx.Level, ctx.WhiteMana, ctx.BlackMana,
                ctx.VerfireLeftMs, ctx.VerstoneLeftMs, ctx.NativeTarget, ctx.Forecast) is { } procSpell
            ? Hit(procSpell)
            : ResolverResult.NoDecision;
    }

    // 8c. 常规短读条填充：激荡 / 震荡 / 摇荡。
    private static ResolverResult JoltStarter(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp || ctx.CannotHardcast)
            return ResolverResult.NoDecision;

        return RedMagePolicy.PickJolt(ctx.Frame, ctx.Level, ctx.NativeTarget, ctx.Forecast) is { } joltSpell
            ? Hit(joltSpell)
            : ResolverResult.NoDecision;
    }

    // 8d. 极低等级或兜底回退回刺。
    private static ResolverResult RiposteFallback(in RedMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HoldFinisherForMp || ctx.CannotHardcast)
            return ResolverResult.NoDecision;

        return ctx.CanReach(Riposte, MeleeRange) && ctx.CanUse(Riposte)
            ? Hit(Riposte)
            : ResolverResult.NoDecision;
    }

    private static bool IsGrandImpactReady(in RedMageContext ctx) =>
        ctx.GrandImpactLeftMs > 0 && ctx.Level >= GrandImpactLevel && ctx.CanUse(GrandImpact);

    private static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
}
