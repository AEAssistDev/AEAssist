using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist.ACR.SamuraiAI.SamuraiPolicy;
using static AEAssist4.Jobs.Samurai.SamuraiActions;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>武士 oGCD 纯优先级规则表（自顶向下静态求值，热路径零堆分配）。</summary>
internal static class SamuraiOgcdRules
{
    private const long ProcMarginMs = 250;
    private const byte KenkiOvercapThreshold = 85;

    internal static readonly PriorityRule<SamuraiOgcdContext>[] Rules =
    [
        new("sam.ogcd.personal-defense", PersonalDefense),
        new("sam.ogcd.ikishoten", IkishotenBurst),
        new("sam.ogcd.potion", BurstPotion),
        new("sam.ogcd.meikyo", MeikyoShisuiWindow),
        new("sam.ogcd.senei-guren", SeneiOrGuren),
        new("sam.ogcd.zanshin", ZanshinBurst),
        new("sam.ogcd.shoha", ShohaMeditation),
        new("sam.ogcd.true-north", AutoTrueNorth),
        new("sam.ogcd.hagakure", HagakureConvert),
        new("sam.ogcd.shinten-kyuten", ShintenOrKyuten),
        new("sam.ogcd.gyoten", GyotenGapClose),
    ];

    /// <summary>按声明顺序求值武士 oGCD 优先级链。</summary>
    public static ResolverResult Evaluate(in SamuraiOgcdContext ctx, out string? matchedRuleId) =>
        PriorityChain.Evaluate(Rules, in ctx, out matchedRuleId);

    // 0. 个人生存自保（浴血 / 心眼与天眼通，无目标或脱离近战时仍可开启）。
    private static ResolverResult PersonalDefense(in SamuraiOgcdContext ctx)
    {
        if (!ctx.Frame.AutoMitigationEnabled || FrameQuery.HpPercent(ctx.Frame.Player) is not { } hp)
            return ResolverResult.NoDecision;

        if (hp <= 55 && ctx.Level >= BloodbathLevel && !HasStatus(ctx.Frame, BloodbathStatus) && Ready(ctx.Frame, Bloodbath))
            return SelfOgcd(Bloodbath);
        if (hp <= 35 && ctx.Level >= ThirdEyeLevel
            && !HasStatus(ctx.Frame, ThirdEyeStatus) && !HasStatus(ctx.Frame, TengentsuStatus)
            && Ready(ctx.Frame, ThirdEye))
        {
            return SelfOgcd(ThirdEye);
        }

        return ResolverResult.NoDecision;
    }

    // 1. 意气冲天：剑气 <= 50 且非禁止爆发时优先开启，生成奥义斩浪与残心预备（残血小怪保留）。
    private static ResolverResult IkishotenBurst(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        if (!ctx.Frame.BurstDisabled && !ctx.PackDying && ctx.HasUptime && ctx.Kenki <= KenkiCap - IkishotenKenkiGain
            && ctx.FightRemainingMs > 2 * ctx.GcdMs && ctx.DowntimeInMs > 5_000 && Ready(ctx.Frame, Ikishoten)
            && (ctx.Raid.RemainingMs > 0 || !ctx.ExpectedSoon || ctx.DumpBeforeFightEnd))
        {
            return SelfOgcd(Ikishoten);
        }

        return ResolverResult.NoDecision;
    }

