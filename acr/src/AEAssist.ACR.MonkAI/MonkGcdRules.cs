using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Monk;
using static AEAssist4.Jobs.Monk.MonkActions;
using static AEAssist4.Jobs.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>武僧 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class MonkGcdRules
{
    private const long ProcMarginMs = 250;

    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    public static readonly PriorityRule<MonkGcdContext>[] Rules =
    [
        new("mnk.gcd.blitz", GcdBlitz),
        new("mnk.gcd.six-sided-star", GcdSixSidedStar),
        new("mnk.gcd.urgent-reply", GcdUrgentReply),
        new("mnk.gcd.perfect-balance", GcdPerfectBalance),
        new("mnk.gcd.reply", GcdReply),
        new("mnk.gcd.aoe-combo", GcdAoeCombo),
        new("mnk.gcd.single-combo", GcdSingleCombo),
        new("mnk.gcd.downtime-fallback", GcdDowntimeFallback),
    ];

    /// <summary>按优先级链求值武僧 GCD 动作并输出命中规则标识。</summary>
    public static ResolverResult Evaluate(in MonkGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<MonkGcdContext>(Rules, in ctx, out matchedRuleId);

    // 1. 必杀技（三枚兽形查克拉已集齐）
    private static ResolverResult GcdBlitz(in MonkGcdContext ctx) =>
        ctx.Policy.TryPickBlitz(
            ctx.Frame,
            ctx.Level,
            ctx.Gauge,
            ctx.Target,
            ctx.WithinMeleeRange,
            ctx.Hits,
            ctx.Forecast,
            out var blitzAction,
            out var blitzTarget)
            ? IntentBuild.Gcd(blitzAction.Key, blitzTarget)
            : ResolverResult.NoDecision;

    // 2. 六合星导脚（终战或停手前最后一拍高威收尾）
    private static ResolverResult GcdSixSidedStar(in MonkGcdContext ctx)
    {
        if (ctx.FinalGcdBeforeEndOrDowntime
            && ctx.Level >= SixSidedStarLevel
            && MonkPolicy.ReadyOnTarget(ctx.Frame, SixSidedStar, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast))
        {
            return IntentBuild.Gcd(SixSidedStar.Key, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 3. 临期 100 级爆发回应战技（震脚期间、释放后 1s 内及未打必杀技前防覆盖保护）
    private static ResolverResult GcdUrgentReply(in MonkGcdContext ctx)
    {
        if (ctx.FiresReplyLeft > 0
            && !ctx.ProtectPerfectBalance
            && (ctx.FiresReplyLeft <= 2 * ctx.GcdMs + ProcMarginMs || ctx.DumpSoon || !ctx.MeleeReachable)
            && MonkPolicy.ReadyOnTarget(ctx.Frame, FiresReply, ctx.Target, ctx.Distance is <= FiresReplyRange, ctx.Forecast))
        {
            return IntentBuild.Gcd(FiresReply.Key, ctx.Hostile);
        }

        if (ctx.WindsReplyLeft > 0
            && !ctx.ProtectPerfectBalance
            && (ctx.WindsReplyLeft <= 2 * ctx.GcdMs + ProcMarginMs || ctx.DumpSoon || !ctx.MeleeReachable)
            && MonkPolicy.ReadyOnTarget(ctx.Frame, WindsReply, ctx.Target, ctx.Distance is <= EnlightenmentLineLength, ctx.Forecast))
        {
            return IntentBuild.Gcd(WindsReply.Key, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 4. 震脚中：按目标命轮构建三枚兽形查克拉
    private static ResolverResult GcdPerfectBalance(in MonkGcdContext ctx)
    {
        if (ctx.PbStacks > 0
            && PickPerfectBalanceGcd(in ctx) is { } pbSkill)
        {
            return MonkPolicy.WeaponSkill(pbSkill, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 5. 常规高威回应战技（绝空拳短对齐即将到来的红莲极意；乾坤斗气弹不覆盖已有的无相身形）
    private static ResolverResult GcdReply(in MonkGcdContext ctx)
    {
        if (ctx.FiresReplyLeft > 0
            && !ctx.ProtectPerfectBalance
            && !ctx.HasFormless
            && MonkPolicy.ReadyOnTarget(ctx.Frame, FiresReply, ctx.Target, ctx.Distance is <= FiresReplyRange, ctx.Forecast))
        {
            return IntentBuild.Gcd(FiresReply.Key, ctx.Hostile);
        }

        if (ctx.WindsReplyLeft > 0
            && !ctx.ProtectPerfectBalance
            && !ctx.HoldWindsForRof
            && MonkPolicy.ReadyOnTarget(ctx.Frame, WindsReply, ctx.Target, ctx.Distance is <= EnlightenmentLineLength, ctx.Forecast))
        {
            return IntentBuild.Gcd(WindsReply.Key, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 6. AoE 群体循环（>=3 目标，或近战单体够不到但自身 5 码范围内有敌人）
    private static ResolverResult GcdAoeCombo(in MonkGcdContext ctx)
    {
        if (ctx.UseAoeCombo
            && PickAoeFormGcd(ctx.Frame, ctx.Level, ctx.HasFormless, ctx.UseAoeFinishers, ctx.AreaOnly, ctx.Forecast) is { } aoeSkill)
        {
            return IntentBuild.Gcd(aoeSkill.Key, ActionTarget.Self);
        }

        return ResolverResult.NoDecision;
    }

    // 7. 单体身形与功力循环
    private static ResolverResult GcdSingleCombo(in MonkGcdContext ctx)
    {
        var gauge = ctx.Gauge;
        return PickSingleFormGcd(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.HasFormless, ctx.Forecast) is { } singleSkill
            ? MonkPolicy.WeaponSkill(singleSkill, ctx.Hostile)
            : ResolverResult.NoDecision;
    }

    // 8. 远离目标且无远程战技时：斗气或演武准备
    private static ResolverResult GcdDowntimeFallback(in MonkGcdContext ctx)
    {
        var gauge = ctx.Gauge;
        return MonkPolicy.PickDowntimeGcd(ctx.Frame, ctx.Context, ctx.Level, in gauge);
    }

    private static ActionCatalogEntry? PickPerfectBalanceGcd(in MonkGcdContext ctx)
    {
        var gauge = ctx.Gauge;
        // 若已有混合双命轮（梦幻斗舞）或仅有太阳命轮（需太阴），或双命轮皆无（先开太阴）：构建 3 枚同形（优先魔猿）
        var wantDistinct = ctx.Policy.IsLunarNadiOpen(in gauge) && !ctx.Policy.IsSolarNadiOpen(in gauge);

        if (!wantDistinct)
        {
            var desired = DetermineSameChakraTarget(ctx.Policy, in gauge);
            if (desired == MonkBeastChakra.OpoOpo)
            {
                if (ctx.UseAoeCombo && MonkPolicy.Ready(ctx.Frame, ArmOfTheDestroyer, ctx.Forecast))
                    return ArmOfTheDestroyer;
                if (PickOpoOpoSingle(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast) is { } opo)
                    return opo;
            }
            else if (desired == MonkBeastChakra.Raptor)
            {
                if (ctx.UseAoeFinishers && MonkPolicy.Ready(ctx.Frame, FourPointFury, ctx.Forecast))
                    return FourPointFury;
                if (PickRaptorSingle(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast) is { } rap)
                    return rap;
            }
            else if (desired == MonkBeastChakra.Coeurl)
            {
                if (ctx.UseAoeFinishers && MonkPolicy.Ready(ctx.Frame, Rockbreaker, ctx.Forecast))
                    return Rockbreaker;
                if (PickCoeurlSingle(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast) is { } coe)
                    return coe;
            }
        }

        // 需要太阳命轮（或同形已走歪为不同形）：补全尚未拥有的身形
        var hasOpo = MonkPolicy.HasBeastChakra(in gauge, MonkBeastChakra.OpoOpo);
        var hasRaptor = MonkPolicy.HasBeastChakra(in gauge, MonkBeastChakra.Raptor);
        var hasCoeurl = MonkPolicy.HasBeastChakra(in gauge, MonkBeastChakra.Coeurl);

        if (!hasOpo)
        {
            if (ctx.UseAoeCombo && MonkPolicy.Ready(ctx.Frame, ArmOfTheDestroyer, ctx.Forecast))
                return ArmOfTheDestroyer;
            if (PickOpoOpoSingle(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast) is { } opo)
                return opo;
        }

        if (!hasRaptor)
        {
            if (ctx.UseAoeFinishers && MonkPolicy.Ready(ctx.Frame, FourPointFury, ctx.Forecast))
                return FourPointFury;
            if (PickRaptorSingle(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast) is { } rap)
                return rap;
        }

        if (!hasCoeurl)
        {
            if (ctx.UseAoeFinishers && MonkPolicy.Ready(ctx.Frame, Rockbreaker, ctx.Forecast))
                return Rockbreaker;
            if (PickCoeurlSingle(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast) is { } coe)
                return coe;
        }

        return ctx.UseAoeCombo && MonkPolicy.Ready(ctx.Frame, ArmOfTheDestroyer, ctx.Forecast)
            ? ArmOfTheDestroyer
            : PickOpoOpoSingle(ctx.Frame, ctx.Level, in gauge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast);
    }

    private static MonkBeastChakra DetermineSameChakraTarget(MonkPolicy policy, in MonkGauge gauge)
    {
        if (gauge.BeastChakra1 == MonkBeastChakra.None)
            return MonkBeastChakra.OpoOpo;

        if (gauge.BeastChakra2 == MonkBeastChakra.None || gauge.BeastChakra1 == gauge.BeastChakra2)
            return gauge.BeastChakra1;

        // 已有两枚不同兽形时若尚无太阳命轮，则改凑三异形凤凰舞（比翻天脚多 300 威力）。
        if (!policy.IsSolarNadiOpen(in gauge))
            return ThirdDistinctChakra(gauge.BeastChakra1, gauge.BeastChakra2);

        return MonkBeastChakra.OpoOpo;
    }

    private static MonkBeastChakra ThirdDistinctChakra(MonkBeastChakra a, MonkBeastChakra b)
    {
        if (a != MonkBeastChakra.OpoOpo && b != MonkBeastChakra.OpoOpo)
            return MonkBeastChakra.OpoOpo;
        if (a != MonkBeastChakra.Raptor && b != MonkBeastChakra.Raptor)
            return MonkBeastChakra.Raptor;
        return MonkBeastChakra.Coeurl;
    }

    private static ActionCatalogEntry? PickAoeFormGcd(ICombatFrame frame, byte level, bool hasFormless, bool useAoeFinishers, bool areaOnly, bool forecast)
    {
        if (!hasFormless && !areaOnly)
        {
            // 同步到 30–44 级时用单体盗龙推进到地烈劲，避免一直重复破坏神冲。
            if (MonkPolicy.HasStatus(frame, RaptorFormStatus) && (!useAoeFinishers || level is >= RockbreakerLevel and < FourPointFuryLevel))
                return null;
            if (MonkPolicy.HasStatus(frame, CoeurlFormStatus) && !useAoeFinishers)
                return null;
        }

        if (!hasFormless && MonkPolicy.HasStatus(frame, CoeurlFormStatus) && level >= RockbreakerLevel && MonkPolicy.Ready(frame, Rockbreaker, forecast))
            return Rockbreaker;
        if (!hasFormless && MonkPolicy.HasStatus(frame, RaptorFormStatus) && level >= FourPointFuryLevel && MonkPolicy.Ready(frame, FourPointFury, forecast))
            return FourPointFury;
        return MonkPolicy.Ready(frame, ArmOfTheDestroyer, forecast) ? ArmOfTheDestroyer : null;
    }

    private static ActionCatalogEntry? PickSingleFormGcd(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool hasFormless,
        bool forecast)
    {
        if (!hasFormless)
        {
            if (MonkPolicy.HasStatus(frame, CoeurlFormStatus)
                && PickCoeurlSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } coeurl)
            {
                return coeurl;
            }

            if (MonkPolicy.HasStatus(frame, RaptorFormStatus)
                && PickRaptorSingle(frame, level, in gauge, target, withinMeleeRange, forecast) is { } raptor)
            {
                return raptor;
            }
        }

        return PickOpoOpoSingle(frame, level, in gauge, target, withinMeleeRange, forecast);
    }

    private static ActionCatalogEntry? PickOpoOpoSingle(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool forecast)
    {
        if (level >= DragonKickLevel && gauge.OpoOpoFury == 0 && MonkPolicy.ReadyOnTarget(frame, DragonKick, target, withinMeleeRange, forecast))
            return DragonKick;
        return MonkPolicy.ReadyOnTarget(frame, Bootshine, target, withinMeleeRange, forecast) ? Bootshine : null;
    }

    private static ActionCatalogEntry? PickRaptorSingle(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool forecast)
    {
        if (level >= TwinSnakesLevel && gauge.RaptorFury == 0 && MonkPolicy.ReadyOnTarget(frame, TwinSnakes, target, withinMeleeRange, forecast))
            return TwinSnakes;
        return MonkPolicy.ReadyOnTarget(frame, TrueStrike, target, withinMeleeRange, forecast) ? TrueStrike : null;
    }

    private static ActionCatalogEntry? PickCoeurlSingle(
        ICombatFrame frame,
        byte level,
        in MonkGauge gauge,
        EntitySnapshot? target,
        bool withinMeleeRange,
        bool forecast)
    {
        if (level >= DemolishLevel && gauge.CoeurlFury == 0 && MonkPolicy.ReadyOnTarget(frame, Demolish, target, withinMeleeRange, forecast))
            return Demolish;
        return MonkPolicy.ReadyOnTarget(frame, SnapPunch, target, withinMeleeRange, forecast) ? SnapPunch : null;
    }
}
