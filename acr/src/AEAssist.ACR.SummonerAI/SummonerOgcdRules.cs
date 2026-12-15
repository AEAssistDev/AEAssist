using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Summoner;
using static AEAssist.ACR.SummonerAI.SummonerPolicy;
using static AEAssist4.Jobs.Summoner.SummonerActions;
using static AEAssist4.Jobs.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>召唤师 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class SummonerOgcdRules
{
    /// <summary>战斗阶段 oGCD 优先级规则表。</summary>
    public static readonly PriorityRule<SummonerContext>[] Rules =
    [
        new("smn.ogcd.searing-light", SearingLightRule),
        new("smn.ogcd.demi-ogcd", DemiOgcd),
        new("smn.ogcd.searing-flash", SearingFlashRule),
        new("smn.ogcd.mountain-buster", MountainBusterRule),
        new("smn.ogcd.energy-drain", EnergyDrainOrSiphon),
        new("smn.ogcd.aetherflow-spend", AetherflowSpend),
        new("smn.ogcd.lux-solaris", LuxSolarisRule),
        new("smn.ogcd.swiftcast", SwiftcastRule),
    ];

    /// <summary>在给定单帧上下文中评估 oGCD 动作，并返回命中规则 ID。</summary>
    public static ResolverResult Evaluate(in SummonerContext ctx, out string? matchedRuleId)
    {
        if (!ctx.HasState || ctx.Frame.Encounter.InCombat != true || !ctx.HasTarget)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<SummonerContext>(Rules, in ctx, out matchedRuleId);
    }

    // 1. 灼热之光（120 秒团辅）：遵守时间轴爆发窗、停手与双召唤避让；副本残血小怪及极残血 Boss 保留。
    private static ResolverResult SearingLightRule(in SummonerContext ctx) =>
        ctx.SearingReady && !ctx.HoldLongBurst && !ctx.WaitForAllySearing && !ctx.TimelineBurstHold && !ctx.DowntimeBurstHold
        && ctx.FightRemainingMs > 8_000
        && (ctx.Gauge.SummonRemainingMs > 0 || DemiCooldown(ctx.Frame) <= 2_500 || ctx.RawSearingCd == 0)
        && (ctx.Frame.ExecutionWindow.SecondHalfOpen || ctx.Frame.ExecutionWindow.CanSubmitIdleOgcd)
            ? SelfOgcd(SearingLight, allowIdle: true)
            : ResolverResult.NoDecision;

    // 2. 亚灵神迸发与核爆 / 苏生之炎。
    private static ResolverResult DemiOgcd(in SummonerContext ctx)
    {
        if (ctx.Gauge.SummonRemainingMs <= 0)
            return ResolverResult.NoDecision;

        if (Ready(ctx.Frame, EnkindleSolarBahamut, ctx.NativeTarget))
            return Strike(EnkindleSolarBahamut);
        if (Ready(ctx.Frame, EnkindleBahamut, ctx.NativeTarget))
            return Strike(EnkindleBahamut);
        if (Ready(ctx.Frame, EnkindlePhoenix, ctx.NativeTarget))
            return Strike(EnkindlePhoenix);
        if (Ready(ctx.Frame, Sunflare, ctx.NativeTarget))
            return Strike(Sunflare);
        if (Ready(ctx.Frame, Deathflare, ctx.NativeTarget))
            return Strike(Deathflare);
        if (PickRekindleTarget(ctx.Frame, ctx.Gauge.SummonRemainingMs) is { } rekindleTarget)
            return IntentBuild.Ogcd(Rekindle.Key, target: rekindleTarget);

        return ResolverResult.NoDecision;
    }

    // 3. 灼热之闪（Lv96+）。
    private static ResolverResult SearingFlashRule(in SummonerContext ctx) =>
        Ready(ctx.Frame, SearingFlash, ctx.NativeTarget) ? Strike(SearingFlash) : ResolverResult.NoDecision;

    // 4. 山崩（泰坦奥义，即发避免被下一发黄宝石覆盖）。
    private static ResolverResult MountainBusterRule(in SummonerContext ctx) =>
        Ready(ctx.Frame, MountainBuster, ctx.NativeTarget) ? Strike(MountainBuster) : ResolverResult.NoDecision;

    // 5. 能量吸收 / 能量抽取（60 秒填充以太超流；副本残血小怪及极残血 Boss 保留）。
    private static ResolverResult EnergyDrainOrSiphon(in SummonerContext ctx)
    {
        if (ctx.Gauge.AetherflowStacks > 0 || ctx.HoldLongBurst)
            return ResolverResult.NoDecision;

        if (ctx.Hits5 >= 3 && Ready(ctx.Frame, EnergySiphon, ctx.NativeTarget))
            return Strike(EnergySiphon);
        if (Ready(ctx.Frame, EnergyDrain, ctx.NativeTarget))
            return Strike(EnergyDrain);

        return ResolverResult.NoDecision;
    }

    // 6. 以太超流消耗：坏死爆发 / 溃烂爆发 / 痛苦核爆（灼热之光临近或二段窗待发时留豆，且防能量吸收溢出）。
    private static ResolverResult AetherflowSpend(in SummonerContext ctx)
    {
        if (ctx.Gauge.AetherflowStacks <= 0)
            return ResolverResult.NoDecision;

        var searingLeft = Remaining(ctx.Frame, SearingLightStatus);
        var raidBuffLeft = ctx.Policy.GetRaidBuffRemainingMs(ctx.Frame, ctx.Target.ObjectId);
        var inBuff = searingLeft > 0 || raidBuffLeft > 0;
        var edCd = FrameQuery.Action(ctx.Frame, EnergyDrain.Key)?.CooldownRemainingMs ?? 0;
        var searingPending = !ctx.Frame.BurstDisabled
            && !ctx.HoldLongBurst
            && !ctx.DowntimeBurstHold
            && ctx.FightRemainingMs > 8_000
            && ctx.Level >= SearingLightLevel
            && (ctx.SearingCd is > 0 and <= 16_000 || (ctx.SearingReady && !ctx.WaitForAllySearing && !ctx.TimelineBurstHold));
        var shouldPool = !ctx.Frame.BurstDisabled
            && !ctx.FightEnding
            && !ctx.DowntimeImminent
            && !inBuff
            && searingPending
            && edCd > ctx.SearingCd + 3_000;

        if (shouldPool)
            return ResolverResult.NoDecision;

        var usePainflare = ctx.Level >= PainflareLevel && ctx.Hits5 >= (ctx.Level >= NecrotizeLevel ? 3 : 2);
        if (usePainflare && Ready(ctx.Frame, Painflare, ctx.NativeTarget))
            return Strike(Painflare);
        if (TryReadyResolvedAny(ctx.Frame, Fester, ctx.NativeTarget, forecast: false, out _))
            return Strike(Fester);

        return ResolverResult.NoDecision;
    }

    // 7. 日光普照（Lv100 烈日巴哈附赠群体治疗能力技，有治疗需求或临期时施放）。
    private static ResolverResult LuxSolarisRule(in SummonerContext ctx) =>
        ctx.Level >= LuxSolarisLevel && Ready(ctx.Frame, LuxSolaris)
        && (Remaining(ctx.Frame, LuxSolarisReadyStatus) is > 0 and <= 6_000 || AnyAllyInjured(ctx.Frame, LuxSolarisRadius))
            ? SelfOgcd(LuxSolaris)
            : ResolverResult.NoDecision;

    // 8. 即刻咏唱：非移动/条件安全时优先配合螺旋气流读条，移动时前瞻核验不抢占已有无损瞬发。
    private static ResolverResult SwiftcastRule(in SummonerContext ctx)
    {
        if (Remaining(ctx.Frame, SwiftcastStatus) > 0 || !Ready(ctx.Frame, Swiftcast))
            return ResolverResult.NoDecision;

        var hits8 = CircleHits(ctx.Frame, ctx.Target, UmbralFlareRadius, ctx.PresetHits8);
        var nextGcd = ctx.Policy.PickGcd(ctx.Frame, out _, ctx.Target, ctx.Hits5, hits8, forecast: true, context: ctx.CallbackContext);
        var nextGcdInstant = nextGcd.Outcome == ResolverOutcome.Execute
            && FrameQuery.Action(ctx.Frame, nextGcd.Intent.ActionKey)?.CastTimeMs is 0;

        var holdDemiForDowntime = ctx.NextDowntimeInMs is > 0 and <= DemiDowntimeHoldMs;
        var timelineHoldDemi = ctx.TimelineBurstHold
            && !ctx.Frame.BurstDisabled
            && ctx.NextAllowedBurstInMs <= 6_000;
        var hasReadyDemiForMovement = !ctx.Frame.IsProactiveAttack
            && ctx.Gauge.SummonRemainingMs <= 0
            && !holdDemiForDowntime && !timelineHoldDemi && !ctx.HoldLongBurst && ctx.FightRemainingMs > 3_000
            && SummonerGcdRules.PickDemiSummon(ctx.Frame, ctx.Level, ctx.NativeTarget, forecast: true) is not null;

        var swiftForGaruda = !ctx.Frame.HoldCasts
            && HasStatus(ctx.Frame, GarudasFavorStatus)
            && ctx.SlipstreamWindowValid
            && !hasReadyDemiForMovement
            && (FrameQuery.Action(ctx.Frame, Slipstream.Key)?.CastTimeMs ?? SlipstreamCastMs) > 0
            && Ready(ctx.Frame, Slipstream, ctx.NativeTarget, forecast: true);

        var hasReadyPrimalForMovement = ctx.Gauge.Attunement == 0 && ctx.Gauge.SummonRemainingMs <= 0
            && (TryReadyResolvedAny(ctx.Frame, SummonTopaz, ctx.NativeTarget, forecast: true, out _)
                || TryReadyResolvedAny(ctx.Frame, SummonEmerald, ctx.NativeTarget, forecast: true, out _)
                || TryReadyResolvedAny(ctx.Frame, SummonRuby, ctx.NativeTarget, forecast: true, out _));

        var hasReadyInstantForMovement = nextGcdInstant
            || ctx.Gauge.SummonRemainingMs > 0
            || (Remaining(ctx.Frame, FurtherRuinStatus) > 0 && Ready(ctx.Frame, RuinIV, ctx.NativeTarget, forecast: true))
            || (ctx.Gauge.Attunement > 0 && ctx.Gauge.AttunementType is SummonerAttunement.Titan or SummonerAttunement.Garuda)
            || SummonerGcdRules.CanUseCrimsonCyclone(ctx.Frame, ctx.Target, ctx.Gauge, ctx.NativeTarget, forecast: true, ctx.Moving, ctx.CallbackContext)
            || (Ready(ctx.Frame, CrimsonStrike, ctx.NativeTarget, forecast: true) && CanReachMelee(ctx.Frame, ctx.Target))
            || hasReadyDemiForMovement
            || hasReadyPrimalForMovement
            || (FrameQuery.Action(ctx.Frame, Ruin.Key)?.CastTimeMs is 0
                && TryReadyResolvedAny(ctx.Frame, Ruin, ctx.NativeTarget, forecast: true, out _));

        var hasCastableGcdWithSwift = (ctx.SlipstreamWindowValid && Ready(ctx.Frame, Slipstream, ctx.NativeTarget, forecast: true))
            || (ctx.Gauge.Attunement > 0 && ctx.Gauge.AttunementType == SummonerAttunement.Ifrit
                && SummonerGcdRules.PickAttunedGemGcd(ctx.Frame, ctx.Level, SummonerAttunement.Ifrit, ctx.Hits5, cannotHardcast: false, swift: true, ctx.NativeTarget, forecast: true) is not null)
            || TryReadyResolvedAny(ctx.Frame, Outburst, ctx.NativeTarget, forecast: true, out _)
            || TryReadyResolvedAny(ctx.Frame, Ruin, ctx.NativeTarget, forecast: true, out _);

        var movingWithoutInstant = ctx.Moving
            && !hasReadyInstantForMovement
            && hasCastableGcdWithSwift
            && !(ctx.Pack.IsDungeonTrash && ctx.SaveBurst && ctx.Pack.IsDyingPack())
            && !ctx.HoldDyingBossBurst;

        return swiftForGaruda || movingWithoutInstant
            ? SelfOgcd(Swiftcast, allowIdle: movingWithoutInstant)
            : ResolverResult.NoDecision;
    }

    private static ActionTarget? PickRekindleTarget(ICombatFrame frame, long summonRemainingMs)
    {
        if (!Ready(frame, Rekindle))
            return null;

        PartyMemberSnapshot? lowest = null;
        var lowestPct = int.MaxValue;
        foreach (ref readonly var ally in frame.Party.Span)
        {
            if (ally.ObjectId == 0 || ally.IsDead == true)
                continue;
            if (ally.ObjectId != frame.Player.ObjectId
                && !TargetQuery.CanReach(frame, Rekindle.Key, ally.ObjectId,
                    ally.PositionYalms is null || FrameQuery.HitboxDistanceYalms(frame.Player, ally) is <= SupportRange))
                continue;
            var pct = FrameQuery.HpPercent(ally) ?? 100;
            if (pct < lowestPct)
            {
                lowestPct = pct;
                lowest = ally;
            }
        }

        if (lowest is { } allyTarget && lowestPct < 95)
        {
            return allyTarget.ObjectId == frame.Player.ObjectId
                ? ActionTarget.Self
                : ActionTarget.ForObjectId(allyTarget.ObjectId);
        }

        // 不死鸟即将结束时即使全员满血也及时消耗苏生之炎，避免浪费治疗/护盾效果。
        if (summonRemainingMs <= 6_000)
        {
            return lowest is { ObjectId: var id } && id != frame.Player.ObjectId
                ? ActionTarget.ForObjectId(id)
                : ActionTarget.Self;
        }

        return null;
    }

    private static bool AnyAllyInjured(ICombatFrame frame, float radius)
    {
        if (FrameQuery.HpPercent(frame.Player) is < 95)
            return true;
        foreach (ref readonly var ally in frame.Party.Span)
        {
            if (ally.ObjectId == 0 || ally.IsDead == true)
                continue;
            if (FrameQuery.HpPercent(ally) is < 95
                && (ally.PositionYalms is null || FrameQuery.HitboxDistanceYalms(frame.Player, ally) <= radius))
                return true;
        }
        return false;
    }
}