    // 2. 刚力爆发药（可选开关，偶数分钟或自身爆发窗内，需双插余裕防卡读条后摇）。
    private static ResolverResult BurstPotion(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        if (!ctx.Frame.BurstDisabled && ctx.Melee && ctx.HasFugetsu && ctx.DowntimeInMs > 15_000
            && (ctx.InOwnBurst || ctx.Raid.RemainingMs > ProcMarginMs)
            && ctx.Target is ({ IsBoss: true } or { IsDummy: true })
            && PartyBurstWindow.Phase(ctx.Frame) is <= 22_000
            && ctx.Frame.ExecutionWindow.RemainingWeaveCapacity >= 2
            && SettingQuery.ReadBoolOrDefault(ctx.Context, SamuraiSettings.Potion, false)
            && FrameQuery.ActionReady(ctx.Frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        return ResolverResult.NoDecision;
    }

    // 3. 明镜止水：不在连击中段、无现成明镜/天道时，防满层溢出或对齐团辅开启；
    //    若双 buff 已在身且急需补 1 闪彼岸花，优先让 2 段雪风补齐 DoT 再交第二层明镜；
    //    4 人本小怪双充能仅满 2 层或临近溢出交 1 留 1 给 Boss，残血小怪全等级保留。
    private static ResolverResult MeikyoShisuiWindow(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        var lastCombo = ctx.Frame.Player.Combo is { RemainingMs: > 0 } activeCombo ? activeCombo.LastActionId : 0;
        var midBranchCombo = lastCombo == Jinpu.CanonicalId || lastCombo == Shifu.CanonicalId;
        var meikyoState = FrameQuery.Action(ctx.Frame, MeikyoShisui.Key);
        var nearMeikyoCap = NearChargeCap(meikyoState, 3 * ctx.GcdMs)
            || meikyoState is { CurrentCharges: >= 1, MaximumCharges: 1 };
        var ikiCooldownMs = FrameQuery.Action(ctx.Frame, Ikishoten.Key)?.CooldownRemainingMs ?? long.MaxValue;
        var waitForHiganbana = !nearMeikyoCap
            && !ctx.SkipTrashHiganbana
            && ctx.Target is { } enemyTarget
            && ctx.SenCount <= 1
            && (ctx.CircleHits < 3 || ctx.Frame.AoeDisabled)
            && ctx.HasFugetsu
            && (ctx.Level < ShifuLevel || HasStatus(ctx.Frame, FukaStatus))
            && NeedsHiganbana(ctx.Frame, enemyTarget, ctx.Level, ctx.Timeline, ctx.TimelineNowMs,
                ctx.FightRemainingMs, ctx.DowntimeInMs, ctx.GcdMs, ctx.Raid.RemainingMs, !ctx.Frame.AoeDisabled && ctx.GokenHits >= 3);
        var meikyoWindowReady = ctx.SaveTrashBurst
            ? !ctx.PackDying && (meikyoState is not { MaximumCharges: > 1 } || nearMeikyoCap)
            : nearMeikyoCap || ctx.Raid.RemainingMs > ProcMarginMs || (!ctx.ExpectedSoon && ikiCooldownMs > 55_000);

        if (!ctx.Frame.BurstDisabled && ctx.HasUptime && !ctx.HasMeikyo && !ctx.HasTendo && !midBranchCombo
            && ctx.SenCount < 3 && ctx.FightRemainingMs > 2 * ctx.GcdMs && ctx.DowntimeInMs > 4_000
            && !waitForHiganbana
            && Ready(ctx.Frame, MeikyoShisui)
            && meikyoWindowReady)
        {
            return SelfOgcd(MeikyoShisui);
        }

        return ResolverResult.NoDecision;
    }

    // 4. 必杀剑·闪影 / 必杀剑·红莲（共享复唱，等待风月增伤，残血小怪保留；若残心临期且剑气不足兼顾则先打残心）。
    private static ResolverResult SeneiOrGuren(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        var zanshinRemaining = Remaining(ctx.Frame, ZanshinReadyStatus);
        var urgentZanshinBeforeSenei = ctx.HasZanshinReady
            && zanshinRemaining <= 6_000
            && ctx.Kenki is >= ZanshinCost and < ZanshinCost + SeneiGurenCost
            && ReadyOnTarget(ctx.Frame, Zanshin, ctx.Target, ctx.Distance is <= ConeRadius);
        var seneiReady = ReadyOnTarget(ctx.Frame, Senei, ctx.Target, ctx.WithinMelee);
        var gurenReady = ReadyOnTarget(ctx.Frame, Guren, ctx.Target, ctx.Distance is <= LineLength);

        if (!ctx.Frame.BurstDisabled && !ctx.PackDying && !urgentZanshinBeforeSenei && ctx.HasUptime
            && (ctx.HasFugetsu || ctx.DumpBeforeFightEnd) && ctx.Kenki >= SeneiGurenCost
            && (ctx.Raid.RemainingMs > ProcMarginMs || !ctx.ExpectedSoon || ctx.DumpBeforeFightEnd))
        {
            if (!ctx.Frame.AoeDisabled && gurenReady && ctx.Target is { } aim && GurenHitsAnotherEnemy(ctx.Frame, aim))
                return IntentBuild.Ogcd(Guren.Key, target: ctx.Hostile);
            if (seneiReady)
                return IntentBuild.Ogcd(Senei.Key, target: ctx.Hostile);
            if (ctx.Level < SeneiLevel && gurenReady)
                return IntentBuild.Ogcd(Guren.Key, target: ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 5. 残心（Lv96+，50 剑气，优先落在团辅或防过期）。
    private static ResolverResult ZanshinBurst(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        var zanshinRemaining = Remaining(ctx.Frame, ZanshinReadyStatus);
        if (ctx.HasZanshinReady && ctx.Kenki >= ZanshinCost
            && ReadyOnTarget(ctx.Frame, Zanshin, ctx.Target, ctx.Distance is <= ConeRadius)
            && (ctx.Raid.RemainingMs > ProcMarginMs || !ctx.ExpectedSoon || zanshinRemaining <= 6_000
                || ctx.DumpBeforeFightEnd || ctx.DowntimeSoon))
        {
            return IntentBuild.Ogcd(Zanshin.Key, target: ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 6. 照破（3 层剑压满即用，绝不在居合术/奥义斩浪前溢出）。
    private static ResolverResult ShohaMeditation(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        if (ctx.Meditation >= MeditationCap
            && ReadyOnTarget(ctx.Frame, Shoha, ctx.Target, ctx.Distance is <= LineLength)
            && (ctx.Raid.RemainingMs > ProcMarginMs || !ctx.ExpectedSoon || ctx.SenCount >= 2
                || HasStatus(ctx.Frame, OgiNamikiriReadyStatus) || ctx.DumpBeforeFightEnd || ctx.DowntimeSoon))
        {
            return IntentBuild.Ogcd(Shoha.Key, target: ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    // 7. 自动真北：目标非全向且下一发真实 GCD 需要背/侧身位（月光/花车，排除 AoE/雪风/居合/斩浪）时开启，且不阻塞上述爆发能力技。
    private static ResolverResult AutoTrueNorth(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        var lastCombo = ctx.Frame.Player.Combo is { RemainingMs: > 0 } activeCombo ? activeCombo.LastActionId : 0;
        var midBranchCombo = lastCombo == Jinpu.CanonicalId || lastCombo == Shifu.CanonicalId;

        if (ctx.Melee && ctx.Target is not { IsOmnidirectional: true }
            && ctx.Level >= TrueNorthLevel && SettingQuery.ReadBoolOrDefault(ctx.Context, SamuraiSettings.AutoTrueNorth, true)
            && !HasStatus(ctx.Frame, TrueNorthStatus) && Ready(ctx.Frame, TrueNorth)
            && (ctx.HasMeikyo && ctx.SenCount < 3 || midBranchCombo)
            && ctx.Policy.EvaluateDesiredPositional(ctx.Frame, ctx.Context) is JobActionPositional.Rear or JobActionPositional.Flank)
        {
            return SelfOgcd(TrueNorth);
        }

        return ResolverResult.NoDecision;
    }

    // 8. 叶隐：仅在停手/终战前无法完成居合术读条时把余闪折算为剑气。
    private static ResolverResult HagakureConvert(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        if (ctx.SenCount > 0 && (ctx.FightRemainingMs <= ctx.GcdMs || ctx.DowntimeInMs <= 1_400) && Ready(ctx.Frame, Hagakure))
            return SelfOgcd(Hagakure);

        return ResolverResult.NoDecision;
    }

    // 9. 震天 / 九天：为残心与闪影留足剑气，并防 100 剑气及意气冲天溢出。
    private static ResolverResult ShintenOrKyuten(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime || ctx.Kenki < ShintenCost)
            return ResolverResult.NoDecision;

        var ikishotenState = FrameQuery.Action(ctx.Frame, Ikishoten.Key);
        var ikishotenSoon = !ctx.Frame.BurstDisabled && !ctx.PackDying && ctx.Level >= IkishotenLevel
            && ikishotenState is { IsUnlocked: true, CooldownRemainingMs: >= 0 and var ikiCd } && ikiCd <= 2 * ctx.GcdMs;
        var reserve = ComputeKenkiReserve(in ctx);
        var mustDumpForCap = ctx.Kenki >= KenkiOvercapThreshold || (ikishotenSoon && ctx.Kenki > KenkiCap - IkishotenKenkiGain);
        var spendInBurst = (ctx.Raid.RemainingMs > ProcMarginMs || ctx.DumpBeforeFightEnd || ctx.DowntimeSoon)
            && ctx.Kenki >= ShintenCost + reserve;

        if (!mustDumpForCap && !spendInBurst)
            return ResolverResult.NoDecision;

        var useAoeKenki = !ctx.Frame.AoeDisabled && ctx.CircleHits >= 3;
        if (useAoeKenki && Ready(ctx.Frame, Kyuten))
            return SelfOgcd(Kyuten);
        if (ReadyOnTarget(ctx.Frame, Shinten, ctx.Target, ctx.WithinMelee))
            return IntentBuild.Ogcd(Shinten.Key, target: ctx.Hostile);
        if (!ctx.Melee && !ctx.Frame.AoeDisabled && ctx.CircleHits > 0
            && (ctx.CircleHits >= 2 || mustDumpForCap || ctx.DumpBeforeFightEnd)
            && Ready(ctx.Frame, Kyuten))
        {
            return SelfOgcd(Kyuten);
        }

        return ResolverResult.NoDecision;
    }

    // 10. 必杀剑·晓天：移动中按 HoldGyotenWhileMoving 禁突进；静止时用于爆发尾窗倾泻或单目标离开近战突进追击。
    private static ResolverResult GyotenGapClose(in SamuraiOgcdContext ctx)
    {
        if (!ctx.HasTargetOrUptime)
            return ResolverResult.NoDecision;

        var ikishotenState = FrameQuery.Action(ctx.Frame, Ikishoten.Key);
        var ikishotenSoon = !ctx.Frame.BurstDisabled && !ctx.PackDying && ctx.Level >= IkishotenLevel
            && ikishotenState is { IsUnlocked: true, CooldownRemainingMs: >= 0 and var ikiCd } && ikiCd <= 2 * ctx.GcdMs;
        var reserve = ComputeKenkiReserve(in ctx);
        var mustDumpForCap = ctx.Kenki >= KenkiOvercapThreshold || (ikishotenSoon && ctx.Kenki > KenkiCap - IkishotenKenkiGain);

        var holdGyotenMoving = ctx.Frame.Player.IsMoving == true
            && SettingQuery.ReadBoolOrDefault(ctx.Context, SamuraiSettings.HoldGyotenWhileMoving, true);
        var gyotenWeaveSafe = ctx.DumpBeforeFightEnd
            || ctx.DowntimeSoon
            || ctx.Frame.ExecutionWindow.RemainingWeaveCapacity >= 2
            || ctx.Frame.ExecutionWindow.GcdRemainingMs is null or 0 or >= 850;
        var gyotenBurstTailDump = (ctx.Raid.RemainingMs > ProcMarginMs && ctx.Raid.RemainingMs <= ctx.GcdMs)
            || ctx.DumpBeforeFightEnd
            || ctx.DowntimeSoon;
        var gyotenGapClose = !ctx.Melee && !ctx.PackDying && ctx.HasFugetsu
            && (ctx.CircleHits <= 1 || ctx.Distance is > CircleRadius || ctx.Frame.AoeDisabled);

        if (!holdGyotenMoving
            && !ctx.Frame.IsProactiveAttack
            && ctx.Frame.WorldHints.IsDashSafe != false
            && ctx.Frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement
            && gyotenWeaveSafe
            && ctx.Kenki >= GyotenCost + reserve
            && (gyotenBurstTailDump || mustDumpForCap || gyotenGapClose)
            && ReadyOnTarget(ctx.Frame, Gyoten, ctx.Target, ctx.Distance is <= GyotenRange))
        {
            return IntentBuild.Ogcd(Gyoten.Key, target: ctx.Hostile);
        }

        return ResolverResult.NoDecision;
    }

    private static int ComputeKenkiReserve(in SamuraiOgcdContext ctx)
    {
        var zanshinReserve = ctx.HasZanshinReady ? ZanshinCost : 0;
        var seneiSoon = !ctx.Frame.BurstDisabled && !ctx.PackDying && ctx.Level >= GurenLevel
            && FrameQuery.Action(ctx.Frame, ctx.Level >= SeneiLevel ? Senei.Key : Guren.Key) is
                { IsUnlocked: true, CooldownRemainingMs: >= 0 and <= 5_000 };
        var seneiReserve = seneiSoon ? SeneiGurenCost : 0;
        return zanshinReserve + seneiReserve;
    }
}
