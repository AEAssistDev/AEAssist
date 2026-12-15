using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;
using static AEAssist.ACR.MachinistAI.MachinistPolicy;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class MachinistGcdRules
{
    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    internal static readonly PriorityRule<MachinistGcdContext>[] Rules =
    [
        new("mch.gcd.overheat", OverheatRule),
        new("mch.gcd.full-metal", FullMetalRule),
        new("mch.gcd.combo-save", ComboSaveRule),
        new("mch.gcd.full-metal-before-drill", FullMetalBeforeDrillRule),
        new("mch.gcd.tool", ToolRule),
        new("mch.gcd.spread", SpreadRule),
        new("mch.gcd.filler", FillerRule),
    ];

    /// <summary>按优先级链评估机工士 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in MachinistGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult OverheatRule(in MachinistGcdContext ctx) =>
        ctx.Frame.JobGauge?.Machinist is { IsOverheated: true }
        && PickOverheatGcd(ctx.Frame, in ctx.Attack, in ctx.Coverage, ctx.Enemies, ctx.ForecastMs) is { } heatGcd
            ? IntentBuild.Gcd(heatGcd.Key)
            : ResolverResult.NoDecision;

    // 全金属预备允许先开空气锚／飞锯的复唱，满层钻头也先消耗；最后一层留作野火第六发。
    private static ResolverResult FullMetalRule(in MachinistGcdContext ctx) =>
        ctx.FullMetal && !ctx.HoldFullMetalForSupport
        && (ctx.Coverage.IsPack || ctx.EndDumpFullMetal || !CanDeferFullMetal(ctx.Frame.ExecutionWindow, ctx.FullMetalRemainingMs, ctx.NextGcdMs))
            ? IntentBuild.Gcd(MachinistActions.FullMetal.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult ComboSaveRule(in MachinistGcdContext ctx) =>
        !ctx.Coverage.IsPack && !ctx.Reassembled && ctx.FillerReady && ctx.Filler is { } filler
        && ComboExpiresBy(ctx.Frame, ctx.ComboDeadlineMs)
            ? IntentBuild.Gcd(filler.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult FullMetalBeforeDrillRule(in MachinistGcdContext ctx) =>
        ctx.FullMetal && !ctx.HoldFullMetalForSupport
        && (ctx.Tool is null || (ctx.Tool == MachinistActions.Drill && !ctx.Reassembled
            && FrameQuery.Action(ctx.Frame, MachinistActions.Drill.Key)?.CurrentCharges is not >= 2))
            ? IntentBuild.Gcd(MachinistActions.FullMetal.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult ToolRule(in MachinistGcdContext ctx) =>
        ctx.Tool is { } tool
            ? IntentBuild.Gcd(tool.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult SpreadRule(in MachinistGcdContext ctx) =>
        ctx.Coverage.IsPack && CanUseSpread(ctx.Frame, ctx.Reassembled)
        && TargetQuery.CanReach(ctx.Frame, MachinistActions.Spread.Key, ctx.Attack.Target, MachinistJobFacts.AoeRangeYalms)
        && ReadyForGcd(ctx.Frame, MachinistActions.Spread, ctx.Attack.NativeTarget, ctx.ForecastMs)
            ? IntentBuild.Gcd(MachinistActions.Spread.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult FillerRule(in MachinistGcdContext ctx)
    {
        if (!ctx.FillerReady || ctx.Filler is not { } filler)
            return ResolverResult.NoDecision;

        // 群攻覆盖变化后，只有能在整备到期前打出工具技时才延后填充。
        var toolDeadlineMs = ctx.ReassembleRemainingMs - (ctx.Frame.ExecutionWindow.EstimatedLatencyMs ?? 0)
            - (ctx.Frame.ExecutionWindow.SafetyMarginMs ?? 0);
        if (ctx.Frame.Encounter.InCombat == true && toolDeadlineMs > ctx.NextGcdMs
            && PickTool(ctx.Frame, in ctx.Attack, in ctx.Coverage, in ctx.Strategy, in ctx.Pack,
                ctx.SaveBurst, ctx.WildfireBossOnly, toolDeadlineMs, reassembled: true) is { } upcomingTool
            && FrameQuery.Action(ctx.Frame, upcomingTool.Key)?.CooldownRemainingMs is > 0)
        {
            return ResolverResult.NoDecision;
        }

        return IntentBuild.Gcd(filler.Key);
    }
}
