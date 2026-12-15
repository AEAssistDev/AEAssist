using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者 oGCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class ScholarOgcdRules
{
    public static readonly PriorityRule<ScholarContext>[] Rules =
    [
        new("sch.ogcd.heal", HealOgcd),
        new("sch.ogcd.damage", DamageOgcd),
    ];

    public static ResolverResult Evaluate(in ScholarContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<ScholarContext>(Rules, in ctx, out matchedRuleId);

    private static ResolverResult HealOgcd(in ScholarContext ctx) =>
        ScholarHealing.Ogcd(ctx.Frame, ctx.Allies, ctx.Gauge, ctx.Heal, ctx.Timeline, ctx.TimelineNowMs, ctx.Motion)
        ?? ResolverResult.NoDecision;

    private static ResolverResult DamageOgcd(in ScholarContext ctx)
    {
        var result = ScholarDamage.Ogcd(
            ctx.Frame,
            ctx.Level,
            ctx.Gauge,
            ctx.Allies,
            ctx.Heal,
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
