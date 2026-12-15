using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.WarriorAI.WarriorPolicy;
using static AEAssist4.Jobs.Warrior.WarriorActions;
using static AEAssist4.Jobs.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>战士 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class WarriorGcdRules
{
    private const long TomahawkLeadMs = 500;

    private static readonly PriorityRule<WarriorGcdContext>[] Rules =
    [
        new("war.gcd.countdown-pull", GcdCountdownPull),
        new("war.gcd.expiring-release", GcdExpiringRelease),
        new("war.gcd.expiring-procs", GcdExpiringProcs),
        new("war.gcd.tempest-setup", GcdTempestSetup),
        new("war.gcd.inner-chaos", GcdInnerChaos),
        new("war.gcd.dump-procs", GcdDumpProcs),
        new("war.gcd.release-spender", GcdReleaseSpender),
        new("war.gcd.burst-procs", GcdBurstProcs),
        new("war.gcd.beast-spender", GcdBeastSpender),
        new("war.gcd.non-burst-procs", GcdNonBurstProcs),
        new("war.gcd.combo", GcdCombo),
        new("war.gcd.ranged-fallback", GcdRangedFallback),
    ];

    /// <summary>按优先级链评估战士 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in WarriorGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult GcdCountdownPull(in WarriorGcdContext ctx)
    {
        if (ctx.Frame.ExecutionWindow.PrePullOpenMs is not (> 0 and { } countdown))
            return ResolverResult.NoDecision;

        return countdown <= TomahawkLeadMs
            && ctx.Target is ({ IsBoss: true } or { IsDummy: true })
            && SettingQuery.ReadBoolOrDefault(ctx.Context, WarriorSettings.CountdownPull, false)
            && ReadyOnTarget(ctx.Frame, Tomahawk, ctx.Target, ctx.WithinRangedReach)
            ? IntentBuild.Gcd(Tomahawk.Key, ctx.Hostile, prePull: true)
            : ResolverResult.StopLane;
    }

    private static ResolverResult GcdExpiringRelease(in WarriorGcdContext ctx)
    {
        if (ctx.ReleaseStacks <= 0)
            return ResolverResult.NoDecision;

        var releaseDeadline = ctx.ReleaseStacks * ctx.GcdMs + ProcMarginMs;
        if (ctx.Spender is { } urgentSpender && ctx.ReleaseRemainingMs <= releaseDeadline)
            return WeaponSkill(urgentSpender, ctx.Hostile);

        // 混沌可能把两个消费按钮都替换掉，先留一拍解锁剩余的免费消费。
        if (ctx.Spender is null && ctx.Chaos is { } clearChaos && ctx.ReleaseRemainingMs <= releaseDeadline + ctx.GcdMs)
            return WeaponSkill(clearChaos, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdExpiringProcs(in WarriorGcdContext ctx)
    {
        if (ctx.RuinationReady && Remaining(ctx.Frame, RuinationReadyStatus) <= ctx.GcdMs + ProcMarginMs)
            return IntentBuild.Gcd(Ruination.Key, ctx.Hostile);

        if (ctx.RendReady && Remaining(ctx.Frame, RendReadyStatus) <= ctx.GcdMs + ProcMarginMs)
            return IntentBuild.Gcd(Rend.Key, ctx.Hostile);

        if (ctx.Chaos is { } urgentChaos && ctx.ChaosRemainingMs <= ctx.GcdMs + ProcMarginMs)
            return WeaponSkill(urgentChaos, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdTempestSetup(in WarriorGcdContext ctx)
    {
        // 先完成能建立战场风暴的连击，并在有余裕时把混沌留到团辅。
        if (ctx.TempestRemainingMs == 0 && !ctx.Overflow && ctx.Combo is { } setup && (setup == StormsEye || setup == Tempest))
            return WeaponSkill(setup, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdInnerChaos(in WarriorGcdContext ctx)
    {
        if (ctx.Chaos is { } chaosAction && (ctx.Overflow || ctx.DumpBeforeFightEnd
            || ctx.DowntimeSoon && ctx.ChaosRemainingMs <= 18_000
            || ctx.TempestRemainingMs > 0 && (ctx.Raid.RemainingMs > ProcMarginMs || !ctx.Raid.CanCarry(ctx.ChaosRemainingMs, ctx.GcdMs + ProcMarginMs))))
        {
            return WeaponSkill(chaosAction, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdDumpProcs(in WarriorGcdContext ctx)
    {
        if ((ctx.DumpBeforeFightEnd || ctx.DowntimeSoon && Remaining(ctx.Frame, RuinationReadyStatus) <= 18_000) && ctx.RuinationReady)
            return IntentBuild.Gcd(Ruination.Key, ctx.Hostile);

        if ((ctx.DumpBeforeFightEnd || ctx.DowntimeSoon && Remaining(ctx.Frame, RendReadyStatus) <= 18_000) && ctx.RendReady)
            return IntentBuild.Gcd(Rend.Key, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdReleaseSpender(in WarriorGcdContext ctx) =>
        // 解放期间先打完免费消费以提前解锁 700 威力蛮荒怒震并加速战嚎回转。
        ctx.ReleaseStacks > 0 && ctx.Spender is { } releaseSpend
            ? WeaponSkill(releaseSpend, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult GcdBurstProcs(in WarriorGcdContext ctx)
    {
        if (ctx.Raid.RemainingMs > ProcMarginMs && ctx.RuinationReady)
            return IntentBuild.Gcd(Ruination.Key, ctx.Hostile);

        if (ctx.Raid.RemainingMs > ProcMarginMs && ctx.RendReady && !ctx.HoldNonExpiringRend)
            return IntentBuild.Gcd(Rend.Key, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdBeastSpender(in WarriorGcdContext ctx)
    {
        // 狂暴的每一层都会被普通战技消耗；解放解锁前优先把已有兽魂打进狂暴。
        if (ctx.Spender is { } spend && (HasStatus(ctx.Frame, BerserkStatus) || ctx.Overflow || ctx.RoomBeforeRelease || ctx.DumpBeforeFightEnd
            || ctx.TempestRemainingMs > 0 && (ctx.Raid.RemainingMs > ProcMarginMs || ctx.InfuriateAtMax || ctx.InfuriateNeedsRoom && !ctx.ExpectedSoon)))
        {
            return WeaponSkill(spend, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdNonBurstProcs(in WarriorGcdContext ctx)
    {
        if (ctx.RuinationReady && !ctx.Raid.CanCarry(Remaining(ctx.Frame, RuinationReadyStatus), ctx.GcdMs + ProcMarginMs))
            return IntentBuild.Gcd(Ruination.Key, ctx.Hostile);

        if (ctx.RendReady && !ctx.HoldNonExpiringRend && !ctx.Raid.CanCarry(Remaining(ctx.Frame, RendReadyStatus), ctx.GcdMs + ProcMarginMs))
            return IntentBuild.Gcd(Rend.Key, ctx.Hostile);

        return ResolverResult.NoDecision;
    }

    private static ResolverResult GcdCombo(in WarriorGcdContext ctx) =>
        ctx.Combo is { } comboAction ? WeaponSkill(comboAction, ctx.Hostile) : ResolverResult.NoDecision;

    private static ResolverResult GcdRangedFallback(in WarriorGcdContext ctx) =>
        ReadyOnTarget(ctx.Frame, Tomahawk, ctx.Target, ctx.WithinRangedReach)
            ? IntentBuild.Gcd(Tomahawk.Key, ctx.Hostile)
            : ResolverResult.NoDecision;
}
