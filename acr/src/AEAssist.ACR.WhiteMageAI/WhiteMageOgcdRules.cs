using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>白魔法师 oGCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class WhiteMageOgcdRules
{
    public static readonly PriorityRule<WhiteMageContext>[] Rules =
    [
        new("whm.ogcd.heal", HealOgcd),
        new("whm.ogcd.damage", DamageOgcd),
    ];

    public static ResolverResult Evaluate(in WhiteMageContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<WhiteMageContext>(Rules, in ctx, out matchedRuleId);

    private static ResolverResult HealOgcd(in WhiteMageContext ctx) =>
        ctx.Policy.Healing.Ogcd(ctx.Frame, ctx.Allies, ctx.Heal, ctx.DelayCaress, ctx.Timeline, ctx.TimelineNowMs)
        ?? ResolverResult.NoDecision;

    private static ResolverResult DamageOgcd(in WhiteMageContext ctx)
    {
        var result = WhiteMageDamage.Ogcd(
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
