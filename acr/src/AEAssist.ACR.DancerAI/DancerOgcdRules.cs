using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.DancerAI.DancerPolicy;
using static AEAssist4.Jobs.Dancer.DancerActions;
using static AEAssist4.Jobs.Dancer.DancerJobFacts;

namespace AEAssist.ACR.DancerAI;

/// <summary>舞者 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class DancerOgcdRules
{
    private const long UrgentProcMs = 4_500;
    private const long ImprovisationDoubleWeaveGcdMs = 1_300;

    /// <summary>自顶向下求值的静态 oGCD 优先级规则表。</summary>
    internal static readonly PriorityRule<DancerOgcdContext>[] Rules =
    [
        new("dnc.ogcd.closed-position", ClosedPositionRule),
        new("dnc.ogcd.head-graze", HeadGrazeRule),
        new("dnc.ogcd.improvisation-downtime", ImprovisationDowntimeRule),
        new("dnc.ogcd.devilment", DevilmentRule),
        new("dnc.ogcd.flourish", FlourishRule),
        new("dnc.ogcd.urgent-fan-dance-iv", UrgentFanDanceIvRule),
        new("dnc.ogcd.fan-dance-iii", FanDanceIiiRule),
        new("dnc.ogcd.overcap-feather", OvercapFeatherRule),
        new("dnc.ogcd.fan-dance-iv", FanDanceIvRule),
        new("dnc.ogcd.feather-spender", FeatherSpenderRule),
        new("dnc.ogcd.improvisation-weave", ImprovisationWeaveRule),
    ];

    /// <summary>按优先级链评估舞者 oGCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in DancerOgcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    // 1. 战斗中未指定舞伴时优先补上闭式舞姿
    private static ResolverResult ClosedPositionRule(in DancerOgcdContext ctx) =>
        ctx.AutoPartner && ctx.Level >= ClosedPositionLevel && !HasStatus(ctx.Frame, ClosedPositionStatus)
        && FrameQuery.ActionReadyForExplicitTarget(ctx.Frame, ClosedPosition.Key)
        && BestPartner(ctx.Frame) is { } partnerId
            ? ResolverResult.Execute(
                IntentBuild.Ogcd(ClosedPosition.Key, target: ActionTarget.ForObjectId(partnerId)).Intent with { AllowIdleOgcd = true })
            : ResolverResult.NoDecision;

    // 2. 自动打断敌对可打断读条（25m 伤头）
    private static ResolverResult HeadGrazeRule(in DancerOgcdContext ctx) =>
        ctx.AutoInterrupt
        && (!ctx.AllowIdle || ctx.Frame.ExecutionWindow.CanSubmitOgcd)
        && ctx.Level >= HeadGrazeLevel
        && InterruptQuery.TryInterrupt(ctx.Frame, HeadGraze, AttackRange) is { } interrupt
            ? interrupt
            : ResolverResult.NoDecision;

    // 无可攻击目标时的战斗中停手空窗：自动开启即兴表演
    private static ResolverResult ImprovisationDowntimeRule(in DancerOgcdContext ctx) =>
        !ctx.HasTarget
        && ctx.Frame.Encounter.InCombat == true
        && ctx.AutoImprovisation && !ctx.Frame.BurstDisabled && ctx.Level >= ImprovisationLevel
        && ctx.Frame.Player.IsMoving != true
        && ctx.ImprovisationLeft <= 0
        && Remaining(ctx.Frame, ImprovisedFinishStatus) <= 0
        && ctx.FightRemainingMs > 3_000
        && CanStartImprovisation(ctx.Frame)
            ? ResolverResult.Execute(
                IntentBuild.Ogcd(Improvisation.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true })
            : ResolverResult.NoDecision;

    // 3. 进攻之探戈：70 级以上严格绑定在技巧舞步结束后的爆发窗内使用
    private static ResolverResult DevilmentRule(in DancerOgcdContext ctx)
    {
        if (!ctx.CanRunCombatTargetOgcd
            || ctx.Frame.BurstDisabled || ctx.DowntimeBurstHold || ctx.TimelineBurstHold || ctx.SaveDying
            || ctx.FightRemainingMs <= 10_000
            || !Ready(ctx.Frame, Devilment))
        {
            return ResolverResult.NoDecision;
        }

        var canDevilment = ctx.Level < TechnicalStepLevel || ctx.Frame.AoeDisabled || ctx.TechBuffLeft > 0 || ctx.RawTechCd > 95_000;
        return canDevilment ? SelfOgcd(Devilment) : ResolverResult.NoDecision;
    }

    // 4. 百花争艳会覆盖已有的扇舞·急预备，先消耗可用的触发。
    private static ResolverResult FlourishRule(in DancerOgcdContext ctx) =>
        ctx.CanRunCombatTargetOgcd
        && !ctx.Frame.BurstDisabled && !ctx.DowntimeImminent && !ctx.TimelineBurstHold && !ctx.SaveDying
        && ctx.FightRemainingMs > 8_000
        && !ctx.TechReadySoon && Ready(ctx.Frame, Flourish)
            ? ctx.FanDanceReady ? StrikeOgcd(FanDanceIII) : SelfOgcd(Flourish)
            : ResolverResult.NoDecision;

    // 5. 扇舞·终临期抢救优先
    private static ResolverResult UrgentFanDanceIvRule(in DancerOgcdContext ctx) =>
        ctx.CanRunCombatTargetOgcd && ctx.FanDanceFourReady && ctx.FourfoldLeft <= UrgentProcMs
            ? StrikeOgcd(FanDanceIV)
            : ResolverResult.NoDecision;

    // 6. 扇舞·急：先于扇舞·序/破消耗，防止后续幻扇覆盖预备状态
    private static ResolverResult FanDanceIiiRule(in DancerOgcdContext ctx) =>
        ctx.CanRunCombatTargetOgcd && ctx.FanDanceReady
            ? StrikeOgcd(FanDanceIII)
            : ResolverResult.NoDecision;

    // 7. 4 羽毛防溢出优先倾泻：避免下一发触发战技浪费 50% 幻扇概率
    private static ResolverResult OvercapFeatherRule(in DancerOgcdContext ctx) =>
        ctx.CanRunCombatTargetOgcd && ctx.Gauge.Feathers >= FeatherCap
        && PickFeatherSpender(ctx.Frame, ctx.Level, in ctx.Target, ctx.Native) is { } overcapFan
            ? overcapFan
            : ResolverResult.NoDecision;

    // 8. 常规扇舞·终
    private static ResolverResult FanDanceIvRule(in DancerOgcdContext ctx) =>
        ctx.CanRunCombatTargetOgcd && ctx.FanDanceFourReady
            ? StrikeOgcd(FanDanceIV)
            : ResolverResult.NoDecision;

    // 9. 扇舞·序 / 扇舞·破：爆发期或低等级消耗（技巧舞步解锁后平稳期留三扇）
    private static ResolverResult FeatherSpenderRule(in DancerOgcdContext ctx) =>
        ctx.CanRunCombatTargetOgcd && ctx.Gauge.Feathers > 0
        && (ctx.InBurst || ctx.FightEnding || ctx.DowntimeImminent
            || ctx.Frame.BurstDisabled || ctx.Frame.AoeDisabled || ctx.Level < TechnicalStepLevel)
        && PickFeatherSpender(ctx.Frame, ctx.Level, in ctx.Target, ctx.Native) is { } fanSpender
            ? fanSpender
            : ResolverResult.NoDecision;

    // 10. 即兴表演（120s）：在非爆发且静止的干净双插填充窗自动开启，随后由第 2 插槽立刻转为即兴表演结束套团盾
    private static ResolverResult ImprovisationWeaveRule(in DancerOgcdContext ctx) =>
        ctx.CanRunCombatTargetOgcd
        && ctx.AutoImprovisation && !ctx.Frame.BurstDisabled && ctx.Level >= ImprovisationLevel
        && ctx.Frame.Player.IsMoving != true
        && !ctx.InBurst && !ctx.TechReadySoon && ctx.TechCd > 8_000
        && !ctx.FightEnding && !ctx.DowntimeImminent && !ctx.SaveDying
        && ctx.ImprovisationLeft <= 0 && Remaining(ctx.Frame, ImprovisedFinishStatus) <= 0
        && ctx.Frame.ExecutionWindow is
        {
            CanSubmitOgcd: true,
            ConfirmedWeaveCount: 0,
            SubmittedWeaveReservations: 0,
            RemainingWeaveCapacity: >= 2,
            GcdRemainingMs: >= ImprovisationDoubleWeaveGcdMs
        }
        && CanStartImprovisation(ctx.Frame)
            ? SelfOgcd(Improvisation)
            : ResolverResult.NoDecision;
}
