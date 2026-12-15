using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.DragoonAI.DragoonPolicy;
using static AEAssist4.Jobs.Dragoon.DragoonActions;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>龙骑士 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class DragoonGcdRules
{
    private const long FightEndDumpMs = 12_000;
    private const long DotRefreshThresholdMs = 11_000;

    internal static readonly PriorityRule<DragoonGcdContext>[] Rules =
    [
        new("drg.gcd.aoe-combo", AoeCombo),
        new("drg.gcd.melee-finisher", MeleeFinisher),
        new("drg.gcd.melee-branch", MeleeBranch),
        new("drg.gcd.melee-starter", MeleeStarter),
        new("drg.gcd.ranged-power-surge", RangedPowerSurge),
        new("drg.gcd.piercing-talon", PiercingTalonFallback),
    ];

    /// <summary>按声明顺序求值龙骑士 GCD 优先级链。</summary>
    public static ResolverResult Evaluate(in DragoonGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    // 1. 群体 3 段连击（3+ 直线目标）。
    private static ResolverResult AoeCombo(in DragoonGcdContext ctx)
    {
        if (!ctx.Aoe)
            return ResolverResult.NoDecision;

        if (ctx.ComboAction == SonicThrustId && ctx.Level >= CoerthanTormentLevel
            && ReadyOnTarget(ctx.Frame, CoerthanTorment, in ctx.Target, ctx.Distance, DoomSpikeLineLength, ctx.Native, ctx.Forecast))
            return HostileGcd(CoerthanTorment, in ctx.Target);

        if (ctx.ComboAction is DoomSpikeId or DraconianFuryId && ctx.Level >= SonicThrustLevel
            && ReadyOnTarget(ctx.Frame, SonicThrust, in ctx.Target, ctx.Distance, DoomSpikeLineLength, ctx.Native, ctx.Forecast))
            return HostileGcd(SonicThrust, in ctx.Target);

        if (ctx.DraconianFire && ctx.Level >= DraconianFuryLevel
            && ReadyOnTarget(ctx.Frame, DraconianFury, in ctx.Target, ctx.Distance, DoomSpikeLineLength, ctx.Native, ctx.Forecast))
            return HostileGcd(DraconianFury, in ctx.Target);

        if (ReadyOnTarget(ctx.Frame, DoomSpike, in ctx.Target, ctx.Distance, DoomSpikeLineLength, ctx.Native, ctx.Forecast))
            return HostileGcd(DoomSpike, in ctx.Target);

        return ResolverResult.NoDecision;
    }

    // 2. 近战单体 5 段交替连击收尾与樱花 DoT（含双目标补 DoT）。
    private static ResolverResult MeleeFinisher(in DragoonGcdContext ctx)
    {
        if (!ctx.MeleeReach)
            return ResolverResult.NoDecision;

        if (ctx.ComboAction is FangAndClawId or WheelingThrustId && ctx.Level >= DrakesbaneLevel
            && ReadyOnTarget(ctx.Frame, Drakesbane, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(Drakesbane, in ctx.Target);

        if (ctx.ComboAction is FullThrustId or HeavensThrustId && ctx.Level >= FangAndClawLevel
            && ReadyOnTarget(ctx.Frame, FangAndClaw, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(FangAndClaw, in ctx.Target);

        if (ctx.ComboAction is ChaosThrustId or ChaoticSpringId && ctx.Level >= WheelingThrustLevel
            && ReadyOnTarget(ctx.Frame, WheelingThrust, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(WheelingThrust, in ctx.Target);

        if (ctx.ComboAction is VorpalThrustId or LanceBarrageId && ctx.Level >= FullThrustLevel
            && ReadyOnTarget(ctx.Frame, FullThrust, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(FullThrust, in ctx.Target);

        if (ctx.ComboAction is DisembowelId or SpiralBlowId && ctx.Level >= ChaosThrustLevel)
        {
            var dotStatusId = ctx.Level >= ChaoticSpringLevel ? ChaoticSpringStatus : ChaosThrustStatus;
            var primaryDot = FrameQuery.OwnedStatusRemaining(ctx.Frame, ctx.Target.ObjectId, dotStatusId) ?? 0;
            if (ctx.AimedAt is null
                && (primaryDot > DotRefreshThresholdMs || ctx.Timeline.IsDotBlacklisted(ctx.Target.DataId))
                && ctx.FightRemainingMs >= FightEndDumpMs
                && ctx.DowntimeInMs >= 10_000
                && ctx.Policy.TryFindSecondaryDotTarget(ctx.Frame, ctx.Target.ObjectId, ctx.Level, ctx.SaveBurst,
                    DotRefreshThresholdMs, ctx.Forecast, out var secondaryTarget))
            {
                return HostileGcd(ChaosThrust, in secondaryTarget);
            }

            if (ReadyOnTarget(ctx.Frame, ChaosThrust, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
                return HostileGcd(ChaosThrust, in ctx.Target);
        }

        return ResolverResult.NoDecision;
    }

    // 3. 近战单体 2 段分支（开膛枪续龙枪/樱花 vs 贯通刺直刺）。
    private static ResolverResult MeleeBranch(in DragoonGcdContext ctx)
    {
        if (!ctx.MeleeReach || ctx.ComboAction is not (TrueThrustId or RaidenThrustId))
            return ResolverResult.NoDecision;

        if (ctx.Policy.ShouldTakeDisembowelBranch(ctx.Frame, in ctx.Target, ctx.Level, ctx.GcdMs, ctx.NowMs,
                ctx.FightRemainingMs, ctx.DowntimeInMs, ctx.SaveBurst, allowSecondaryDot: ctx.AimedAt is null, ctx.Forecast)
            && ReadyOnTarget(ctx.Frame, Disembowel, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(Disembowel, in ctx.Target);

        if (ctx.Level >= VorpalThrustLevel
            && ReadyOnTarget(ctx.Frame, VorpalThrust, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(VorpalThrust, in ctx.Target);

        return ResolverResult.NoDecision;
    }

    // 4. 近战单体起手（龙眼雷电 / 精准刺）。
    private static ResolverResult MeleeStarter(in DragoonGcdContext ctx)
    {
        if (!ctx.MeleeReach)
            return ResolverResult.NoDecision;

        if (ctx.DraconianFire && ctx.Level >= RaidenThrustLevel
            && ReadyOnTarget(ctx.Frame, RaidenThrust, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(RaidenThrust, in ctx.Target);

        if (ReadyOnTarget(ctx.Frame, TrueThrust, in ctx.Target, ctx.Distance, MeleeRange, ctx.Native, ctx.Forecast))
            return HostileGcd(TrueThrust, in ctx.Target);

        return ResolverResult.NoDecision;
    }

    // 5. 远离近战时：若主目标在 10 米内且龙枪临期则以死天枪→音速刺续龙枪。
    private static ResolverResult RangedPowerSurge(in DragoonGcdContext ctx)
    {
        var lineCheckEntry = ctx.ComboAction is DoomSpikeId or DraconianFuryId
            ? SonicThrust
            : (ctx.DraconianFire && ctx.Level >= DraconianFuryLevel ? DraconianFury : DoomSpike);

        if (ctx.AimedAt is not null
            || ctx.Frame.AoeDisabled
            || ctx.Level < SonicThrustLevel
            || !CanReach(ctx.Frame, lineCheckEntry, in ctx.Target, ctx.Distance, DoomSpikeLineLength))
        {
            return ResolverResult.NoDecision;
        }

        var powerSurgeLeft = Remaining(ctx.Frame, PowerSurgeStatus);
        if (ctx.ComboAction is DoomSpikeId or DraconianFuryId
            && ReadyOnTarget(ctx.Frame, SonicThrust, in ctx.Target, ctx.Distance, DoomSpikeLineLength, ctx.Native, ctx.Forecast))
            return HostileGcd(SonicThrust, in ctx.Target);

        var refreshBeforeGap = ctx.FightRemainingMs > 12_000 && powerSurgeLeft <= 20_000
            && (ctx.DowntimeInMs is > 0 and <= 6_000 || ctx.Policy.AllTargetsUntargetableSoon(ctx.NowMs, 6_000));
        if (powerSurgeLeft <= 5_400 || refreshBeforeGap)
        {
            if (ctx.DraconianFire && ctx.Level >= DraconianFuryLevel
                && ReadyOnTarget(ctx.Frame, DraconianFury, in ctx.Target, ctx.Distance, DoomSpikeLineLength, ctx.Native, ctx.Forecast))
                return HostileGcd(DraconianFury, in ctx.Target);

            if (ReadyOnTarget(ctx.Frame, DoomSpike, in ctx.Target, ctx.Distance, DoomSpikeLineLength, ctx.Native, ctx.Forecast))
                return HostileGcd(DoomSpike, in ctx.Target);
        }

        return ResolverResult.NoDecision;
    }

    // 6. 贯穿尖远程过渡兜底。
    private static ResolverResult PiercingTalonFallback(in DragoonGcdContext ctx) =>
        ctx.Level >= PiercingTalonLevel && ReadyOnTarget(ctx.Frame, PiercingTalon, in ctx.Target, ctx.Distance, RangedReach, ctx.Native, ctx.Forecast)
            ? HostileGcd(PiercingTalon, in ctx.Target)
            : ResolverResult.NoDecision;
}
