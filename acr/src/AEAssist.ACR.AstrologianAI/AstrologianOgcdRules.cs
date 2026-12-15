using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>占星术士 oGCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class AstrologianOgcdRules
{
    public static readonly PriorityRule<AstrologianContext>[] Rules =
    [
        new("ast.ogcd.channel-hold", ChannelHold),
        new("ast.ogcd.heal", HealOgcd),
        new("ast.ogcd.damage", DamageOgcd),
    ];

    public static ResolverResult Evaluate(in AstrologianContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<AstrologianContext>(Rules, in ctx, out matchedRuleId);

    private static ResolverResult ChannelHold(in AstrologianContext ctx) =>
        ChannelGuard.HoldIfChanneling(ctx.Frame, ChannelGuard.AstrologianCollectiveUnconsciousStatus)
        ?? ResolverResult.NoDecision;

    private static ResolverResult HealOgcd(in AstrologianContext ctx) =>
        AstrologianHealing.Ogcd(ctx.Frame, ctx.Allies, ctx.Heal, ctx.Star, ctx.Timeline, ctx.TimelineNowMs, ctx.HoldDungeonBurst)
        ?? ResolverResult.NoDecision;

    private static ResolverResult DamageOgcd(in AstrologianContext ctx)
    {
        var result = AstrologianDamage.Ogcd(
            ctx.Frame,
            ctx.Star,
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
}
