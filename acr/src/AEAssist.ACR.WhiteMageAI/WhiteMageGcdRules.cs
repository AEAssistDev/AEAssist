using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>白魔法师 GCD 顶层优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class WhiteMageGcdRules
{
    private const string PlenaryHealRuleId = "whm.gcd.plenary-heal";

    public static readonly PriorityRule<WhiteMageContext>[] Rules =
    [
        new("whm.gcd.heal-emergency", HealEmergency),
        new("whm.gcd.esuna", Cleanse),
        new("whm.gcd.heal", HealNormal),
        new("whm.gcd.damage", DamageGcd),
        new("whm.gcd.idle-heal", IdleHealOgcd),
        new("whm.gcd.idle-damage", IdleDamageOgcd),
    ];

    public static ResolverResult Evaluate(in WhiteMageContext ctx, out string? matchedRuleId)
    {
        // 全大赦期间优先把群疗落在伤害之后，保留濒死目标和死而不僵队友的急救优先级。
        if (ctx.Heal
            && ctx.Allies.WalkingDead is null
            && ctx.Allies.LowestWithoutLivingDead is not { Hp: <= WhiteMageHealing.CriticalHp }
            && ctx.Policy.Healing.StackPlenary.GroupHeal(ctx.Frame, ctx.Allies) is { Outcome: not ResolverOutcome.NoDecision } groupHeal)
        {
            matchedRuleId = PlenaryHealRuleId;
            return groupHeal;
        }

        if (ctx.Frame.ExecutionWindow.CanSubmitOgcd
            && ctx.Policy.Healing.Ogcd(ctx.Frame, ctx.Allies, ctx.Heal, ctx.DelayCaress, ctx.Timeline, ctx.TimelineNowMs) is not null)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<WhiteMageContext>(Rules, in ctx, out matchedRuleId);
    }

    private static ResolverResult HealEmergency(in WhiteMageContext ctx) =>
        ctx.Heal
            ? WhiteMageHealing.Gcd(ctx.Frame, ctx.Allies, ctx.Lilies, emergencyOnly: true, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult Cleanse(in WhiteMageContext ctx) =>
        ctx.Esuna
            ? WhiteMageCleanse.Select(ctx.Frame, ctx.Allies) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult HealNormal(in WhiteMageContext ctx) =>
        ctx.Heal
            ? WhiteMageHealing.Gcd(ctx.Frame, ctx.Allies, ctx.Lilies, emergencyOnly: false, ctx.Timeline, ctx.TimelineNowMs) ?? ResolverResult.NoDecision
            : ResolverResult.NoDecision;

    private static ResolverResult DamageGcd(in WhiteMageContext ctx)
    {
        var result = WhiteMageDamage.Gcd(
            ctx.Frame,
            ctx.Level,
            ctx.Lilies,
            ctx.Timeline,
            ctx.TimelineNowMs,
            ctx.AllowLilyForDamage,
            ctx.DungeonSaveBurst,
            out var subRuleId);
        if (result.Outcome != ResolverOutcome.NoDecision)
        {
            ctx.SetSubRuleId(subRuleId);
            return result;
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult IdleHealOgcd(in WhiteMageContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        return ctx.Policy.Healing.Ogcd(ctx.Frame, ctx.Allies, ctx.Heal, ctx.DelayCaress, ctx.Timeline, ctx.TimelineNowMs) is { Outcome: ResolverOutcome.Execute } idleHeal
            ? ResolverResult.Execute(idleHeal.Intent with { AllowIdleOgcd = true })
            : ResolverResult.NoDecision;
    }

    private static ResolverResult IdleDamageOgcd(in WhiteMageContext ctx)
    {
        if (ctx.Frame.ExecutionWindow is not { CanSubmitIdleOgcd: true, CanSubmitOgcd: false })
            return ResolverResult.NoDecision;

        if (WhiteMageDamage.Ogcd(ctx.Frame, ctx.Level, ctx.Timeline, ctx.TimelineNowMs, ctx.DungeonSaveBurst, out var subRuleId) is { Outcome: ResolverOutcome.Execute } idleDamage)
        {
            ctx.SetSubRuleId(subRuleId);
            return ResolverResult.Execute(idleDamage.Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }
}
