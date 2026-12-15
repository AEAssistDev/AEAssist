using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>占星术士 GCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class AstrologianGcdRules
{
    private const string ChannelHoldRuleId = "ast.gcd.channel-hold";

    public static readonly PriorityRule<AstrologianContext>[] Rules =
    [
        new("ast.gcd.heal-emergency", HealEmergency),
        new("ast.gcd.esuna", Cleanse),
        new("ast.gcd.heal", HealNormal),
        new("ast.gcd.damage", DamageGcd),
        new("ast.gcd.idle-heal", IdleHealOgcd),
        new("ast.gcd.idle-damage", IdleDamageOgcd),
    ];

    public static ResolverResult Evaluate(in AstrologianContext ctx, out string? matchedRuleId)
    {
        if (ChannelGuard.HoldIfChanneling(ctx.Frame, ChannelGuard.AstrologianCollectiveUnconsciousStatus) is { } channelHold)
        {
            matchedRuleId = ChannelHoldRuleId;
            return channelHold;
        }

        if (ctx.Frame.ExecutionWindow.CanSubmitOgcd
            && AstrologianHealing.Ogcd(ctx.Frame, ctx.Allies, ctx.Heal, ctx.Star, ctx.Timeline, ctx.TimelineNowMs, ctx.HoldDungeonBurst) is not null)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<AstrologianContext>(Rules, in ctx, out matchedRuleId);
    }

    private static ResolverResult HealEmergency(in AstrologianContext ctx) =>
        ctx.Heal
            ? AstrologianHealing.Gcd(ctx.Frame, ctx.Allies, emergencyOnly: true, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult Cleanse(in AstrologianContext ctx) =>
        ctx.Esuna
            ? AstrologianCleanse.Select(ctx.Frame, ctx.Allies) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult HealNormal(in AstrologianContext ctx) =>
        ctx.Heal
            ? AstrologianHealing.Gcd(ctx.Frame, ctx.Allies, emergencyOnly: false, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult DamageGcd(in AstrologianContext ctx)
    {
        var result = AstrologianDamage.Gcd(
            ctx.Frame,
            ctx.Level,
            ctx.Timeline,
            ctx.TimelineNowMs,
            ctx.SaveDungeonBurst,
            out var subRuleId);
        if (result.Outcome != ResolverOutcome.NoDecision)
        {
            ctx.SetSubRuleId(subRuleId);
            return result;
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult IdleHealOgcd(in AstrologianContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        return AstrologianHealing.Ogcd(ctx.Frame, ctx.Allies, ctx.Heal, ctx.Star, ctx.Timeline, ctx.TimelineNowMs, ctx.HoldDungeonBurst) is { Outcome: ResolverOutcome.Execute } idleHeal
            ? ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true })
            : ResolverResult.NoDecision;
    }

    private static ResolverResult IdleDamageOgcd(in AstrologianContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        if (AstrologianDamage.Ogcd(ctx.Frame, ctx.Star, ctx.Level, ctx.Timeline, ctx.TimelineNowMs, ctx.SaveDungeonBurst, out var subRuleId) is { Outcome: ResolverOutcome.Execute } idleDamage)
        {
            ctx.SetSubRuleId(subRuleId);
            return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }
}
