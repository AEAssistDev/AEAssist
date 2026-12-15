using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;

namespace StarterAcr;

/// <summary>示例循环 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class StarterOgcdRules
{
    private const int SecondWindHpThresholdPercent = 50;

    private static readonly PriorityRule<StarterContext>[] Rules =
    [
        new("starter.ogcd.second-wind", OgcdSecondWind),
    ];

    /// <summary>按优先级链评估 oGCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in StarterContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult OgcdSecondWind(in StarterContext ctx)
    {
        if (FrameQuery.HpPercent(ctx.Frame.Player) is not (<= SecondWindHpThresholdPercent))
            return ResolverResult.NoDecision;

        var state = FrameQuery.Action(ctx.Frame, StarterPackage.SecondWind.Key);
        return ActionReadyQuery.TryReadyResolved(state, StarterPackage.SecondWind, ctx.Frame.AoeDisabled, out _)
            ? IntentBuild.Ogcd(StarterPackage.SecondWind.Key, target: ActionTarget.Self)
            : ResolverResult.NoDecision;
    }
}
