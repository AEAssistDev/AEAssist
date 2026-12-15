using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.BlackMage.BlackMageActions;
using static AEAssist4.Jobs.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>黑魔法师 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class BlackMageGcdRules
{
    private const long ThunderRefreshMs = 4_500;
    private const long PolyglotOvercapWindowMs = 6_000;
    private const long MoveThunderMaxRemainingMs = 12_000;
    private const uint UnattributedFireIIISafeMp = 4_000;

    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    public static readonly PriorityRule<BlackMageContext>[] Rules =
    [
        new("blm.gcd.precombat", Precombat),
        new("blm.gcd.umbral-soul-no-target", UmbralSoulNoTarget),
        new("blm.gcd.polyglot", Polyglot),
        new("blm.gcd.thunder", Thunder),
        new("blm.gcd.aoe", Aoe),
        new("blm.gcd.cleave-fire", CleaveFire),
        new("blm.gcd.single-fire", SingleFire),
        new("blm.gcd.single-ice", SingleIce),
        new("blm.gcd.unattributed", Unattributed),
        new("blm.gcd.movement-fallback", MovementFallback),
    ];

    /// <summary>按优先级链评估黑魔法师 GCD 动作，并输出命中的稳定规则标识。</summary>
    public static ResolverResult Evaluate(in BlackMageContext ctx, out string? matchedRuleId)
    {
        if (!ctx.Forecast && !ctx.Frame.ExecutionWindow.CanSubmitGcd)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        return PriorityChain.Evaluate<BlackMageContext>(Rules, in ctx, out matchedRuleId);
    }

    // 0. 脱战且非主动攻击：按目标进战状态执行开怪前衔接 GCD。
    private static ResolverResult Precombat(in BlackMageContext ctx)
    {
        if (!ctx.IsPrecombatGcd)
            return ResolverResult.NoDecision;

        var frame = ctx.Frame;
        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
            return ResolverResult.NoDecision;

        if (!BlackMagePolicy.TryAttackTarget(frame, null, out var target, out var native) || target.InCombat != true)
            return ResolverResult.NoDecision;

        var level = ctx.Level;
        var gauge = ctx.Gauge;
        var hits = BlackMagePolicy.CircleHits(frame, target, null);
        var aoe = hits >= 3 && level >= BlizzardIILevel;
        var cleave2 = hits >= 2;
        var cannotHardcast = ctx.CannotHardcast;
        var mp = ctx.Mp;
        var instantReady = ctx.InstantReady;
        var firestarter = ctx.Firestarter;
        var thunderhead = ctx.Thunderhead;
        var dotBlacklisted = ctx.Policy.RefreshTimeline().IsDotBlacklisted(target.DataId);
        var worldMaxCastTimeMs = ctx.WorldMaxCastTimeMs;
        var castConstrained = cannotHardcast || worldMaxCastTimeMs is not null;

        if (gauge.InAstralFire)
        {
            if (thunderhead && !dotBlacklisted && BlackMagePolicy.ThunderFor(level, hits) is { } thunderAction
                && BlackMagePolicy.Ready(frame, thunderAction, native, ctx.Forecast))
                return Hit(thunderAction);

            if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap
                && CanCastPrecombat(frame, FlareStar, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(FlareStar);
            if ((aoe || (cleave2 && level >= FlareStarLevel)) && level >= FlareLevel && mp >= FlareMinMp
                && CanCastPrecombat(frame, Flare, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(Flare);
            if (gauge.PolyglotStacks > 0 && BlackMagePolicy.PolyglotFor(level, cleave2) is { } poly
                && CanCastPrecombat(frame, poly, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(poly);
            if (level >= FireIVLevel && mp >= (gauge.UmbralHearts > 0 ? FireIVMpCost : FireIVMpCost * 2)
                && CanCastPrecombat(frame, FireIV, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(FireIV);
            if (level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost
                && BlackMagePolicy.Ready(frame, Paradox, native, ctx.Forecast))
                return Hit(Paradox);
            if (level >= DespairLevel && mp >= DespairMinMp
                && CanCastPrecombat(frame, Despair, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(Despair);
            if (level < FireIVLevel && mp >= FireMpCost * 2
                && CanCastPrecombat(frame, Fire, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(Fire);
            if (aoe)
            {
                if (level >= HighBlizzardIILevel
                    && CanCastPrecombat(frame, HighBlizzardII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                    return Hit(HighBlizzardII);
                if (level < HighBlizzardIILevel
                    && CanCastPrecombat(frame, BlizzardII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                    return Hit(BlizzardII);
            }
            if (!aoe || level < BlizzardIILevel)
            {
                if (level >= BlizzardIIILevel
                    && CanCastPrecombat(frame, BlizzardIII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                    return Hit(BlizzardIII);
                if (level < BlizzardIIILevel
                    && CanCastPrecombat(frame, Blizzard, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                    return Hit(Blizzard);
            }
            return ResolverResult.NoDecision;
        }

        if (gauge.InUmbralIce)
        {
            if (thunderhead && !dotBlacklisted && BlackMagePolicy.ThunderFor(level, hits) is { } thunderAction
                && BlackMagePolicy.Ready(frame, thunderAction, native, ctx.Forecast))
                return Hit(thunderAction);

            var iceReady = gauge.UmbralIceStacks >= ElementStackCap
                && (level < BlizzardIVLevel || gauge.UmbralHearts >= UmbralHeartCap)
                && mp >= 9_000;
            var transposePending = ctx.Policy.IsTransposeEffectPending(frame, level, in gauge, iceMpPending: false);
            if (transposePending)
                return ResolverResult.NoDecision;

            var shouldAoETranspose = iceReady
                && ((aoe && level >= FlareLevel) || (cleave2 && !aoe && level >= FlareStarLevel))
                && level >= TransposeLevel && BlackMagePolicy.Ready(frame, Transpose);

            if (!iceReady)
            {
                if (cannotHardcast && !instantReady && level >= UmbralSoulLevel && BlackMagePolicy.Ready(frame, UmbralSoul, forecast: ctx.Forecast))
                    return SelfGcd(UmbralSoul);
                if (aoe)
                {
                    if (gauge.UmbralIceStacks < ElementStackCap && gauge.UmbralHearts >= UmbralHeartCap && mp >= 9_000)
                    {
                        if (level >= HighBlizzardIILevel
                            && CanCastPrecombat(frame, HighBlizzardII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                            return Hit(HighBlizzardII);
                        if (level < HighBlizzardIILevel
                            && CanCastPrecombat(frame, BlizzardII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                            return Hit(BlizzardII);
                    }
                    if (level >= FreezeLevel
                        && CanCastPrecombat(frame, Freeze, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(Freeze);
                }
                if (!aoe)
                {
                    if (level >= BlizzardIVLevel
                        && (gauge.UmbralHearts < UmbralHeartCap || mp < 9_000)
                        && CanCastPrecombat(frame, BlizzardIV, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(BlizzardIV);
                    if (gauge.UmbralIceStacks < ElementStackCap && level >= BlizzardIIILevel
                        && CanCastPrecombat(frame, BlizzardIII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(BlizzardIII);
                }
                if (!cannotHardcast && worldMaxCastTimeMs is not null && !instantReady
                    && level >= UmbralSoulLevel && BlackMagePolicy.Ready(frame, UmbralSoul, forecast: ctx.Forecast))
                    return SelfGcd(UmbralSoul);
            }
            else
            {
                if (aoe)
                {
                    if (shouldAoETranspose)
                        return ResolverResult.NoDecision;
                    if (level >= HighFireIILevel
                        && CanCastPrecombat(frame, HighFireII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(HighFireII);
                    if (level < HighFireIILevel && level >= FireIILevel
                        && CanCastPrecombat(frame, FireII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(FireII);
                    if (gauge.PolyglotStacks > 0 && BlackMagePolicy.PolyglotFor(level, true) is { } aoePoly
                        && CanCastPrecombat(frame, aoePoly, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(aoePoly);
                }
                else
                {
                    if (cleave2 && shouldAoETranspose)
                        return ResolverResult.NoDecision;
                    if (level >= ParadoxLevel && gauge.IsParadoxActive
                        && !(cleave2 && level >= FlareStarLevel && shouldAoETranspose)
                        && BlackMagePolicy.Ready(frame, Paradox, native, ctx.Forecast))
                        return Hit(Paradox);
                    if (level >= FireIIILevel
                        && CanCastPrecombat(frame, FireIII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(FireIII);
                    if (level < FireIIILevel && level >= FireLevel
                        && CanCastPrecombat(frame, Fire, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                        return Hit(Fire);
                }
            }

            if (castConstrained && gauge.PolyglotStacks > 0 && BlackMagePolicy.PolyglotFor(level, cleave2) is { } movePoly
                && CanCastPrecombat(frame, movePoly, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(movePoly);
            if (castConstrained && level >= ParadoxLevel && gauge.IsParadoxActive
                && BlackMagePolicy.Ready(frame, Paradox, native, ctx.Forecast))
                return Hit(Paradox);
            return ResolverResult.NoDecision;
        }

        if (aoe)
        {
            if (level >= HighFireIILevel && mp >= FireIIMpCost * 2
                && CanCastPrecombat(frame, HighFireII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(HighFireII);
            if (level < HighFireIILevel && level >= FireIILevel && mp >= FireIIMpCost * 2
                && CanCastPrecombat(frame, FireII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(FireII);
            if (level >= HighBlizzardIILevel
                && CanCastPrecombat(frame, HighBlizzardII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(HighBlizzardII);
            if (level < HighBlizzardIILevel
                && CanCastPrecombat(frame, BlizzardII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
                return Hit(BlizzardII);
        }

        if (level >= FireIIILevel && (mp >= UnattributedFireIIISafeMp || firestarter)
            && CanCastPrecombat(frame, FireIII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
            return Hit(FireIII);
        if (level >= BlizzardIIILevel
            && CanCastPrecombat(frame, BlizzardIII, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
            return Hit(BlizzardIII);
        if (level < FireIIILevel && level >= FireLevel && mp >= FireMpCost * 2
            && CanCastPrecombat(frame, Fire, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
            return Hit(Fire);
        if (level < BlizzardIIILevel
            && CanCastPrecombat(frame, Blizzard, native, ctx.Forecast, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs))
            return Hit(Blizzard);

        var unattributedAwaitingInstant = castConstrained && !instantReady
            && ((level >= SwiftcastLevel && BlackMagePolicy.Ready(frame, Swiftcast))
                || (level >= TriplecastLevel && BlackMagePolicy.Ready(frame, Triplecast)));
        if (castConstrained && !unattributedAwaitingInstant
            && level >= ScatheLevel && mp >= ScatheMpCost && BlackMagePolicy.Ready(frame, Scathe, native, ctx.Forecast))
            return Hit(Scathe);
        return ResolverResult.NoDecision;
    }

    // 0.5. 无可达攻击目标但处于灵极冰：补充灵极冰/灵极心/魔力（灵极魂）。
    private static ResolverResult UmbralSoulNoTarget(in BlackMageContext ctx)
    {
        if (ctx.IsPrecombatGcd || ctx.HasTarget)
            return ResolverResult.NoDecision;

        if (ctx.Gauge.InUmbralIce && ctx.Level >= UmbralSoulLevel
            && (ctx.Gauge.UmbralIceStacks < ElementStackCap
                || (ctx.Level >= BlizzardIVLevel && ctx.Gauge.UmbralHearts < UmbralHeartCap)
                || ctx.Mp < MaxMp)
            && ctx.CanUseSelf(UmbralSoul))
        {
            return SelfGcd(UmbralSoul);
        }

        return ResolverResult.NoDecision;
    }

    // 1. 通晓防溢出、爆发倾泻与高血量小怪泄栈（Lv80+ 异言与秽浊均为瞬发）。
    private static ResolverResult Polyglot(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget || ctx.Gauge.PolyglotStacks <= 0 || ctx.PolyglotAction is not { } spendPoly)
            return ResolverResult.NoDecision;

        var gauge = ctx.Gauge;
        var maxPoly = ctx.MaxPolyglot;
        var polyOvercapping = maxPoly > 0 && gauge.PolyglotStacks >= maxPoly
            && gauge.EnochianRemainingMs is > 0 and <= PolyglotOvercapWindowMs;
        var ampSoon = ctx.Level >= AmplifierLevel
            && (FrameQuery.Action(ctx.Frame, Amplifier.Key)?.CooldownRemainingMs ?? long.MaxValue) <= 5_000;
        var ampOvercap = maxPoly > 0 && ampSoon
            && (gauge.PolyglotStacks >= maxPoly
                || (gauge.PolyglotStacks >= maxPoly - 1 && gauge.EnochianRemainingMs is > 0 and <= PolyglotOvercapWindowMs))
            && !(ctx.IsDungeonTrash && ctx.SaveBurst && ctx.PackDying);
        var dumpForBuff = ctx.InHighBuff
            && !(ctx.Level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && ctx.FightRemainingMs <= 4_500)
            && !(ctx.IsDungeonTrash && ctx.SaveBurst && ctx.PackDying);
        var dumpForEnd = ctx.FightRemainingMs <= 6_000
            || (ctx.FightEnding && gauge.PolyglotStacks > 0 && (!gauge.InAstralFire || ctx.Mp < FireIVMpCost));
        var holdPolyForImminentFlareStar = ctx.Level >= FlareStarLevel
            && gauge.AstralSoulStacks >= AstralSoulCap
            && gauge.InAstralFire
            && ctx.CanCast(FlareStar);
        var dumpForDowntime = ctx.GcdDowntimeImminent
            && ((maxPoly > 0 && gauge.PolyglotStacks >= maxPoly)
                || (ctx.UsingWorldDowntime && gauge.PolyglotStacks > 0 && !holdPolyForImminentFlareStar));
        var dumpForAoeTrash = ctx.IsDungeonTrash && ctx.Aoe && ctx.HasHealthyPack && gauge.PolyglotStacks >= 2;

        return (polyOvercapping || ampOvercap || dumpForBuff || dumpForEnd || dumpForDowntime || dumpForAoeTrash)
            && ctx.CanCast(spendPoly)
            ? Hit(spendPoly)
            : ResolverResult.NoDecision;
    }

    // 2. 云砧雷系 DoT 维护：遵守时间轴 DoT 黑名单、最短存活窗口与副本残血小怪跳过。
    private static ResolverResult Thunder(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget
            || !ctx.Thunderhead
            || ctx.DotBlacklisted
            || ctx.SkipDotForDyingTrash
            || ctx.ThunderAction is not { } thunderAction
            || !ctx.CanUse(thunderAction))
        {
            return ResolverResult.NoDecision;
        }

        var minSurviveMs = ctx.CircleHits >= 2 && ctx.Level >= ThunderIVLevel ? 11_000L : 9_000L;
        return ctx.DotRemainingMs <= ThunderRefreshMs && ctx.TargetAliveMs >= minSurviveMs
            ? Hit(thunderAction)
            : ResolverResult.NoDecision;
    }

    // 3. 3+ 目标群体循环（高冰冻 -> 星灵移位 -> 核爆 -> 核爆 -> 耀星）。
    private static ResolverResult Aoe(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget || !ctx.Aoe)
            return ResolverResult.NoDecision;

        var level = ctx.Level;
        var gauge = ctx.Gauge;
        var mp = ctx.Mp;

        if (gauge.InAstralFire)
        {
            if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && ctx.CanCast(FlareStar))
                return Hit(FlareStar);
            if (level >= FlareLevel && mp >= FlareMinMp && ctx.CanCast(Flare))
                return Hit(Flare);
            if (level < FlareLevel && level >= FireIILevel && mp >= FireIIMpCost * 2 && ctx.CanCast(FireII))
                return Hit(FireII);
            if (level >= HighBlizzardIILevel && ctx.CanCast(HighBlizzardII))
                return ctx.ShouldWaitForManafont ? ResolverResult.NoDecision : Hit(HighBlizzardII);
            if (level < HighBlizzardIILevel && ctx.CanCast(BlizzardII))
                return ctx.ShouldWaitForManafont ? ResolverResult.NoDecision : Hit(BlizzardII);
            return ResolverResult.NoDecision;
        }

        if (gauge.InUmbralIce)
        {
            if (!ctx.IceReadyToLeave)
            {
                if (gauge.UmbralIceStacks < ElementStackCap && gauge.UmbralHearts >= UmbralHeartCap && mp >= 9_000)
                {
                    if (level >= HighBlizzardIILevel && ctx.CanCast(HighBlizzardII))
                        return Hit(HighBlizzardII);
                    if (level < HighBlizzardIILevel && ctx.CanCast(BlizzardII))
                        return Hit(BlizzardII);
                }
                if (level >= FreezeLevel && ctx.CanCast(Freeze))
                    return Hit(Freeze);
                if (level < FreezeLevel && mp < 9_000 && ctx.CanCast(BlizzardII))
                    return Hit(BlizzardII);
            }

            if (ctx.IceReadyToLeave || ctx.FightEnding || ctx.GcdDowntimeImminent || ctx.TransposePending)
            {
                if (ctx.ShouldAoETranspose || ctx.TransposePending)
                {
                    if (ctx.Forecast)
                    {
                        return ctx.CanUse(Flare)
                            ? Hit(Flare)
                            : (level >= HighFireIILevel && ctx.CanCast(HighFireII)
                                ? Hit(HighFireII)
                                : ResolverResult.NoDecision);
                    }
                    return ResolverResult.NoDecision;
                }
                if (level >= HighFireIILevel && ctx.CanCast(HighFireII))
                    return Hit(HighFireII);
                if (level < HighFireIILevel && level >= FireIILevel && ctx.CanCast(FireII))
                    return Hit(FireII);
            }
            return ResolverResult.NoDecision;
        }

        if (level >= HighFireIILevel && mp >= FireIIMpCost * 2 && ctx.CanCast(HighFireII))
            return Hit(HighFireII);
        if (level >= HighBlizzardIILevel && ctx.CanCast(HighBlizzardII))
            return Hit(HighBlizzardII);
        if (level < HighFireIILevel && level >= FireIILevel && mp >= FireIIMpCost * 2 && ctx.CanCast(FireII))
            return Hit(FireII);
        if (level < HighBlizzardIILevel && ctx.CanCast(BlizzardII))
            return Hit(BlizzardII);
        return ResolverResult.NoDecision;
    }

    // 4. 2 目标顺劈在星极火优先双核爆 + 耀星（高于单目标炽炎）。
    private static ResolverResult CleaveFire(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget || !ctx.Cleave2 || ctx.Aoe || !ctx.Gauge.InAstralFire || ctx.Level < FlareStarLevel)
            return ResolverResult.NoDecision;

        if (ctx.Gauge.AstralSoulStacks >= AstralSoulCap && ctx.CanCast(FlareStar))
            return Hit(FlareStar);
        if (ctx.Mp >= FlareMinMp && ctx.Gauge.AstralSoulStacks < AstralSoulCap && ctx.CanCast(Flare))
            return Hit(Flare);

        return ResolverResult.NoDecision;
    }

    // 5. 单体星极火阶段。
    private static ResolverResult SingleFire(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget || (ctx.Aoe && ctx.Level >= FireIILevel) || !ctx.Gauge.InAstralFire)
            return ResolverResult.NoDecision;

        var level = ctx.Level;
        var gauge = ctx.Gauge;
        var mp = ctx.Mp;

        if (level >= FlareStarLevel && gauge.AstralSoulStacks >= AstralSoulCap && ctx.CanCast(FlareStar))
            return Hit(FlareStar);

        if (ctx.Firestarter && mp >= DespairMinMp && gauge.AstralFireStacks < ElementStackCap
            && level >= FireIIILevel && ctx.CanUse(FireIII))
            return Hit(FireIII);

        if (level >= FireIVLevel)
        {
            if ((ctx.FightRemainingMs <= 2_600 || (ctx.UsingWorldDowntime && ctx.NextDowntimeInMs <= 2_600))
                && level >= DespairLevel && level >= FlareStarLevel && mp >= DespairMinMp
                && ctx.CanCast(Despair))
                return Hit(Despair);

            if ((!ctx.CannotHardcast || ctx.InstantReady) && !(ctx.Cleave2 && !ctx.Aoe && level >= FlareStarLevel)
                && level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost
                && (level < FlareStarLevel
                    || (gauge.AstralSoulStacks == 0 && gauge.UmbralHearts == 0 && mp <= 3_200)
                    || mp < ctx.NextFireIVCost)
                && ctx.CanUse(Paradox))
                return Hit(Paradox);

            if (mp >= ctx.NextFireIVCost && (level < FlareStarLevel || gauge.AstralSoulStacks < AstralSoulCap)
                && ctx.CanCast(FireIV))
                return Hit(FireIV);

            if ((!ctx.CannotHardcast || ctx.InstantReady) && !(ctx.Cleave2 && !ctx.Aoe && level >= FlareStarLevel)
                && level >= ParadoxLevel && gauge.IsParadoxActive && mp >= ParadoxAfMpCost && ctx.CanUse(Paradox))
                return Hit(Paradox);

            if (!ctx.PreserveFireMp && level >= DespairLevel && mp >= DespairMinMp && ctx.CanCast(Despair))
                return Hit(Despair);

            if (level < DespairLevel && mp >= FireMpCost * 2 && ctx.CanCast(Fire))
                return Hit(Fire);
        }
        else
        {
            if (ctx.Firestarter && level >= FireIIILevel && ctx.CanUse(FireIII))
                return Hit(FireIII);
            if (mp >= FireMpCost * 2 && ctx.CanCast(Fire))
                return Hit(Fire);
        }

        if (level >= BlizzardIIILevel && ctx.CanCast(BlizzardIII))
            return ctx.ShouldWaitForManafont ? ResolverResult.NoDecision : Hit(BlizzardIII);
        if (level < BlizzardIIILevel && ctx.CanCast(Blizzard))
            return ctx.ShouldWaitForManafont ? ResolverResult.NoDecision : Hit(Blizzard);

        return ResolverResult.NoDecision;
    }

    // 6. 单体/2目标灵极冰阶段。
    private static ResolverResult SingleIce(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget || (ctx.Aoe && ctx.Level >= FireIILevel) || !ctx.Gauge.InUmbralIce)
            return ResolverResult.NoDecision;

        var level = ctx.Level;
        var gauge = ctx.Gauge;
        var mp = ctx.Mp;

        if (ctx.TransposePending)
        {
            if (ctx.Forecast)
            {
                if (ctx.Cleave2 && level >= FlareStarLevel && ctx.CanUse(Flare))
                    return Hit(Flare);
                if (ctx.Firestarter && level >= FireIIILevel && ctx.CanUse(FireIII))
                    return Hit(FireIII);
                if (level < FireIIILevel && level >= FireLevel && ctx.CanUse(Fire))
                    return Hit(Fire);
            }
            return ResolverResult.NoDecision;
        }

        if (!ctx.IceReadyToLeave)
        {
            if (level >= BlizzardIVLevel)
            {
                if ((gauge.UmbralHearts < UmbralHeartCap || (!ctx.IceMpPending && mp < 9_000)) && ctx.CanCast(BlizzardIV))
                    return Hit(BlizzardIV);
                if (gauge.UmbralIceStacks < ElementStackCap && ctx.CanCast(BlizzardIII))
                    return Hit(BlizzardIII);
            }
            else
            {
                if (gauge.UmbralIceStacks < ElementStackCap && level >= BlizzardIIILevel && ctx.CanCast(BlizzardIII))
                    return Hit(BlizzardIII);
                if (mp < 9_000 && ctx.CanCast(Blizzard))
                    return Hit(Blizzard);
            }
        }

        if (level >= ParadoxLevel && gauge.IsParadoxActive
            && !(ctx.Cleave2 && level >= FlareStarLevel && ctx.ShouldAoETranspose)
            && ctx.CanUse(Paradox))
            return Hit(Paradox);

        if (ctx.IceReadyToLeave || ctx.FightEnding || ctx.GcdDowntimeImminent)
        {
            if (ctx.Cleave2 && ctx.ShouldAoETranspose)
                return ctx.Forecast && ctx.CanUse(Flare) ? Hit(Flare) : ResolverResult.NoDecision;

            if (level >= FireIIILevel && (ctx.Firestarter || !ctx.CannotHardcast || ctx.InstantReady) && ctx.CanCast(FireIII))
                return Hit(FireIII);
            if (level < FireIIILevel && level >= FireLevel && ctx.CanCast(Fire))
                return Hit(Fire);
        }

        if (level < BlizzardIIILevel && ctx.CanCast(Blizzard))
            return Hit(Blizzard);

        return ResolverResult.NoDecision;
    }

    // 7. 无属性起手回补。
    private static ResolverResult Unattributed(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget
            || ((!ctx.Aoe || ctx.Level < FireIILevel) && (ctx.Gauge.InAstralFire || ctx.Gauge.InUmbralIce))
            || IsHoldingForOgcdTransition(in ctx))
        {
            return ResolverResult.NoDecision;
        }

        if (ctx.Level >= FireIIILevel && ctx.Mp >= UnattributedFireIIISafeMp && ctx.CanCast(FireIII))
            return Hit(FireIII);
        if (ctx.Level >= BlizzardIIILevel && ctx.CanCast(BlizzardIII))
            return Hit(BlizzardIII);
        if (ctx.Level < FireIIILevel && ctx.Level >= FireLevel && ctx.Mp >= FireMpCost * 2 && ctx.CanCast(Fire))
            return Hit(Fire);
        if (ctx.Level < BlizzardIIILevel && ctx.CanCast(Blizzard))
            return Hit(Blizzard);

        return ResolverResult.NoDecision;
    }

    // 8. 移动、禁读条或世界读条受限兜底：顺延消耗通晓、悖论、AF3 云砧、火苗、云砧、灵极魂与崩溃。
    private static ResolverResult MovementFallback(in BlackMageContext ctx)
    {
        if (!ctx.HasCombatTarget
            || (!ctx.CannotHardcast && ctx.CastLimitMs is null)
            || IsHoldingForOgcdTransition(in ctx))
        {
            return ResolverResult.NoDecision;
        }

        var level = ctx.Level;
        var gauge = ctx.Gauge;
        var mp = ctx.Mp;

        if (gauge.PolyglotStacks > 0 && ctx.PolyglotAction is { } movePoly && ctx.CanCast(movePoly))
            return Hit(movePoly);
        if (level >= ParadoxLevel && gauge.IsParadoxActive && (!gauge.InAstralFire || mp >= ParadoxAfMpCost)
            && ctx.CanUse(Paradox))
            return Hit(Paradox);
        if (gauge.InAstralFire && gauge.AstralFireStacks >= ElementStackCap
            && ctx.Thunderhead && !ctx.DotBlacklisted && !ctx.SkipDotForDyingTrash
            && ctx.DotRemainingMs <= MoveThunderMaxRemainingMs
            && ctx.ThunderAction is { } afMoveThunder && ctx.CanUse(afMoveThunder))
            return Hit(afMoveThunder);
        if (ctx.Firestarter && level >= FireIIILevel
            && !(gauge.InUmbralIce && !ctx.IceReadyToLeave)
            && !(gauge.InAstralFire && mp < DespairMinMp)
            && ctx.CanUse(FireIII))
            return Hit(FireIII);
        if (ctx.Thunderhead && !ctx.DotBlacklisted && !ctx.SkipDotForDyingTrash
            && ctx.DotRemainingMs <= MoveThunderMaxRemainingMs
            && ctx.ThunderAction is { } moveThunder && ctx.CanUse(moveThunder))
            return Hit(moveThunder);
        if (gauge.InUmbralIce && !ctx.IceReadyToLeave && level >= UmbralSoulLevel && ctx.CanUseSelf(UmbralSoul))
            return SelfGcd(UmbralSoul);

        var unattributedAwaitingInstant = !gauge.InAstralFire && !gauge.InUmbralIce && !ctx.InstantReady
            && ((level >= SwiftcastLevel && ctx.Ready(Swiftcast))
                || (level >= TriplecastLevel && ctx.Ready(Triplecast)));
        if (!ctx.PreserveFireMp && !(gauge.InUmbralIce && !ctx.IceReadyToLeave)
            && !unattributedAwaitingInstant
            && level >= ScatheLevel && mp >= ScatheMpCost && ctx.CanUse(Scathe))
            return Hit(Scathe);

        return ResolverResult.NoDecision;
    }

    private static bool IsHoldingForOgcdTransition(in BlackMageContext ctx)
    {
        if (ctx.Aoe)
        {
            if (ctx.Gauge.InAstralFire
                && ctx.ShouldWaitForManafont
                && ((ctx.Level >= HighBlizzardIILevel && ctx.CanCast(HighBlizzardII))
                    || (ctx.Level < HighBlizzardIILevel && ctx.CanCast(BlizzardII))))
                return true;

            if (ctx.Gauge.InUmbralIce
                && (ctx.IceReadyToLeave || ctx.FightEnding || ctx.GcdDowntimeImminent || ctx.TransposePending)
                && (ctx.ShouldAoETranspose || ctx.TransposePending))
                return true;
        }

        if (!ctx.Aoe || ctx.Level < FireIILevel)
        {
            if (ctx.Gauge.InAstralFire
                && ctx.ShouldWaitForManafont
                && ((ctx.Level >= BlizzardIIILevel && ctx.CanCast(BlizzardIII))
                    || (ctx.Level < BlizzardIIILevel && ctx.CanCast(Blizzard))))
                return true;

            if (ctx.Gauge.InUmbralIce
                && (ctx.TransposePending
                    || ((ctx.IceReadyToLeave || ctx.FightEnding || ctx.GcdDowntimeImminent)
                        && ctx.Cleave2 && ctx.ShouldAoETranspose)))
                return true;
        }

        return false;
    }

    private static bool CanCastPrecombat(
        ICombatFrame frame,
        ActionCatalogEntry spell,
        ulong? native,
        bool forecast,
        bool cannotHardcast,
        bool instantReady,
        bool firestarter,
        long? worldMaxCastTimeMs) =>
        BlackMagePolicy.Ready(frame, spell, native, forecast)
        && BlackMageContext.IsCastAllowed(frame, spell, cannotHardcast, instantReady, firestarter, worldMaxCastTimeMs);

    private static ResolverResult SelfGcd(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key, ActionTarget.Self);
    private static ResolverResult Hit(ActionCatalogEntry action) => IntentBuild.Gcd(action.Key);
}
