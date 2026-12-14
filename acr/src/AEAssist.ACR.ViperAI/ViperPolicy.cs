using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Viper;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士（7.58 国服）纯优先级决策：1-2-3 锐牙连击、双刃充能连段、祖灵降临爆发、飞蛇之尾囤积与时间轴对齐。</summary>
internal static class ViperPolicy
{
    private const long ProcMarginMs = 250;
    private const long CountdownLeadMs = 500;
    private const long BuffRefreshHorizonMs = 15_000;
    private const long ReawakenBuffMinMs = 12_000;
    private const long ReawakenBurstBuffMinMs = 9_500;
    private const long FightEndDumpMs = 10_000;
    private const long DowntimeDumpMs = 5_000;
    private const long TimelineBurstHoldMaxWaitMs = 35_000;
    private const int AoeThreshold = 3;

    private static ResolverResult CountdownPull(ICombatFrame frame, IResolverContext context, long countdown)
    {
        if (countdown > CountdownLeadMs || !TryLevel(frame, out var level) || level < WrithingSnapLevel)
            return ResolverResult.NoDecision;

        if (context.ReadBool(ViperSettings.CountdownPull)
            && TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && Ready(frame, WrithingSnap, native))
        {
            return IntentBuild.Gcd(WrithingSnap.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true);
        }

        return ResolverResult.NoDecision;
    }

    public static ResolverResult Gcd(ICombatFrame frame, IResolverContext context, AcrTimelineView? timeline = null)
    {
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
            return CountdownPull(frame, context, countdown);

        if (!TryState(frame, out var level, out var gauge))
            return ResolverResult.NoDecision;

        var hasTarget = TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach);
        var allowCountdownZeroPull = hasTarget
            && context.ReadBool(ViperSettings.CountdownPull)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && frame.Encounter.CountdownRemainingMs is not > CountdownLeadMs;
        if (frame.Encounter.InCombat != true
            && !frame.IsProactiveAttack
            && !FrameQuery.IsCurrentTargetInCombat(frame)
            && !allowCountdownZeroPull)
        {
            return ResolverResult.NoDecision;
        }

        var aoeHits = CountAoeHits(frame);
        if (!hasTarget && aoeHits == 0)
            return ResolverResult.NoDecision;

        EntitySnapshot? targetOpt = hasTarget ? target : null;
        var distance = hasTarget ? FrameQuery.HitboxDistanceYalms(frame.Player, target) : null;
        var withinMelee = distance is <= MeleeRange;
        var withinFollowup = distance is <= FollowupRange;
        var hostile = hasTarget ? ActionTarget.ForObjectId(target.ObjectId) : default;
        var meleeReach = hasTarget && (withinMelee || frame.IsActionTargetReachable(SteelFangs.Key, target.ObjectId) == true);
        var followupReach = hasTarget
            && (withinFollowup || meleeReach || frame.IsActionTargetReachable(DeathRattle.Key, target.ObjectId) == true);

