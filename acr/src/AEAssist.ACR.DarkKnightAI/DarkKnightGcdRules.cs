using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.DarkKnightAI.DarkKnightPolicy;
using static AEAssist4.Jobs.DarkKnight.DarkKnightActions;
using static AEAssist4.Jobs.DarkKnight.DarkKnightJobFacts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>暗黑骑士 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class DarkKnightGcdRules
{
    private const long UnmendLeadMs = 500;

    private static readonly PriorityRule<DarkKnightGcdContext>[] Rules =
    [
        new("drk.gcd.countdown-pull", GcdCountdownPull),
        new("drk.gcd.disesteem-urgent", GcdDisesteemUrgent),
        new("drk.gcd.delirium-urgent", GcdDeliriumUrgent),
        new("drk.gcd.disesteem-dump", GcdDisesteemDump),
        new("drk.gcd.delirium-combo", GcdDeliriumCombo),
        new("drk.gcd.disesteem", GcdDisesteem),
        new("drk.gcd.delirium-legacy", GcdDeliriumLegacy),
        new("drk.gcd.blood-spender", GcdBloodSpender),
        new("drk.gcd.combo", GcdCombo),
        new("drk.gcd.ranged-fallback", GcdRangedFallback),
    ];

    /// <summary>按优先级链评估暗黑骑士 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in DarkKnightGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult GcdCountdownPull(in DarkKnightGcdContext ctx)
    {
        if (ctx.Frame.ExecutionWindow.PrePullOpenMs is not (> 0 and { } countdown))
            return ResolverResult.NoDecision;

        return countdown <= UnmendLeadMs
            && ctx.Target is ({ IsBoss: true } or { IsDummy: true })
            && SettingQuery.ReadBoolOrDefault(ctx.Context, DarkKnightSettings.CountdownPull, false)
            && ReadyOnTarget(ctx.Frame, Unmend, ctx.Target, ctx.WithinRangedReach)
            ? IntentBuild.Gcd(Unmend.Key, ctx.Hostile, prePull: true)
            : ResolverResult.StopLane;
    }

    private static ResolverResult GcdDisesteemUrgent(in DarkKnightGcdContext ctx) =>
        ctx.DisesteemReady && ctx.ScornRemainingMs <= ctx.GcdMs + ProcMarginMs
            ? IntentBuild.Gcd(Disesteem.Key, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult GcdDeliriumUrgent(in DarkKnightGcdContext ctx) =>
        ctx.DeliriumNewStacks > 0
        && ctx.Delirium3Step is { } deliriumGcd
        && ctx.DeliriumNewRemainingMs <= ctx.DeliriumNewStacks * ctx.GcdMs + ProcMarginMs
            ? WeaponSkill(deliriumGcd, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult GcdDisesteemDump(in DarkKnightGcdContext ctx)
    {
        if (ctx.DisesteemReady && (ctx.DumpBeforeFightEnd
            || ctx.DowntimeSoon && ctx.ScornRemainingMs <= 18_000
            || ctx.Raid.RemainingMs > ProcMarginMs && ctx.Raid.RemainingMs <= 2 * ctx.GcdMs + ProcMarginMs))
        {
            return IntentBuild.Gcd(Disesteem.Key, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdDeliriumCombo(in DarkKnightGcdContext ctx) =>
        ctx.DeliriumNewStacks > 0 && ctx.Delirium3Step is { } activeDeliriumGcd
            ? WeaponSkill(activeDeliriumGcd, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult GcdDisesteem(in DarkKnightGcdContext ctx)
    {
        if (ctx.DisesteemReady && (ctx.Raid.RemainingMs > ProcMarginMs
            || ctx.Raid.ExpectedInMs is null
            || !ctx.Raid.CanCarry(ctx.ScornRemainingMs, ctx.GcdMs + ProcMarginMs)))
        {
            return IntentBuild.Gcd(Disesteem.Key, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdDeliriumLegacy(in DarkKnightGcdContext ctx) =>
        ctx.DeliriumOldStacks > 0 && ctx.BloodSpender is { } oldDeliriumSpend
            ? WeaponSkill(oldDeliriumSpend, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult GcdBloodSpender(in DarkKnightGcdContext ctx)
    {
        if (ctx.Blood >= BloodCost && ctx.DeliriumNewStacks == 0
            && ctx.BloodSpender is { } spender
            && (ctx.ComboBloodOverflow || ctx.BloodWeaponOverflow || ctx.RoomBeforeBurst || ctx.DumpBeforeFightEnd
                || (!ctx.HoldBurstForDyingTrash && ctx.Raid.RemainingMs > ProcMarginMs && (!ctx.ExpectedSoon || ctx.Raid.RemainingMs > 0))))
        {
            return WeaponSkill(spender, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdCombo(in DarkKnightGcdContext ctx) =>
        ctx.Combo is { } comboAction ? WeaponSkill(comboAction, ctx.Hostile) : ResolverResult.NoDecision;

    private static ResolverResult GcdRangedFallback(in DarkKnightGcdContext ctx) =>
        ReadyOnTarget(ctx.Frame, Unmend, ctx.Target, ctx.WithinRangedReach)
            ? IntentBuild.Gcd(Unmend.Key, ctx.Hostile)
            : ResolverResult.NoDecision;
}
