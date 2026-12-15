using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.BeastmasterAI.BeastmasterPolicy;
using static AEAssist4.Jobs.Beastmaster.BeastmasterActions;
using static AEAssist4.Jobs.Beastmaster.BeastmasterJobFacts;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class BeastmasterGcdRules
{
    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    internal static readonly PriorityRule<BeastmasterGcdContext>[] Rules =
    [
        new("bst.gcd.defensive-beast-tech", DefensiveBeastTechRule),
        new("bst.gcd.capture", CaptureRule),
        new("bst.gcd.instinctual-axe", InstinctualAxeRule),
        new("bst.gcd.auto-beast-tech", AutoBeastTechRule),
        new("bst.gcd.shield-splitter", ShieldSplitterRule),
        new("bst.gcd.bite", BiteRule),
        new("bst.gcd.smash", SmashRule),
    ];

    /// <summary>按优先级链评估驯兽师 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in BeastmasterGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult DefensiveBeastTechRule(in BeastmasterGcdContext ctx) =>
        ctx.Level >= BeastTechLevel && ctx.Defense.ShouldUseBeastTech(ctx.Frame) && Ready(ctx.Frame, BeastTech)
            ? IntentBuild.Gcd(BeastTech.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult CaptureRule(in BeastmasterGcdContext ctx) =>
        ctx.CanAttack
        && !ctx.Frame.IsProactiveAttack
        && SettingQuery.ReadBoolOrDefault(ctx.ResolverContext, BeastmasterSettings.AutoCapture, false)
        && ctx.Target is { IsBoss: not true, IsDummy: not true } target
        && FrameQuery.HpPercent(target) is <= 30
        && FrameQuery.Status(ctx.Frame, target.ObjectId, CapturableDebuffStatus) is null
        && ReadyOnTarget(ctx.Frame, Capture, ctx.Target, ctx.Distance is { } capDist && capDist <= ctx.EffectiveCaptureRange)
            ? IntentBuild.Gcd(Capture.Key, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult InstinctualAxeRule(in BeastmasterGcdContext ctx) =>
        ctx.CanAttack
        && !ctx.Frame.IsProactiveAttack
        && !ctx.PackDying
        && ctx.Gauge is { TpGauge: >= TpCost } gauge
        && PickInstinctualAxe(ctx.Frame, ctx.Level, gauge.CurrentAffinity, ctx.Target, ctx.WithinMeleeRange) is { } axe
            ? IntentBuild.Gcd(axe.Key, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult AutoBeastTechRule(in BeastmasterGcdContext ctx) =>
        ctx.CanAttack
        && !ctx.Frame.IsProactiveAttack
        && ctx.ComboLastActionId == 0
        && ctx.Target is not null
        && ctx.WithinMeleeRange
        && SettingQuery.ReadBoolOrDefault(ctx.ResolverContext, BeastmasterSettings.AutoBeastTech, false)
        && ctx.Defense.CanUseAutoBeastTech(ctx.Frame)
        && Ready(ctx.Frame, BeastTech)
            ? IntentBuild.Gcd(BeastTech.Key, ActionTarget.Self)
            : ResolverResult.NoDecision;

    private static ResolverResult ShieldSplitterRule(in BeastmasterGcdContext ctx) =>
        ctx.CanAttack
        && ctx.ComboLastActionId == Bite.CanonicalId
        && ReadyOnTarget(ctx.Frame, ShieldSplitter, ctx.Target, ctx.WithinMeleeRange)
            ? IntentBuild.Gcd(ShieldSplitter.Key, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult BiteRule(in BeastmasterGcdContext ctx) =>
        ctx.CanAttack
        && ctx.ComboLastActionId == Smash.CanonicalId
        && ReadyOnTarget(ctx.Frame, Bite, ctx.Target, ctx.WithinMeleeRange)
            ? IntentBuild.Gcd(Bite.Key, ctx.Hostile)
            : ResolverResult.NoDecision;

    private static ResolverResult SmashRule(in BeastmasterGcdContext ctx) =>
        ctx.CanAttack
        && ReadyOnTarget(ctx.Frame, Smash, ctx.Target, ctx.WithinMeleeRange)
            ? IntentBuild.Gcd(Smash.Key, ctx.Hostile)
            : ResolverResult.NoDecision;
}
