using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.SageAI;

/// <summary>贤者 oGCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class SageOgcdRules
{
    public static readonly PriorityRule<SageContext>[] Rules =
    [
        new("sge.ogcd.heal", HealOgcd),
        new("sge.ogcd.damage", DamageOgcd),
    ];

    public static ResolverResult Evaluate(in SageContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<SageContext>(Rules, in ctx, out matchedRuleId);

    private static ResolverResult HealOgcd(in SageContext ctx) =>
        SageHealing.Ogcd(ctx.Frame, ctx.Level, ctx.Allies, ctx.Gauge, ctx.Heal, ctx.AutoKardia, urgentOnly: false, ctx.Timeline, ctx.TimelineNowMs, ctx.DungeonSaveBurst)
        ?? ResolverResult.NoDecision;

    private static ResolverResult DamageOgcd(in SageContext ctx)
    {
        var result = SageDamage.Ogcd(
            ctx.Frame,
            ctx.Level,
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
}
