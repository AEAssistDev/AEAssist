using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.ScholarAI.ScholarPolicy;
using static AEAssist4.Jobs.Scholar.ScholarActions;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者 GCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class ScholarGcdRules
{
    public static readonly PriorityRule<ScholarContext>[] Rules =
    [
        new("sch.gcd.urgent-idle-heal", UrgentIdleHeal),
        new("sch.gcd.heal-emergency", HealEmergency),
        new("sch.gcd.esuna", Cleanse),
        new("sch.gcd.summon-eos", SummonEosRule),
        new("sch.gcd.heal", HealNormal),
        new("sch.gcd.damage", DamageGcd),
        new("sch.gcd.idle-heal", IdleHealOgcd),
        new("sch.gcd.idle-damage", IdleDamageOgcd),
    ];

    public static ResolverResult Evaluate(in ScholarContext ctx, out string? matchedRuleId)
    {
        if (ctx.Frame.ExecutionWindow.CanSubmitOgcd
            && ScholarHealing.Ogcd(ctx.Frame, ctx.Allies, ctx.Gauge, ctx.Heal, ctx.Timeline, ctx.TimelineNowMs, ctx.Motion) is not null)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<ScholarContext>(Rules, in ctx, out matchedRuleId);
    }

    private static ResolverResult UrgentIdleHeal(in ScholarContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false }
            || !ctx.Heal
            || (ctx.Allies.LowestWithoutLivingDead is not { Hp: <= 35 } && ctx.Allies.WalkingDead is null))
        {
            return ResolverResult.NoDecision;
        }

        return ScholarHealing.Ogcd(ctx.Frame, ctx.Allies, ctx.Gauge, ctx.Heal, ctx.Timeline, ctx.TimelineNowMs, ctx.Motion) is { Outcome: ResolverOutcome.Execute } urgentIdleHeal
            ? ResolverResult.Execute(urgentIdleHeal.Intent with { AllowIdleOgcd = true })
            : ResolverResult.NoDecision;
    }

    private static ResolverResult HealEmergency(in ScholarContext ctx) =>
        ctx.Heal
            ? ScholarHealing.Gcd(ctx.Frame, ctx.Allies, ctx.Gauge, emergencyOnly: true, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult Cleanse(in ScholarContext ctx) =>
        ctx.Esuna
            ? ScholarCleanse.Select(ctx.Frame, ctx.Allies) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult SummonEosRule(in ScholarContext ctx) =>
        ctx.AutoFairy && IsFairyMissing(ctx.Frame, ctx.Level, ctx.Gauge) && CanCast(ctx.Frame, SummonEos)
            ? IntentBuild.Gcd(SummonEos.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult HealNormal(in ScholarContext ctx) =>
        ctx.Heal
            ? ScholarHealing.Gcd(ctx.Frame, ctx.Allies, ctx.Gauge, emergencyOnly: false, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult DamageGcd(in ScholarContext ctx)
    {
        var result = ScholarDamage.Gcd(
            ctx.Frame,
            ctx.Level,
            ctx.Gauge,
            ctx.Timeline,
            ctx.TimelineNowMs,
            ctx.DungeonSaveBurst,
            out var subRuleId);
        if (result.Outcome != ResolverOutcome.NoDecision)
        {
            ctx.SetSubRuleId(subRuleId);
            return result;
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult IdleHealOgcd(in ScholarContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        return ScholarHealing.Ogcd(ctx.Frame, ctx.Allies, ctx.Gauge, ctx.Heal, ctx.Timeline, ctx.TimelineNowMs, ctx.Motion) is { Outcome: ResolverOutcome.Execute } idleHeal
            ? ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true })
            : ResolverResult.NoDecision;
    }

    private static ResolverResult IdleDamageOgcd(in ScholarContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        if (ScholarDamage.Ogcd(ctx.Frame, ctx.Level, ctx.Gauge, ctx.Allies, ctx.Heal, ctx.Timeline, ctx.TimelineNowMs, ctx.DungeonSaveBurst, out var subRuleId) is { Outcome: ResolverOutcome.Execute } idleDamage)
        {
            ctx.SetSubRuleId(subRuleId);
            return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }
}
