using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者 GCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class SageGcdRules
{
    public static readonly PriorityRule<SageContext>[] Rules =
    [
        new("sge.gcd.heal-emergency", HealEmergency),
        new("sge.gcd.esuna", Cleanse),
        new("sge.gcd.heal", HealNormal),
        new("sge.gcd.damage", DamageGcd),
        new("sge.gcd.idle-heal", IdleHealOgcd),
        new("sge.gcd.idle-damage", IdleDamageOgcd),
    ];

    public static ResolverResult Evaluate(in SageContext ctx, out string? matchedRuleId)
    {
        if (ctx.Frame.ExecutionWindow.CanSubmitOgcd
            && SageHealing.Ogcd(ctx.Frame, ctx.Level, ctx.Allies, ctx.Gauge, ctx.Heal, ctx.AutoKardia, urgentOnly: true, ctx.Timeline, ctx.TimelineNowMs, ctx.DungeonSaveBurst) is not null)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<SageContext>(Rules, in ctx, out matchedRuleId);
    }

    private static ResolverResult HealEmergency(in SageContext ctx) =>
        ctx.Heal
            ? SageHealing.Gcd(ctx.Frame, ctx.Level, ctx.Allies, ctx.Gauge, emergencyOnly: true, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult Cleanse(in SageContext ctx) =>
        ctx.Esuna
            ? SageCleanse.Select(ctx.Frame, ctx.Allies) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult HealNormal(in SageContext ctx) =>
        ctx.Heal
            ? SageHealing.Gcd(ctx.Frame, ctx.Level, ctx.Allies, ctx.Gauge, emergencyOnly: false, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult DamageGcd(in SageContext ctx)
    {
        var result = SageDamage.Gcd(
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

    private static ResolverResult IdleHealOgcd(in SageContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        return SageHealing.Ogcd(ctx.Frame, ctx.Level, ctx.Allies, ctx.Gauge, ctx.Heal, ctx.AutoKardia, urgentOnly: false, ctx.Timeline, ctx.TimelineNowMs, ctx.DungeonSaveBurst) is { Outcome: ResolverOutcome.Execute } idleHeal
            ? ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true })
            : ResolverResult.NoDecision;
    }

    private static ResolverResult IdleDamageOgcd(in SageContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        if (SageDamage.Ogcd(ctx.Frame, ctx.Level, ctx.Timeline, ctx.TimelineNowMs, ctx.DungeonSaveBurst, out var subRuleId) is { Outcome: ResolverOutcome.Execute } idleDamage)
        {
            ctx.SetSubRuleId(subRuleId);
            return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }
}
