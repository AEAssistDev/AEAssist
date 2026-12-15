using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.DancerAI.DancerPolicy;
using static AEAssist4.Jobs.Dancer.DancerActions;
using static AEAssist4.Jobs.Dancer.DancerJobFacts;

namespace AEAssist.ACR.DancerAI;

/// <summary>舞者 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class DancerGcdRules
{
    private const long UrgentProcMs = 4_500;
    private const long ComboUrgentMs = 4_500;
    private const long StandardHoldBeforeTechMs = 6_500;
    private const byte EspritSpendOutsideBurst = 80;

    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    internal static readonly PriorityRule<DancerGcdContext>[] Rules =
    [
        new("dnc.gcd.urgent-starfall", UrgentStarfall),
        new("dnc.gcd.urgent-tillana", UrgentTillana),
        new("dnc.gcd.urgent-dawn", UrgentDawn),
        new("dnc.gcd.urgent-finishing-move", UrgentFinishingMove),
        new("dnc.gcd.urgent-last-dance", UrgentLastDance),
        new("dnc.gcd.technical-step", TechnicalStepRule),
        new("dnc.gcd.dance-of-the-dawn", DanceOfTheDawnRule),
        new("dnc.gcd.tillana", TillanaRule),
        new("dnc.gcd.starfall-dance", StarfallDanceRule),
        new("dnc.gcd.pre-tillana-saber", PreTillanaSaber),
        new("dnc.gcd.tillana-fallback", TillanaFallback),
        new("dnc.gcd.finishing-move", FinishingMoveRule),
        new("dnc.gcd.saber-dance", SaberDanceRule),
        new("dnc.gcd.last-dance", LastDanceRule),
        new("dnc.gcd.standard-step", StandardStepRule),
        new("dnc.gcd.urgent-flow", UrgentFlow),
        new("dnc.gcd.urgent-symmetry", UrgentSymmetry),
        new("dnc.gcd.urgent-combo", UrgentCombo),
        new("dnc.gcd.proc-flow", ProcFlow),
        new("dnc.gcd.proc-symmetry", ProcSymmetry),
        new("dnc.gcd.combo-finisher", ComboFinisher),
        new("dnc.gcd.aoe-filler", AoeFillerRule),
        new("dnc.gcd.filler", FillerRule),
    ];

    /// <summary>按优先级链评估舞者常规 GCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in DancerGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    // 临期高威预备抢救（防止 proc 过期）
    private static ResolverResult UrgentStarfall(in DancerGcdContext ctx) =>
        ctx.StarfallLeft > ctx.NextGcdMs && ctx.StarfallLeft <= UrgentProcMs
        && ReadyOnTarget(ctx.Frame, StarfallDance, in ctx.Target, ctx.Native, ctx.Forecast)
            ? Hit(StarfallDance)
            : ResolverResult.NoDecision;

    private static ResolverResult UrgentTillana(in DancerGcdContext ctx) =>
        ctx.TillanaLeft > ctx.NextGcdMs && ctx.TillanaLeft <= UrgentProcMs && ctx.TargetInFinishRange
        && PickTillana(ctx.Frame, ctx.Forecast) is { } urgentTillana
            ? SelfGcd(urgentTillana)
            : ResolverResult.NoDecision;

    private static ResolverResult UrgentDawn(in DancerGcdContext ctx) =>
        ctx.Level >= DanceOfTheDawnLevel && ctx.Gauge.Esprit >= EspritCost
        && ctx.DawnLeft > ctx.NextGcdMs && ctx.DawnLeft <= UrgentProcMs
        && PickDanceOfTheDawn(ctx.Frame, in ctx.Target, ctx.Native, ctx.Forecast) is { } urgentDawn
            ? Hit(urgentDawn)
            : ResolverResult.NoDecision;

    private static ResolverResult UrgentFinishingMove(in DancerGcdContext ctx) =>
        ctx.FinishingMoveLeft > ctx.NextGcdMs && ctx.FinishingMoveLeft <= UrgentProcMs && ctx.TargetInFinishRange
        && PickFinishingMove(ctx.Frame, ctx.Forecast) is { } urgentFinishing
            ? SelfGcd(urgentFinishing)
            : ResolverResult.NoDecision;

    private static ResolverResult UrgentLastDance(in DancerGcdContext ctx) =>
        ctx.LastDanceLeft > ctx.NextGcdMs && ctx.LastDanceLeft <= UrgentProcMs
        && ReadyOnTarget(ctx.Frame, LastDance, in ctx.Target, ctx.Native, ctx.Forecast)
            ? Hit(LastDance)
            : ResolverResult.NoDecision;

    // 技巧舞步（120s 团辅）：存在可用目标、场上无同职技巧舞步结束覆盖且未受时间轴/停手/残血小怪抑制时优先开启
    private static ResolverResult TechnicalStepRule(in DancerGcdContext ctx) =>
        !ctx.Frame.BurstDisabled && !ctx.Frame.AoeDisabled && !ctx.TimelineBurstHold && !ctx.DowntimeDanceHold && !ctx.SaveDying
        && ctx.FightRemainingMs > 12_000 && ctx.TargetInFinishRange
        && !HasActivePartyTechnicalFinish(ctx.Frame)
        && CanStartTechnicalStep(ctx.Frame, ctx.Forecast)
            ? SelfGcd(TechnicalStep)
            : ResolverResult.NoDecision;

    // 满级爆发期核心循环：拂晓舞 -> 提拉纳（防灵光溢出） -> 流星舞 -> 结束动作 -> 剑舞 -> 落幕舞
    private static ResolverResult DanceOfTheDawnRule(in DancerGcdContext ctx) =>
        ctx.Level >= DanceOfTheDawnLevel && ctx.Gauge.Esprit >= EspritCost && ctx.DawnLeft > ctx.NextGcdMs
        && PickDanceOfTheDawn(ctx.Frame, in ctx.Target, ctx.Native, ctx.Forecast) is { } dawn
            ? Hit(dawn)
            : ResolverResult.NoDecision;

    private static ResolverResult TillanaRule(in DancerGcdContext ctx) =>
        ctx.TillanaLeft > ctx.NextGcdMs && ctx.TargetInFinishRange
        && (ctx.Gauge.Esprit <= EspritCap - TillanaEspritGain || ctx.FightEnding || ctx.DowntimeImminent)
        && PickTillana(ctx.Frame, ctx.Forecast) is { } tillana
            ? SelfGcd(tillana)
            : ResolverResult.NoDecision;

    private static ResolverResult StarfallDanceRule(in DancerGcdContext ctx) =>
        ctx.StarfallLeft > ctx.NextGcdMs && ReadyOnTarget(ctx.Frame, StarfallDance, in ctx.Target, ctx.Native, ctx.Forecast)
            ? Hit(StarfallDance)
            : ResolverResult.NoDecision;

    private static ResolverResult PreTillanaSaber(in DancerGcdContext ctx) =>
        ctx.TillanaLeft > ctx.NextGcdMs && ctx.Gauge.Esprit >= EspritCost
        && PickSaberDance(ctx.Frame, in ctx.Target, ctx.Native, ctx.Forecast) is { } preTillanaSaber
            ? Hit(preTillanaSaber)
            : ResolverResult.NoDecision;

    private static ResolverResult TillanaFallback(in DancerGcdContext ctx) =>
        ctx.TillanaLeft > ctx.NextGcdMs && ctx.TargetInFinishRange
        && PickTillana(ctx.Frame, ctx.Forecast) is { } tillanaFallback
            ? SelfGcd(tillanaFallback)
            : ResolverResult.NoDecision;

    private static ResolverResult FinishingMoveRule(in DancerGcdContext ctx)
    {
        if (ctx.FinishingMoveLeft <= ctx.NextGcdMs || !ctx.TargetInFinishRange || ctx.SaveDying
            || !(ctx.InBurst || ctx.FightEnding || ctx.DowntimeImminent || ctx.TechCd > StandardHoldBeforeTechMs || ctx.Frame.BurstDisabled)
            || PickFinishingMove(ctx.Frame, ctx.Forecast) is not { } finishingMove)
        {
            return ResolverResult.NoDecision;
        }

        // 结束动作会重新授予落幕舞。先消耗上一次标准舞步留下的预备，临期抢救仍走上方分支。
        if (ctx.LastDanceLeft > ctx.NextGcdMs && Math.Min(ctx.FightRemainingMs, ctx.NextDowntimeInMs) > ctx.NextGcdMs + BaseGcdMs
            && ReadyOnTarget(ctx.Frame, LastDance, in ctx.Target, ctx.Native, ctx.Forecast))
        {
            return Hit(LastDance);
        }

        return SelfGcd(finishingMove);
    }

    // 剑舞：防溢出（>= 80）、爆发期内（>= 50）或终战/停手倾泻
    private static ResolverResult SaberDanceRule(in DancerGcdContext ctx) =>
        ctx.Level >= SaberDanceLevel && ctx.Gauge.Esprit >= EspritCost
        && (ctx.Gauge.Esprit >= EspritSpendOutsideBurst || ctx.InBurst || ctx.FightEnding || ctx.DowntimeImminent
            || (ctx.Frame.BurstDisabled && ctx.Gauge.Esprit >= 70))
        && PickSaberDance(ctx.Frame, in ctx.Target, ctx.Native, ctx.Forecast) is { } saber
            ? Hit(saber)
            : ResolverResult.NoDecision;

    // 落幕舞：优先留在团辅内，或不覆盖下次标准舞步/结束动作
    private static ResolverResult LastDanceRule(in DancerGcdContext ctx) =>
        ctx.LastDanceLeft > ctx.NextGcdMs
        && (ctx.InBurst || ctx.FightEnding || ctx.DowntimeImminent || ctx.Frame.BurstDisabled
            || ctx.TechCd > StandardHoldBeforeTechMs + 2_500 || ctx.LastDanceLeft <= ctx.TechCd + 7_000)
        && ReadyOnTarget(ctx.Frame, LastDance, in ctx.Target, ctx.Native, ctx.Forecast)
            ? Hit(LastDance)
            : ResolverResult.NoDecision;

    // 标准舞步（30s）：不挤占即将到来的技巧舞步、不砸在残血小怪/极残血四人本 Boss 上且终战前有足够时间跳完时使用
    private static ResolverResult StandardStepRule(in DancerGcdContext ctx) =>
        !ctx.Frame.AoeDisabled && ctx.TargetInFinishRange && ctx.FinishingMoveLeft <= ctx.NextGcdMs && !ctx.SaveDying
        && ctx.FightRemainingMs > 6_500 && (ctx.NextDowntimeInMs == long.MaxValue || ctx.NextDowntimeInMs > 6_500)
        && (ctx.Frame.BurstDisabled || ctx.TechCd > StandardHoldBeforeTechMs || ctx.FightRemainingMs <= 12_000)
        && CanStartStandardStep(ctx.Frame, ctx.Forecast)
            ? SelfGcd(StandardStep)
            : ResolverResult.NoDecision;

    // 临期对称/非对称触发与连击续段
    private static ResolverResult UrgentFlow(in DancerGcdContext ctx) =>
        ctx.FlowLeft > ctx.NextGcdMs && ctx.FlowLeft <= UrgentProcMs
            ? ResolveFlow(in ctx)
            : ResolverResult.NoDecision;

    private static ResolverResult UrgentSymmetry(in DancerGcdContext ctx) =>
        ctx.SymmetryLeft > ctx.NextGcdMs && ctx.SymmetryLeft <= UrgentProcMs
            ? ResolveSymmetry(in ctx)
            : ResolverResult.NoDecision;

    private static ResolverResult UrgentCombo(in DancerGcdContext ctx) =>
        ctx.ComboRemainingMs is > 0 and <= ComboUrgentMs
        && PickComboFinisher(ctx.Frame, ctx.AoeFiller, ctx.SelfHits, in ctx.Target, ctx.Native, ctx.Forecast) is { } urgentCombo
            ? urgentCombo.TargetCompatibility == ActionTargetCompatibility.Self ? SelfGcd(urgentCombo) : Hit(urgentCombo)
            : ResolverResult.NoDecision;

    // 常规触发（高威力优先）与 1-2 连击填充
    private static ResolverResult ProcFlow(in DancerGcdContext ctx) =>
        ctx.FlowLeft > ctx.NextGcdMs
            ? ResolveFlow(in ctx)
            : ResolverResult.NoDecision;

    private static ResolverResult ProcSymmetry(in DancerGcdContext ctx) =>
        ctx.SymmetryLeft > ctx.NextGcdMs
            ? ResolveSymmetry(in ctx)
            : ResolverResult.NoDecision;

    private static ResolverResult ComboFinisher(in DancerGcdContext ctx) =>
        PickComboFinisher(ctx.Frame, ctx.AoeFiller, ctx.SelfHits, in ctx.Target, ctx.Native, ctx.Forecast) is { } combo
            ? combo.TargetCompatibility == ActionTargetCompatibility.Self ? SelfGcd(combo) : Hit(combo)
            : ResolverResult.NoDecision;

    private static ResolverResult AoeFillerRule(in DancerGcdContext ctx) =>
        ctx.AoeFiller && Ready(ctx.Frame, Windmill, null, ctx.Forecast)
            ? SelfGcd(Windmill)
            : ResolverResult.NoDecision;

    private static ResolverResult FillerRule(in DancerGcdContext ctx) =>
        ReadyOnTarget(ctx.Frame, Cascade, in ctx.Target, ctx.Native, ctx.Forecast)
            ? Hit(Cascade)
            : ResolverResult.NoDecision;

    private static ResolverResult ResolveFlow(in DancerGcdContext ctx)
    {
        if (ctx.AoeFiller && Ready(ctx.Frame, Bloodshower, null, ctx.Forecast))
            return SelfGcd(Bloodshower);
        if (ReadyOnTarget(ctx.Frame, Fountainfall, in ctx.Target, ctx.Native, ctx.Forecast))
            return Hit(Fountainfall);
        return ResolverResult.NoDecision;
    }

    private static ResolverResult ResolveSymmetry(in DancerGcdContext ctx)
    {
        if (ctx.AoeFiller && Ready(ctx.Frame, RisingWindmill, null, ctx.Forecast))
            return SelfGcd(RisingWindmill);
        if (ReadyOnTarget(ctx.Frame, ReverseCascade, in ctx.Target, ctx.Native, ctx.Forecast))
            return Hit(ReverseCascade);
        return ResolverResult.NoDecision;
    }
}
