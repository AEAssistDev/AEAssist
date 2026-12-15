using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Machinist;
using static AEAssist.ACR.MachinistAI.MachinistPolicy;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class MachinistOgcdRules
{
    private const long DowntimeBarrelMinMs = 6_000;

    /// <summary>自顶向下求值的静态 oGCD 优先级规则表。</summary>
    internal static readonly PriorityRule<MachinistOgcdContext>[] Rules =
    [
        new("mch.ogcd.head-graze", HeadGrazeRule),
        new("mch.ogcd.wildfire-hypercharge", WildfireHyperchargeRule),
        new("mch.ogcd.barrel-stabilizer", BarrelStabilizerRule),
        new("mch.ogcd.automaton-queen", AutomatonQueenRule),
        new("mch.ogcd.automaton-queen-overcap", AutomatonQueenOvercapRule),
        new("mch.ogcd.wildfire", WildfireRule),
        new("mch.ogcd.hypercharge", HyperchargeRule),
        new("mch.ogcd.reassemble", ReassembleRule),
        new("mch.ogcd.gauss-round", GaussRoundRule),
        new("mch.ogcd.ricochet", RicochetRule),
    ];

    /// <summary>按优先级链评估机工士 oGCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in MachinistOgcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    private static ResolverResult HeadGrazeRule(in MachinistOgcdContext ctx) =>
        ctx.AutoInterrupt
        && InterruptQuery.TryInterrupt(ctx.Frame, MachinistActions.HeadGraze, MachinistJobFacts.WeaponRangeYalms) is { } interrupt
            ? interrupt
            : ResolverResult.NoDecision;

    // 野火一经确认，下一格必须接超荷，不能让刚退场的人偶或其他能力技拆开这对插入；
    // 但爆发关闭时不得借残留野火抢在清层与工具之前，否则会从这条旁路开新一轮过热。
    private static ResolverResult WildfireHyperchargeRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.Burst && !ctx.SaveDyingTrash && ctx.CanHeat && ctx.WildfireUp
            ? Self(MachinistActions.Hypercharge)
            : ResolverResult.NoDecision;

    private static ResolverResult BarrelStabilizerRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.Burst && !ctx.SaveDyingTrash
        && ctx.Strategy.TimelineBurstAllowed && ctx.Strategy.EffectiveRemainingMs >= DowntimeBarrelMinMs
        && !ctx.FreeHeat && !ctx.FullMetal && Ready(ctx.Frame, MachinistActions.Barrel)
            ? Self(MachinistActions.Barrel)
            : ResolverResult.NoDecision;

    private static ResolverResult AutomatonQueenRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.CanSummon && !ctx.SaveDyingTrash && ctx.SummonNow
            ? Self(MachinistActions.Robot)
            : ResolverResult.NoDecision;

    private static ResolverResult AutomatonQueenOvercapRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.PreventBatteryOvercap && !ctx.SaveDyingTrash
        && ctx.Battery + BatteryGain(ctx.NextGcd) > MachinistJobFacts.GaugeMax
            ? Self(MachinistActions.Robot)
            : ResolverResult.NoDecision;

    // 野火可把一层钻头留作第六发，但不能把空气锚、飞锯和掘地预备压到过热之后。
    private static ResolverResult WildfireRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.PairWithWildfire && !ctx.ComboDuringHeat
        && !FixedToolReadyBy(ctx.Frame, ctx.Attack.NativeTarget, ctx.Coverage.IsPack, ctx.HeatDeadlineMs)
            ? IntentBuild.Ogcd(MachinistActions.Wildfire.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult HyperchargeRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.StandaloneHeat && !IsTool(ctx.NextGcd) && !ctx.ComboDuringHeat && !ctx.NeedsChargeDrain
        && (ctx.NextHeatGcd is null
            || PickTool(ctx.Frame, in ctx.Attack, in ctx.Coverage, in ctx.Strategy, in ctx.Pack,
                ctx.SaveBurst, ctx.WildfireBossOnly, ctx.HeatDeadlineMs, reassembled: false) is null)
            ? Self(MachinistActions.Hypercharge)
            : ResolverResult.NoDecision;

    private static ResolverResult ReassembleRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.CanReassemble && (!ctx.Coverage.IsPack || !ctx.FullMetal)
        && ReassembleTargetReady(ctx.Frame, in ctx.Attack, in ctx.Coverage, ctx.NextGcd)
            ? Self(MachinistActions.Reassemble)
            : ResolverResult.NoDecision;

    private static ResolverResult GaussRoundRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.FirstReady
        && (!ctx.SecondReady || CompareCharge(ctx.FirstCharge!.Value, ctx.SecondCharge!.Value) >= 0)
            ? IntentBuild.Ogcd(MachinistActions.Gauss.Key)
            : ResolverResult.NoDecision;

    private static ResolverResult RicochetRule(in MachinistOgcdContext ctx) =>
        ctx.HasAttack && ctx.SecondReady
            ? IntentBuild.Ogcd(MachinistActions.Ricochet.Key)
            : ResolverResult.NoDecision;
}