        var aoe = aoeHits >= AoeThreshold || (!meleeReach && aoeHits > 0);
        var gcdMs = GcdDuration(frame);
        var gcdLeadMs = frame.Encounter.InCombat == true && frame.ExecutionWindow.GcdRemainingMs is > 0 and { } rem ? rem : 0L;
        var nowMs = TimelineNowMs(frame);
        var effectiveNowMs = nowMs + gcdLeadMs;
        var fightRemainingMs = timeline?.FightRemainingMs(effectiveNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(effectiveNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= FightEndDumpMs;
        var downtimeSoon = downtimeInMs <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(timeline, effectiveNowMs, fightRemainingMs);

        var huntersInstinctMs = Remaining(frame, HuntersInstinctStatus);
        var swiftscaledMs = Remaining(frame, SwiftscaledStatus);
        var needHuntersInstinct = level >= HuntersStingLevel && huntersInstinctMs == 0;
        var needSwiftscaled = level >= SwiftskinsStingLevel && swiftscaledMs == 0;

        var reawakenedMs = Remaining(frame, ReawakenedStatus);
        var readyToReawakenMs = Remaining(frame, ReadyToReawakenStatus);
        var inOwnBurst = reawakenedMs > 0
            || readyToReawakenMs > 0
            || FrameQuery.RecentlyUsedAction(frame, SerpentsIre.Key, 20_000);
        var raid = ViperPartyBurst.Read(frame, targetOpt, timeline, effectiveNowMs, inOwnBurst, gcdLeadMs);
        var coilCap = level >= EnhancedRattleLevel ? RattlingCoilCap : BaseRattlingCoilCap;

        // 追击仍显示就绪，不代表宿主还有插槽。GCD 已转好时即使 0/0 空闲窗允许能力技，也要先推进战技。
        var canWeaveFollowup = frame.Encounter.InCombat == true
            && frame.ExecutionWindow is { GcdRemainingMs: > 0, CanSubmitOgcd: true };

        // 1. 祖灵降临期间：只推进灵牙一式~四式与祖灵大蛇牙，并让每发传承能力技先落地。
        if (reawakenedMs > 0 && gauge.AnguineTribute > 0)
        {
            if (canWeaveFollowup && reawakenedMs > gcdMs + ProcMarginMs
                && HasPendingLegacyReady(frame, level, gauge, followupReach, native))
                return ResolverResult.NoDecision;

            var reawakenGcd = PickReawakenedGcd(frame, level, gauge, targetOpt, meleeReach, native);
            if (reawakenGcd is { } gen)
                return WeaponSkill(gen, hostile);
        }

        // 2. 仅在能插入时为双牙、蛇尾等追击让路。
        if (canWeaveFollowup && HasPendingOgcdFollowup(frame, level, gauge, hasTarget, followupReach, aoeHits, native))
            return ResolverResult.NoDecision;

        // 3. 双刃盘蛇/盘蝰连段中途：必须先打完剩余盘蛇/盘蝰，避免被普通连击或飞蛇打断逻辑。
        if (gauge.DreadCombo != ViperDreadCombo.None)
        {
            var followCoil = PickDreadFollowup(frame, gauge, huntersInstinctMs, swiftscaledMs, targetOpt, meleeReach, aoeHits, native);
            if (followCoil is { } coil)
                return WeaponSkill(coil, hostile);
        }

        // 4. 单体盘蛇中脱离近战时，即使 5y 内还有敌人也只能用保留双刃连段的远程战技。
        var inCoilCombo = gauge.DreadCombo is ViperDreadCombo.Dreadwinder
            or ViperDreadCombo.HuntersCoil or ViperDreadCombo.SwiftskinsCoil;
        if (!meleeReach && (aoeHits == 0 || inCoilCombo))
        {
            if (hasTarget && gauge.RattlingCoilStacks > 0 && Ready(frame, UncoiledFury, native))
                return IntentBuild.Gcd(UncoiledFury.Key, hostile);
            return hasTarget && Ready(frame, WrithingSnap, native)
                ? IntentBuild.Gcd(WrithingSnap.Key, hostile)
                : ResolverResult.NoDecision;
        }

        // 5. 祖灵降临入窗：
        //    - 确保猛袭与疾速均已覆盖祖灵窗口（低等级未解锁对应 buff 时自动放行；预备状态临近过期时抢先开出避免浪费）
        //    - 祖灵降临预备临期 / 灵力即将溢出(>=90) / 团辅窗口内按预排队落点对齐 / 奇数分钟有充裕回能时间时打单发防止溢出
        var minReawakenBuffMs = raid.RemainingMs > 0 ? ReawakenBurstBuffMinMs : ReawakenBuffMinMs;
        var buffsReadyForReawaken = (!needHuntersInstinct && huntersInstinctMs >= minReawakenBuffMs || level < HuntersStingLevel)
            && (!needSwiftscaled && swiftscaledMs >= minReawakenBuffMs || level < SwiftskinsStingLevel);
        var readyToReawakenExpiring = readyToReawakenMs is > 0 and <= 2 * NormalRecastMs
            && !needHuntersInstinct && !needSwiftscaled;
        var ireCd = FrameQuery.Action(frame, SerpentsIre.Key)?.CooldownRemainingMs ?? long.MaxValue;
        var reawakenUrgent = readyToReawakenMs is > 0 and <= 10_000
            || gauge.SerpentOffering >= SerpentOfferingCap - 10;
        var reawakenBurstWindow = raid.RemainingMs > 0;
        var hasPartyOrTimelineBurst = RaidBuffQuery.HasPartyBuffer(frame) || timeline is { HasBurstWindows: true };
        var reawakenFiller = !timelineBurstHold
            && raid.ExpectedInMs is null
            && (!hasPartyOrTimelineBurst
                || (ireCd > 50_000 && gauge.SerpentOffering >= 70));

        if (!frame.BurstDisabled
            && meleeReach
            && level >= ReawakenLevel
            && Ready(frame, Reawaken)
            && (dumpBeforeFightEnd
                || readyToReawakenExpiring
                || (buffsReadyForReawaken
                    && (reawakenUrgent || reawakenBurstWindow || reawakenFiller)))
            && !downtimeSoon)
        {
            return IntentBuild.Gcd(Reawaken.Key, ActionTarget.Self);
        }

        // 6. 灵力未进祖灵时，优先建立/补足即将断档的猛袭与疾速，或倾泻将溢出的飞蛇之魂（无团辅场景积极打出高威力飞蛇之尾）。
        var viceState = FrameQuery.Action(frame, aoe ? Vicepit.Key : Vicewinder.Key);
        var viceNearCap = NearChargeCap(viceState, 3 * gcdMs);
        var coilAtCap = gauge.RattlingCoilStacks >= coilCap;
        var viceAvailable = (aoe && level >= VicepitLevel && Ready(frame, Vicepit))
            || (!aoe && level >= VicewinderLevel && Ready(frame, Vicewinder, native));
        var comboLast = frame.Player.Combo is { RemainingMs: > 0 } c ? c.LastActionId : 0u;
        var comboNearFinish = comboLast == HuntersSting.CanonicalId || comboLast == SwiftskinsSting.CanonicalId
            || comboLast == HuntersBite.CanonicalId || comboLast == SwiftskinsBite.CanonicalId;
        var buffsHealthyForCoil = (!needHuntersInstinct && huntersInstinctMs >= 10_000 || level < HuntersStingLevel)
            && (!needSwiftscaled && swiftscaledMs >= 10_000 || level < SwiftskinsStingLevel);

        var ireReadyWithoutOvercap = level >= SerpentsIreLevel
            && Ready(frame, SerpentsIre)
            && !HasStatus(frame, ReadyToReawakenStatus)
            && !coilAtCap;

        // 飞蛇之魂满层时先打一次飞蛇之尾，避免强碎灵蛇/蛇灵气浪费层数；无团辅/时间轴场景（蛇灵气未阻塞时）积极倾泻飞蛇之尾。
        if (hasTarget
            && gauge.RattlingCoilStacks > 0
            && Ready(frame, UncoiledFury, native)
            && (coilAtCap && (viceAvailable || FrameQuery.ActionReadySoon(frame, SerpentsIre.Key, 4 * gcdMs))
                || dumpBeforeFightEnd
                || downtimeSoon
                || (!needHuntersInstinct && !needSwiftscaled && raid.RemainingMs > gcdMs)
                || (!hasPartyOrTimelineBurst && buffsHealthyForCoil && !comboNearFinish && !ireReadyWithoutOvercap)))
        {
            return IntentBuild.Gcd(UncoiledFury.Key, hostile);
        }

        // 7. 强碎灵蛇 / 强碎灵蝰（在无现成未完 1-2-3 第三段、不会溢出灵力/飞蛇之魂时插入）：
        //    - 起手无双 buff 时直接用来快速建立猛袭+疾速
        //    - 充能即将溢出、团辅窗口内、无团辅场景随时倾泻或终战倾泻
        // 禁用群攻时飞蛇之尾与祖灵降临都不可用，满资源也要继续单体双刃连段。
        var offeringRoom = frame.AoeDisabled || gauge.SerpentOffering <= SerpentOfferingCap - 10;
        if (viceAvailable
            && (!coilAtCap || frame.AoeDisabled)
            && offeringRoom
            && (!comboNearFinish || needHuntersInstinct || needSwiftscaled)
            && (needHuntersInstinct || needSwiftscaled
                || viceNearCap
                || dumpBeforeFightEnd
                || !hasPartyOrTimelineBurst
                || raid.RemainingMs > 2 * gcdMs))
        {
            return WeaponSkill(aoe ? Vicepit : Vicewinder, hostile);
        }

        // 8. 飞蛇之尾：如果在团辅外有富余层数且不想把 3 层拖进下个需要连续重击的窗口，正常让 1-2-3 主轴推进；
        //    但在即将进团辅但没进祖灵、或终战前有剩余飞蛇之魂时上面已打掉，这里保底再清一次临近终战层数。
        if (hasTarget
            && gauge.RattlingCoilStacks > 0
            && (dumpBeforeFightEnd || downtimeSoon)
            && Ready(frame, UncoiledFury, native))
        {
            return IntentBuild.Gcd(UncoiledFury.Key, hostile);
        }

        // 9. 基础 1-2-3 动态连击（自动按锐牙与双 buff 剩余时长选择最优分支）。
        var comboAction = PickBaseCombo(frame, level, aoe, meleeReach, comboLast, huntersInstinctMs, swiftscaledMs, native);
        if (comboAction is { } nextCombo)
            return WeaponSkill(nextCombo, hostile);

        return hasTarget && Ready(frame, WrithingSnap, native)
            ? IntentBuild.Gcd(WrithingSnap.Key, hostile)
            : ResolverResult.NoDecision;
    }

    public static ResolverResult Ogcd(ICombatFrame frame, IResolverContext context, AcrTimelineView? timeline = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        var hasTarget = TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach);
        var aoeHits = CountAoeHits(frame);
        if (!hasTarget && aoeHits == 0)
            return ResolverResult.NoDecision;

        EntitySnapshot? targetOpt = hasTarget ? target : null;
        var distance = hasTarget ? FrameQuery.HitboxDistanceYalms(frame.Player, target) : null;
        var withinMelee = distance is <= MeleeRange;
        var withinFollowup = distance is <= FollowupRange;
        var meleeReach = hasTarget && (withinMelee || frame.IsActionTargetReachable(SteelFangs.Key, target.ObjectId) == true);
        var followupReach = hasTarget
            && (withinFollowup || meleeReach || frame.IsActionTargetReachable(DeathRattle.Key, target.ObjectId) == true);
        var hostile = hasTarget ? ActionTarget.ForObjectId(target.ObjectId) : default;

        // 1. 最高优先级：不溢出与不覆写的追击能力技（先双牙再传承/蛇尾）。
        if (hasTarget)
        {
            if (Ready(frame, UncoiledTwinfang, native) && HasStatus(frame, PoisedForTwinfangStatus))
                return IntentBuild.Ogcd(UncoiledTwinfang.Key, target: hostile);
            if (Ready(frame, UncoiledTwinblood, native) && HasStatus(frame, PoisedForTwinbloodStatus))
                return IntentBuild.Ogcd(UncoiledTwinblood.Key, target: hostile);
        }

        if (aoeHits > 0)
        {
            if (Ready(frame, TwinfangThresh) && HasStatus(frame, FellhuntersVenomStatus))
                return SelfOgcd(TwinfangThresh);
            if (Ready(frame, TwinbloodThresh) && HasStatus(frame, FellskinsVenomStatus))
                return SelfOgcd(TwinbloodThresh);
            // 游戏客户端会在盘蝰刚打出时同时点亮双牙乱闪/连闪，而威能状态受动作命中延迟略晚才上身，需按前置盘蝰决定首插顺序。
            if (PreferSwiftskinFollowup(frame, gauge, SwiftskinsDen.Key, HuntersDen.Key,
                    ViperDreadCombo.SwiftskinsDen, TwinbloodThresh.Key, TwinfangThresh.Key)
                && Ready(frame, TwinbloodThresh))
                return SelfOgcd(TwinbloodThresh);
            if (Ready(frame, TwinfangThresh))
                return SelfOgcd(TwinfangThresh);
            if (Ready(frame, TwinbloodThresh))
                return SelfOgcd(TwinbloodThresh);
        }

        if (followupReach)
        {
            if (Ready(frame, TwinfangBite, native) && HasStatus(frame, HuntersVenomStatus))
                return IntentBuild.Ogcd(TwinfangBite.Key, target: hostile);
            if (Ready(frame, TwinbloodBite, native) && HasStatus(frame, SwiftskinsVenomStatus))
                return IntentBuild.Ogcd(TwinbloodBite.Key, target: hostile);
            if (PreferSwiftskinFollowup(frame, gauge, SwiftskinsCoil.Key, HuntersCoil.Key,
                    ViperDreadCombo.SwiftskinsCoil, TwinbloodBite.Key, TwinfangBite.Key)
                && Ready(frame, TwinbloodBite, native))
                return IntentBuild.Ogcd(TwinbloodBite.Key, target: hostile);
            if (Ready(frame, TwinfangBite, native))
                return IntentBuild.Ogcd(TwinfangBite.Key, target: hostile);
            if (Ready(frame, TwinbloodBite, native))
                return IntentBuild.Ogcd(TwinbloodBite.Key, target: hostile);
        }

        // 蛇尾术衍生（传承一~四式 / 蛇尾闪 / 蛇尾击）
        if (gauge.SerpentCombo switch
        {
            ViperSerpentCombo.FirstLegacy => FirstLegacy,
            ViperSerpentCombo.SecondLegacy => SecondLegacy,
            ViperSerpentCombo.ThirdLegacy => ThirdLegacy,
            ViperSerpentCombo.FourthLegacy => FourthLegacy,
            ViperSerpentCombo.LastLash => LastLash,
            ViperSerpentCombo.DeathRattle => DeathRattle,
            _ => (ActionCatalogEntry?)null
        } is { } serpentOgcd)
        {
            if (serpentOgcd.TargetCompatibility == ActionTargetCompatibility.Self)
            {
                if (aoeHits > 0 && Ready(frame, serpentOgcd))
                    return SelfOgcd(serpentOgcd);
            }
            else if (followupReach && Ready(frame, serpentOgcd, native))
            {
                return IntentBuild.Ogcd(serpentOgcd.Key, target: hostile);
            }
        }

        // 2. 蛇灵气（120s 爆发开关与时间轴对齐）与爆发药。
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(nowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(nowMs) ?? long.MaxValue;
        var timelineBurstHold = IsTimelineBurstHeld(timeline, nowMs, fightRemainingMs);
        var downtimeBurstHold = downtimeInMs is > 0 and <= 10_000;
        var reawakenedMs = Remaining(frame, ReawakenedStatus);
        var readyToReawakenMs = Remaining(frame, ReadyToReawakenStatus);
        var inOwnBurst = reawakenedMs > 0
            || readyToReawakenMs > 0
            || FrameQuery.RecentlyUsedAction(frame, SerpentsIre.Key, 20_000);
        var raid = ViperPartyBurst.Read(frame, targetOpt, timeline, nowMs, inOwnBurst);

        var hasPartyBuffer = RaidBuffQuery.HasPartyBuffer(frame);
        var ireWindowReady = raid.RemainingMs > 0
            || raid.ExpectedSoon(4_000)
            || !hasPartyBuffer;
        var coilCap = level >= EnhancedRattleLevel ? RattlingCoilCap : BaseRattlingCoilCap;
        var canGainCoilSafely = gauge.RattlingCoilStacks < coilCap
            || raid.RemainingMs > 0
            || frame.AoeDisabled
            || fightRemainingMs <= 15_000;

        if (!frame.BurstDisabled
            && level >= SerpentsIreLevel
            && !timelineBurstHold
            && !downtimeBurstHold
            && fightRemainingMs > FightEndDumpMs
            && Ready(frame, SerpentsIre)
            && !HasStatus(frame, ReadyToReawakenStatus)
            && canGainCoilSafely
            && (meleeReach || (hasTarget && distance <= RangedReach) || aoeHits > 0)
            && ireWindowReady)
        {
            return SelfOgcd(SerpentsIre);
        }

        if (!frame.BurstDisabled
            && meleeReach
            && (reawakenedMs > 0 || readyToReawakenMs > 0)
            && hasTarget
            && target is ({ IsBoss: true } or { IsDummy: true })
            && ViperPartyBurst.Phase(frame) is <= 22_000
            && context.ReadBool(ViperSettings.Potion)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        // 3. 生命危机自保（受宿主自动减伤开关控制）
        if (frame.AutoMitigationEnabled && FrameQuery.HpPercent(frame.Player) is <= 55
            && level >= BloodbathLevel && (meleeReach || aoeHits > 0) && Ready(frame, Bloodbath))
            return SelfOgcd(Bloodbath);

        return ResolverResult.NoDecision;
    }

    private static ActionCatalogEntry? PickReawakenedGcd(
        ICombatFrame frame,
        byte level,
        in ViperGauge gauge,
        EntitySnapshot? target,
        bool meleeReach,
        ulong? native)
    {
        if (!meleeReach)
            return null;

        if (level >= OuroborosLevel && gauge.AnguineTribute == 1 && Ready(frame, Ouroboros, native))
            return Ouroboros;

        var maxTribute = level >= OuroborosLevel ? AnguineTributeCap : BaseAnguineTributeCap;
        if (gauge.AnguineTribute == maxTribute && Ready(frame, FirstGeneration, native))
            return FirstGeneration;
        if (gauge.AnguineTribute == maxTribute - 1 && Ready(frame, SecondGeneration, native))
            return SecondGeneration;
        if (gauge.AnguineTribute == maxTribute - 2 && Ready(frame, ThirdGeneration, native))
            return ThirdGeneration;
        if (gauge.AnguineTribute == maxTribute - 3 && Ready(frame, FourthGeneration, native))
            return FourthGeneration;

        _ = target;
        return null;
    }

    private static ActionCatalogEntry? PickDreadFollowup(
        ICombatFrame frame,
        in ViperGauge gauge,
        long huntersInstinctMs,
        long swiftscaledMs,
        EntitySnapshot? target,
        bool meleeReach,
        int aoeHits,
        ulong? native)
    {
        _ = target;
        switch (gauge.DreadCombo)
        {
            case ViperDreadCombo.Dreadwinder:
                if (!meleeReach)
                    return null;
                if (swiftscaledMs <= huntersInstinctMs && Ready(frame, SwiftskinsCoil, native))
                    return SwiftskinsCoil;
                return Ready(frame, HuntersCoil, native) ? HuntersCoil
                    : Ready(frame, SwiftskinsCoil, native) ? SwiftskinsCoil : null;

            case ViperDreadCombo.HuntersCoil:
                return meleeReach && Ready(frame, SwiftskinsCoil, native) ? SwiftskinsCoil : null;

            case ViperDreadCombo.SwiftskinsCoil:
                return meleeReach && Ready(frame, HuntersCoil, native) ? HuntersCoil : null;

            case ViperDreadCombo.PitOfDread:
                if (aoeHits <= 0)
                    return null;
                if (swiftscaledMs <= huntersInstinctMs && Ready(frame, SwiftskinsDen))
                    return SwiftskinsDen;
                return Ready(frame, HuntersDen) ? HuntersDen
                    : Ready(frame, SwiftskinsDen) ? SwiftskinsDen : null;

            case ViperDreadCombo.HuntersDen:
                return aoeHits > 0 && Ready(frame, SwiftskinsDen) ? SwiftskinsDen : null;

            case ViperDreadCombo.SwiftskinsDen:
                return aoeHits > 0 && Ready(frame, HuntersDen) ? HuntersDen : null;

            default:
                return null;
        }
    }

    private static ActionCatalogEntry? PickBaseCombo(
        ICombatFrame frame,
        byte level,
        bool aoe,
        bool meleeReach,
        uint comboLast,
        long huntersInstinctMs,
        long swiftscaledMs,
        ulong? native)
    {
        if (aoe && level >= SteelMawLevel)
        {
            if (comboLast == HuntersBite.CanonicalId || comboLast == SwiftskinsBite.CanonicalId)
            {
                if (level >= AoeFinisherLevel)
                {
                    if (HasStatus(frame, GrimskinsVenomStatus) && Ready(frame, BloodiedMaw))
                        return BloodiedMaw;
                    if (Ready(frame, JaggedMaw))
                        return JaggedMaw;
                    if (Ready(frame, BloodiedMaw))
                        return BloodiedMaw;
                }
            }

            if (comboLast == SteelMaw.CanonicalId || comboLast == ReavingMaw.CanonicalId)
            {
                if (level >= SwiftskinsBiteLevel
                    && (swiftscaledMs == 0
                        || (huntersInstinctMs > BuffRefreshHorizonMs && swiftscaledMs < BuffRefreshHorizonMs)
                        || (swiftscaledMs <= huntersInstinctMs && huntersInstinctMs >= BuffRefreshHorizonMs))
                    && Ready(frame, SwiftskinsBite))
                    return SwiftskinsBite;
                if (Ready(frame, HuntersBite))
                    return HuntersBite;
                if (Ready(frame, SwiftskinsBite))
                    return SwiftskinsBite;
            }

            if (level >= ReavingMawLevel && HasStatus(frame, HonedReaversStatus) && Ready(frame, ReavingMaw))
                return ReavingMaw;
            if (Ready(frame, SteelMaw))
                return SteelMaw;
        }

        if (!meleeReach)
            return null;

        if (comboLast == HuntersSting.CanonicalId)
        {
            if (level >= FinisherLevel)
            {
                if (HasStatus(frame, FlanksbaneVenomStatus) && Ready(frame, FlanksbaneFang, native))
                    return FlanksbaneFang;
                if (Ready(frame, FlankstingStrike, native))
                    return FlankstingStrike;
                if (Ready(frame, FlanksbaneFang, native))
                    return FlanksbaneFang;
            }
        }
        else if (comboLast == SwiftskinsSting.CanonicalId)
        {
            if (level >= FinisherLevel)
            {
                if (HasStatus(frame, HindsbaneVenomStatus) && Ready(frame, HindsbaneFang, native))
                    return HindsbaneFang;
                if (Ready(frame, HindstingStrike, native))
                    return HindstingStrike;
                if (Ready(frame, HindsbaneFang, native))
                    return HindsbaneFang;
            }
        }
        else if (comboLast == SteelFangs.CanonicalId || comboLast == ReavingFangs.CanonicalId)
        {
            var preferSwiftskin = level >= SwiftskinsStingLevel
                && (swiftscaledMs == 0
                    || (huntersInstinctMs > BuffRefreshHorizonMs && swiftscaledMs < BuffRefreshHorizonMs)
                    || (huntersInstinctMs > BuffRefreshHorizonMs
                        && swiftscaledMs > BuffRefreshHorizonMs
                        && (HasStatus(frame, HindstungVenomStatus) || HasStatus(frame, HindsbaneVenomStatus)))
                    || (swiftscaledMs < huntersInstinctMs && !HasStatus(frame, FlankstungVenomStatus) && !HasStatus(frame, FlanksbaneVenomStatus)));

            if (preferSwiftskin && Ready(frame, SwiftskinsSting, native))
                return SwiftskinsSting;
            if (Ready(frame, HuntersSting, native))
                return HuntersSting;
            if (Ready(frame, SwiftskinsSting, native))
                return SwiftskinsSting;
        }

        if (level >= ReavingFangsLevel && HasStatus(frame, HonedReaversStatus) && Ready(frame, ReavingFangs, native))
            return ReavingFangs;
        return Ready(frame, SteelFangs, native) ? SteelFangs : null;
    }

    private static bool HasPendingLegacyReady(ICombatFrame frame, byte level, in ViperGauge gauge, bool followupReach, ulong? native)
    {
        if (level < LegacyLevel || !followupReach)
            return false;

        return gauge.SerpentCombo switch
        {
            ViperSerpentCombo.FirstLegacy => Ready(frame, FirstLegacy, native),
            ViperSerpentCombo.SecondLegacy => Ready(frame, SecondLegacy, native),
            ViperSerpentCombo.ThirdLegacy => Ready(frame, ThirdLegacy, native),
            ViperSerpentCombo.FourthLegacy => Ready(frame, FourthLegacy, native),
            _ => false
        };
    }

    private static bool HasPendingOgcdFollowup(
        ICombatFrame frame,
        byte level,
        in ViperGauge gauge,
        bool hasTarget,
        bool followupReach,
        int aoeHits,
        ulong? native)
    {
        if (hasTarget)
        {
            if (HasStatus(frame, PoisedForTwinfangStatus) && Ready(frame, UncoiledTwinfang, native))
                return true;
            if (HasStatus(frame, PoisedForTwinbloodStatus) && Ready(frame, UncoiledTwinblood, native))
                return true;
        }

        if (followupReach)
        {
            if (Ready(frame, TwinfangBite, native) || Ready(frame, TwinbloodBite, native))
                return true;
            if (level >= DeathRattleLevel && gauge.SerpentCombo == ViperSerpentCombo.DeathRattle && Ready(frame, DeathRattle, native))
                return true;
        }

        // 与 Ogcd 的可命中条件一致，避免离开近战后一直等待打不到的群体追击。
        if (aoeHits > 0)
        {
            if (Ready(frame, TwinfangThresh) || Ready(frame, TwinbloodThresh))
                return true;
            if (level >= LastLashLevel && gauge.SerpentCombo == ViperSerpentCombo.LastLash && Ready(frame, LastLash))
                return true;
        }

        return false;
    }

    private static bool PreferSwiftskinFollowup(
        ICombatFrame frame,
        in ViperGauge gauge,
        ActionCatalogKey swiftskinTrigger,
        ActionCatalogKey hunterTrigger,
        ViperDreadCombo swiftskinDreadCombo,
        ActionCatalogKey twinbloodFollowup,
        ActionCatalogKey twinfangFollowup)
    {
        var sinceMs = frame.Header.SampledAtMs - 6_000;
        long swiftskinSeq = 0, hunterSeq = 0, bloodSeq = 0, fangSeq = 0;

        foreach (ref readonly var entry in frame.ExecutionHistory.Entries.Span)
        {
            if (entry.OccurredAtMs < sinceMs
                || entry.State is not (ExecutionHistoryState.Submitted or ExecutionHistoryState.Confirmed))
                continue;

            if (entry.ActionKey == swiftskinTrigger && entry.Sequence > swiftskinSeq)
                swiftskinSeq = entry.Sequence;
            else if (entry.ActionKey == hunterTrigger && entry.Sequence > hunterSeq)
                hunterSeq = entry.Sequence;
            else if (entry.ActionKey == twinbloodFollowup && entry.Sequence > bloodSeq)
                bloodSeq = entry.Sequence;
            else if (entry.ActionKey == twinfangFollowup && entry.Sequence > fangSeq)
                fangSeq = entry.Sequence;
        }

        if (swiftskinSeq > 0 || hunterSeq > 0)
            return swiftskinSeq > hunterSeq && swiftskinSeq > bloodSeq && swiftskinSeq > fangSeq;

        return gauge.DreadCombo == swiftskinDreadCombo;
    }

    private static bool IsTimelineBurstHeld(AcrTimelineView? timeline, long nowMs, long fightRemainingMs)
    {
        if (timeline is not { HasBurstWindows: true } || timeline.IsBurstAllowed(nowMs))
            return false;

        var nextIn = timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= TimelineBurstHoldMaxWaitMs
            && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static int CountAoeHits(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        return TargetQuery.CountHostileInCircle(frame.Entities.Span, position, CircleRadius);
    }

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : NormalRecastMs;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    private static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Viper, MinLevel, MaxLevel, out level);

    internal static bool TryState(ICombatFrame frame, out byte level, out ViperGauge gauge)
    {
        gauge = frame.JobGauge?.Viper ?? default;
        return TryLevel(frame, out level) && frame.JobGauge?.Viper is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id)
        && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, action.Key), native);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;
}
