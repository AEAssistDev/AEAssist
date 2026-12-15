using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace StarterAcr;

/// <summary>示例循环 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class StarterGcdRules
{
    private static readonly PriorityRule<StarterContext>[] Rules =
    [
        new("starter.gcd.burst-shot", GcdBurstShot),
        new("starter.gcd.heavy-shot", GcdHeavyShot),
    ];

    /// <summary>按优先级链评估 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in StarterContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult GcdBurstShot(in StarterContext ctx) =>
        StarterPackage.TryReadyOnTarget(ctx.Frame, StarterPackage.BurstShot, ctx.NativeTargetObjectId)
            ? IntentBuild.Gcd(StarterPackage.BurstShot.Key, ctx.ActionTarget)
            : ResolverResult.NoDecision;

    private static ResolverResult GcdHeavyShot(in StarterContext ctx) =>
        StarterPackage.TryReadyOnTarget(ctx.Frame, StarterPackage.HeavyShot, ctx.NativeTargetObjectId)
            ? IntentBuild.Gcd(StarterPackage.HeavyShot.Key, ctx.ActionTarget)
            : ResolverResult.NoDecision;
}
