using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Ninja.NinjaActions;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>忍者 GCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class NinjaGcdRules
{
    private const long ProcMarginMs = 250;
    private const long SuitonPrepLeadMs = 14_000;
    private const byte MeleeComboMasteryLevel = 94;

    /// <summary>自顶向下求值的静态 GCD 优先级规则表。</summary>
    public static readonly PriorityRule<NinjaGcdContext>[] Rules =
    [
        new("nin.gcd.ten-chi-jin", GcdTenChiJin),
        new("nin.gcd.continue-mudra", GcdContinueMudra),
        new("nin.gcd.kassatsu-mudra", GcdKassatsuMudra),
        new("nin.gcd.urgent-raiju", GcdUrgentRaiju),
        new("nin.gcd.phantom-kamaitachi", GcdPhantomKamaitachi),
        new("nin.gcd.mudra-start", GcdMudraStart),
        new("nin.gcd.raiju", GcdRaiju),
        new("nin.gcd.combo", GcdCombo),
        new("nin.gcd.throwing-dagger", GcdThrowingDagger),
    ];

    /// <summary>按优先级链求值忍者 GCD 动作并输出命中规则标识。</summary>
    public static ResolverResult Evaluate(in NinjaGcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate<NinjaGcdContext>(Rules, in ctx, out matchedRuleId);

    // 1. 天地人连发阶段：严格按 1 -> 2 -> 3 步完成，绝不穿插其他技能打断。
    private static ResolverResult GcdTenChiJin(in NinjaGcdContext ctx)
    {
        if (!ctx.HasTenChiJin)
            return ResolverResult.NoDecision;

        return PickTenChiJinStep(
            ctx.Frame,
            ctx.Target,
            ctx.Distance,
            ctx.SelfHits,
            ctx.Hostile,
            ctx.DotonStationaryOk,
            ctx.Forecast);
    }

    // 2. 已进入结印状态：必须完成当前忍术手势并施放忍术。
    private static ResolverResult GcdContinueMudra(in NinjaGcdContext ctx)
    {
        if (ctx.HasTenChiJin || !ctx.HasMudra)
            return ResolverResult.NoDecision;

        return ctx.Policy.ContinueMudra(
            ctx.Frame,
            ctx.Level,
            ctx.Target,
            ctx.Distance,
            ctx.SelfHits,
            ctx.TargetAoeHits,
            ctx.DotonStationaryOk,
            ctx.Hostile,
            ctx.FightRemainingMs,
            ctx.Forecast);
    }

    // 3. 生杀予夺期间优先打出强化忍术（冰晶乱流/劫火灭却）。
    private static ResolverResult GcdKassatsuMudra(in NinjaGcdContext ctx)
    {
        if (ctx.IsNinjutsuLocked || ctx.Kassatsu <= 0 || !NinjaPolicy.Ready(ctx.Frame, Ten, ctx.Forecast))
            return ResolverResult.NoDecision;

        var goal = NinjaPolicy.ChooseKassatsuGoal(ctx.Frame, ctx.Level, ctx.TargetAoeHits);
        if (NinjaPolicy.CanStartGoal(ctx.Frame, goal, ctx.Target, ctx.Distance, ctx.SelfHits))
            return ctx.Policy.StartMudra(ctx.Frame, goal, ctx.Forecast);

        return ResolverResult.NoDecision;
    }

    // 4. 满层月影雷兽或临期预备：优先消耗以防与下一发雷遁互相覆盖。
    private static ResolverResult GcdUrgentRaiju(in NinjaGcdContext ctx)
    {
        if (ctx.IsNinjutsuLocked || ctx.RaijuStacks == 0)
            return ResolverResult.NoDecision;

        var urgentRaiju = ctx.RaijuRemaining <= 2 * ctx.GcdMs + ProcMarginMs
            || ctx.RaijuStacks >= 3
            || ctx.DowntimeSoon
            || ctx.DumpBeforeFightEnd;
        if ((urgentRaiju || (ctx.InBurst && ctx.Kassatsu == 0))
            && TryPickRaiju(in ctx, out var raijuResult))
        {
            return raijuResult;
        }

        return ResolverResult.NoDecision;
    }

    // 5. 残影镰鼬：爆发期内或临期倾泻（含 +10 忍气，不破坏普通连击）。
    private static ResolverResult GcdPhantomKamaitachi(in NinjaGcdContext ctx)
    {
        if (ctx.IsNinjutsuLocked)
            return ResolverResult.NoDecision;

        if (ctx.KamaitachiRemaining > 0
            && (ctx.InBurst || ctx.KamaitachiRemaining <= 2 * ctx.GcdMs + ProcMarginMs || ctx.DowntimeSoon || ctx.DumpBeforeFightEnd
                || (!ctx.ExpectedSoon && ctx.KamaitachiRemaining <= 12_000 && ctx.Ninki <= NinkiCap - 10))
            && NinjaPolicy.ReadyOnTarget(ctx.Frame, PhantomKamaitachi, ctx.Target, ctx.Distance is <= RangedReach, ctx.Forecast))
        {
            return IntentBuild.Gcd(PhantomKamaitachi.Key, ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 6. 忍术结印决策：水遁预备百雷铳、多目标土遁/火遁、或防充能溢出/爆发期雷遁。
    private static ResolverResult GcdMudraStart(in NinjaGcdContext ctx)
    {
        if (ctx.IsNinjutsuLocked || ctx.Level < NinjutsuLevel || !NinjaPolicy.Ready(ctx.Frame, Ten, ctx.Forecast))
            return ResolverResult.NoDecision;

        var mudraState = FrameQuery.Action(ctx.Frame, Ten.Key);
        var nearCap = NinjaPolicy.NearChargeCap(mudraState, 2 * ctx.GcdMs + 1500);
        var needSuiton = !ctx.Frame.BurstDisabled
            && !ctx.TrashDyingSave
            && ctx.Level >= JinLevel
            && ctx.ShadowWalker == 0
            && !NinjaPolicy.HasStatus(ctx.Frame, HideStatus)
            && ctx.KunaiCd <= SuitonPrepLeadMs
            && ctx.FightRemainingMs > 10_000
            && !ctx.DowntimeSoon;

        if (needSuiton && NinjaPolicy.CanStartGoal(ctx.Frame, NinjaPolicy.MudraGoal.Suiton, ctx.Target, ctx.Distance, ctx.SelfHits))
            return ctx.Policy.StartMudra(ctx.Frame, NinjaPolicy.MudraGoal.Suiton, ctx.Forecast);

        // 只剩一层且下一层赶不上百雷铳时，留给水遁，不提前打空。
        var reserveSuiton = !ctx.Frame.BurstDisabled && ctx.Level >= JinLevel && ctx.ShadowWalker == 0
            && ctx.KunaiCd > SuitonPrepLeadMs && ctx.KunaiCd < MudraRecastMs
            && mudraState is { CurrentCharges: 1, NextChargeRemainingMs: { } next } && next > ctx.KunaiCd;
        var shouldSpendMudra = ctx.InBurst
            || nearCap
            || ctx.DumpBeforeFightEnd
            || ctx.DowntimeSoon
            || (!ctx.ExpectedSoon && ctx.KunaiCd > SuitonPrepLeadMs + 3_000 && ctx.RaijuStacks < 3);

        if (shouldSpendMudra && (!reserveSuiton || ctx.DumpBeforeFightEnd))
        {
            var goal = NinjaPolicy.ChooseStandardMudraGoal(
                ctx.Frame,
                ctx.Level,
                ctx.SelfHits,
                ctx.TargetAoeHits,
                ctx.DotonStationaryOk,
                ctx.FightRemainingMs,
                ctx.DowntimeInMs);
            if (goal != NinjaPolicy.MudraGoal.None
                && NinjaPolicy.CanStartGoal(ctx.Frame, goal, ctx.Target, ctx.Distance, ctx.SelfHits))
            {
                return ctx.Policy.StartMudra(ctx.Frame, goal, ctx.Forecast);
            }
        }

        return ResolverResult.NoDecision;
    }

    // 7. 近身战技会清空全部雷兽预备。忍术与镰鼬之后、普通连击之前必须先用雷兽。
    private static ResolverResult GcdRaiju(in NinjaGcdContext ctx)
    {
        if (ctx.IsNinjutsuLocked || ctx.RaijuStacks == 0)
            return ResolverResult.NoDecision;

        return TryPickRaiju(in ctx, out var regularRaiju)
            ? regularRaiju
            : ResolverResult.NoDecision;
    }

    // 8. 基础连击：按等级和土遁追加攻击选择单体或范围。
    private static ResolverResult GcdCombo(in NinjaGcdContext ctx)
    {
        if (ctx.IsNinjutsuLocked)
            return ResolverResult.NoDecision;

        var comboAction = PickCombo(in ctx);
        return comboAction is { } selectedCombo
            ? NinjaPolicy.WeaponSkill(selectedCombo, ctx.Hostile)
            : ResolverResult.NoDecision;
    }

    // 9. 远离近战且无忍术/雷兽/镰鼬可用时以飞刀保持 GCD 运转。
    private static ResolverResult GcdThrowingDagger(in NinjaGcdContext ctx)
    {
        if (ctx.IsNinjutsuLocked)
            return ResolverResult.NoDecision;

        return NinjaPolicy.ReadyOnTarget(ctx.Frame, ThrowingDagger, ctx.Target, ctx.Distance is <= RangedReach, ctx.Forecast)
            ? IntentBuild.Gcd(ThrowingDagger.Key, ctx.Hostile)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult PickTenChiJinStep(
        ICombatFrame frame,
        EntitySnapshot? target,
        float? distance,
        int selfHits,
        ActionTarget hostile,
        bool dotonStationaryOk,
        bool forecast)
    {
        // 真机各忍术可同时显示可用，不能靠 Ready 顺序推断进度。按已结印锁定后续路线。
        var area = selfHits >= 3 && !frame.AoeDisabled && !NinjaPolicy.HasStatus(frame, DotonStatus) && dotonStationaryOk;
        var seals = FrameQuery.Status(frame, frame.Player.ObjectId, TenChiJinStatus)?.Stacks ?? 0;
        ActionCatalogEntry? step = seals switch
        {
            0 => area ? TcjFumaJin : TcjFuma,
            1 => TcjRaiton,
            3 => TcjKaton,
            9 or 6 => TcjSuiton,
            7 or 13 => TcjDoton,
            _ => null
        };
        if (step is not { } action || !NinjaPolicy.Ready(frame, action, forecast))
            return ResolverResult.NoDecision;
        if (action == TcjDoton)
            return IntentBuild.Gcd(action.Key, ActionTarget.Self);
        return NinjaPolicy.CanReach(frame, action, target, distance <= (action == TcjFuma || action == TcjFumaJin ? NinjutsuLongReach : RangedReach))
            ? IntentBuild.Gcd(action.Key, hostile)
            : ResolverResult.NoDecision;
    }

    private static bool TryPickRaiju(in NinjaGcdContext ctx, out ResolverResult result)
    {
        if (NinjaPolicy.ReadyOnTarget(ctx.Frame, FleetingRaiju, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast))
        {
            result = IntentBuild.Gcd(FleetingRaiju.Key, ctx.Hostile);
            return true;
        }

        if (!ctx.Frame.IsProactiveAttack
            && ctx.Frame.WorldHints.IsDashSafe != false
            && ctx.Frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement
            && NinjaPolicy.ReadyOnTarget(ctx.Frame, ForkedRaiju, ctx.Target, ctx.Distance is <= RangedReach, ctx.Forecast))
        {
            result = IntentBuild.Gcd(ForkedRaiju.Key, ctx.Hostile);
            return true;
        }

        result = ResolverResult.NoDecision;
        return false;
    }

    private static ActionCatalogEntry? PickCombo(in NinjaGcdContext ctx)
    {
        if (ctx.SelfHits > 0 && ctx.Level >= HakkeMujinsatsuLevel && ctx.Combo == DeathBlossom.CanonicalId
            && NinjaPolicy.Ready(ctx.Frame, HakkeMujinsatsu, ctx.Forecast))
        {
            return HakkeMujinsatsu;
        }

        // 94 级单体连击强化后，三目标无土遁时仍以单体为优。够不到单体时保留范围输出。
        var areaThreshold = ctx.Level >= MeleeComboMasteryLevel && !NinjaPolicy.HasStatus(ctx.Frame, DotonStatus) ? 4 : 3;
        var preferAreaCombo = !ctx.Frame.AoeDisabled && ctx.Level >= DeathBlossomLevel
            && (ctx.SelfHits >= areaThreshold
                || (ctx.SelfHits >= 2 && !NinjaPolicy.CanReach(ctx.Frame, SpinningEdge, ctx.Target, ctx.WithinMeleeRange)));
        if (preferAreaCombo && NinjaPolicy.Ready(ctx.Frame, DeathBlossom, ctx.Forecast))
            return DeathBlossom;

        if (ctx.Combo == GustSlash.CanonicalId)
        {
            var needKazematoi = ctx.Level >= ArmorCrushLevel
                && (ctx.Kazematoi == 0 || (ctx.Kazematoi <= 2 && !ctx.InBurst && ctx.FightRemainingMs > 18_000));
            if (needKazematoi && NinjaPolicy.ReadyOnTarget(ctx.Frame, ArmorCrush, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast))
                return ArmorCrush;

            if (NinjaPolicy.ReadyOnTarget(ctx.Frame, AeolianEdge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast))
                return AeolianEdge;

            if (NinjaPolicy.ReadyOnTarget(ctx.Frame, ArmorCrush, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast))
                return ArmorCrush;
        }

        if (ctx.Combo == SpinningEdge.CanonicalId && ctx.Level >= GustSlashLevel
            && NinjaPolicy.ReadyOnTarget(ctx.Frame, GustSlash, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast))
        {
            return GustSlash;
        }

        return NinjaPolicy.ReadyOnTarget(ctx.Frame, SpinningEdge, ctx.Target, ctx.WithinMeleeRange, ctx.Forecast)
            ? SpinningEdge
            : null;
    }
}
