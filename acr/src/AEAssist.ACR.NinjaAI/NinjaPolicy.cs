using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Ninja;
using static AEAssist4.JobPack.Ninja.NinjaActions;
using static AEAssist4.JobPack.Ninja.NinjaJobFacts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>
/// 忍者 7.58 纯优先级循环：覆盖 1–100 级连击与风缠维护、结印忍术与天地人序列、
/// 百雷铳/介毒之术/生杀予夺/命水/分身之术爆发对齐及时间轴停手终战感知（零堆分配）。
/// </summary>
internal sealed class NinjaPolicy
{
    private const long ProcMarginMs = 250;
    private const long SuitonPrepLeadMs = 14_000;
    private const long PrePullMudraLeadMs = 3_500;
    private const long PrePullSuitonReleaseMs = 1_600;
    private const long BurstHoldWindowMs = 8_500;
    private const long BurstHoldArriveThresholdMs = 1_500;

    private enum MudraGoal : byte
    {
        None = 0,
        Fuma = 1,
        Raiton = 2,
        Katon = 3,
        Hyosho = 4,
        Goka = 5,
        Doton = 6,
        Suiton = 7
    }

    private MudraGoal _mudraGoal;

    public void Reset() => _mudraGoal = MudraGoal.None;

    public ResolverResult Gcd(ICombatFrame frame, IResolverContext context, AcrTimelineView? timeline = null)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;

        // 倒计时预备水遁开怪：仅在启用倒计时开关且面对首领/木桩时于开怪前结印释放。
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
        {
            if (!context.ReadBool(NinjaSettings.CountdownPull)
                || target is not ({ IsBoss: true } or { IsDummy: true }))
            {
                return ResolverResult.NoDecision;
            }

            if (HasStatus(frame, MudraStatus))
                return ContinuePrePullSuiton(frame, level, target, distance, hostile, countdown);

            if (countdown <= PrePullMudraLeadMs
                && level >= JinLevel
                && !HasStatus(frame, ShadowWalkerStatus)
                && !HasStatus(frame, TenChiJinStatus)
                && Ready(frame, Ten))
            {
                _mudraGoal = MudraGoal.Suiton;
                return IntentBuild.Gcd(Ten.Key, ActionTarget.Self, prePull: true);
            }

            return ResolverResult.NoDecision;
        }

        if (frame.Encounter.InCombat != true)
        {
            if (!HasStatus(frame, MudraStatus))
                _mudraGoal = MudraGoal.None;
            return ResolverResult.NoDecision;
        }

        var hits = NearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 4 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        // 1. 天地人连发阶段：严格按 1 -> 2 -> 3 步完成，绝不穿插其他技能打断。
        if (HasStatus(frame, TenChiJinStatus))
            return PickTenChiJinStep(frame, target, distance, hits, hostile);

        // 2. 已进入结印状态：必须完成当前忍术手势并施放忍术。
        if (HasStatus(frame, MudraStatus))
            return ContinueMudra(frame, level, target, distance, hits, hostile, fightRemainingMs);

        _mudraGoal = MudraGoal.None;

        var gauge = frame.JobGauge?.Ninja;
        var ninki = gauge?.Ninki ?? 0;
        var kazematoi = gauge?.Kazematoi ?? 0;
        var shadowWalker = Remaining(frame, ShadowWalkerStatus);
        var kassatsu = Remaining(frame, KassatsuStatus);
        var raiju = FrameQuery.Status(frame, frame.Player.ObjectId, RaijuReadyStatus);
        var raijuStacks = raiju is { RemainingMs: null or > 0 } ? raiju.Value.Stacks ?? 1 : (byte)0;
        var raijuRemaining = raiju?.RemainingMs ?? 0;
        var kamaitachiRemaining = Remaining(frame, PhantomKamaitachiReadyStatus);
        var kunaiCd = CooldownRemaining(frame, TrickAttack);
        var inOwnBurst = HasTargetDebuff(frame, target, KunaisBaneDebuffStatus)
            || HasTargetDebuff(frame, target, TrickAttackDebuffStatus)
            || HasTargetDebuff(frame, target, DokumoriDebuffStatus);
        var raid = NinjaPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var inBurst = inOwnBurst || raid.RemainingMs > ProcMarginMs;

        // 3. 生杀予夺期间优先打出强化忍术（冰晶乱流/劫火灭却）。
        if (kassatsu > 0 && Ready(frame, Ten))
        {
            var goal = ChooseKassatsuGoal(frame, level, hits);
            if (CanStartGoal(frame, goal, target, distance, hits))
                return StartMudra(frame, goal);
        }

        // 4. 满层月影雷兽或临期预备：优先消耗以防与下一发雷遁互相覆盖。
        if (raijuStacks > 0)
        {
            var urgentRaiju = raijuRemaining <= 2 * gcdMs + ProcMarginMs
                || raijuStacks >= 3
                || downtimeSoon
                || dumpBeforeFightEnd;
            if ((urgentRaiju || (inBurst && kassatsu == 0))
                && TryPickRaiju(frame, target, withinMeleeRange, distance, hostile, out var raijuResult))
            {
                return raijuResult;
            }
        }

        // 5. 残影镰鼬：爆发期内或临期倾泻（含 +10 忍气，不破坏普通连击）。
        if (kamaitachiRemaining > 0
            && (inBurst || kamaitachiRemaining <= 2 * gcdMs + ProcMarginMs || downtimeSoon || dumpBeforeFightEnd
                || (!expectedSoon && kamaitachiRemaining <= 12_000 && ninki <= NinkiCap - 10))
            && ReadyOnTarget(frame, PhantomKamaitachi, target, distance is <= RangedReach))
        {
            return IntentBuild.Gcd(PhantomKamaitachi.Key, hostile);
        }

        // 6. 忍术结印决策：水遁预备百雷铳、多目标土遁/火遁、或防充能溢出/爆发期雷遁。
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        if (level >= NinjutsuLevel && Ready(frame, Ten))
        {
            var mudraState = FrameQuery.Action(frame, Ten.Key);
            var nearCap = NearChargeCap(mudraState, 2 * gcdMs + 1500);
            var needSuiton = !frame.BurstDisabled
                && level >= JinLevel
                && shadowWalker == 0
                && !HasStatus(frame, HideStatus)
                && kunaiCd <= SuitonPrepLeadMs
                && fightRemainingMs > 10_000
                && !downtimeSoon;

            if (needSuiton && CanStartGoal(frame, MudraGoal.Suiton, target, distance, hits))
                return StartMudra(frame, MudraGoal.Suiton);

            var shouldSpendMudra = inBurst
                || nearCap
                || dumpBeforeFightEnd
                || downtimeSoon
                || (!expectedSoon && kunaiCd > SuitonPrepLeadMs + 3_000 && raijuStacks < 3);

            if (shouldSpendMudra)
            {
                var goal = ChooseStandardMudraGoal(frame, level, hits, fightRemainingMs, downtimeInMs);
                if (goal != MudraGoal.None && CanStartGoal(frame, goal, target, distance, hits))
                    return StartMudra(frame, goal);
            }
        }

        // 7. 常规雷兽消耗（无爆发延迟需求且非连击最后一段临期时）。
        if (raijuStacks > 0
            && !expectedSoon
            && combo != GustSlash.CanonicalId
            && TryPickRaiju(frame, target, withinMeleeRange, distance, hostile, out var regularRaiju))
        {
            return regularRaiju;
        }

        // 8. 基础连击（范围 3+ 目标或 2 目标小怪切血雨飞花 -> 八卦无刃杀；单体双刃旋 -> 绝风 -> 旋风刃/强甲破点突）。
        var comboAction = PickCombo(frame, level, target, withinMeleeRange, hits, kazematoi, inBurst, fightRemainingMs, combo);
        if (comboAction is { } selectedCombo)
            return WeaponSkill(selectedCombo, hostile);

        // 9. 远离近战且无忍术/雷兽/镰鼬可用时以飞刀保持 GCD 运转。
        if (ReadyOnTarget(frame, ThrowingDagger, target, distance is <= RangedReach))
            return IntentBuild.Gcd(ThrowingDagger.Key, hostile);

        return ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext context, AcrTimelineView? timeline = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        // 结印或天地人期间严禁插入任何能力技，否则会立刻打断忍术或结印失败（变兔子）。
        if (HasStatus(frame, MudraStatus) || HasStatus(frame, TenChiJinStatus))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;

        if (NinjaMitigation.Personal(frame, withinMeleeRange) is { } mitigation)
            return mitigation;

        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var hits = NearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 4 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.Ninja;
        var ninki = gauge?.Ninki ?? 0;
        var shadowWalker = Remaining(frame, ShadowWalkerStatus);
        var hasHigi = HasStatus(frame, HigiStatus);
        var hasMeisui = HasStatus(frame, MeisuiStatus);
        var hasTenriReady = HasStatus(frame, TenriJindoReadyStatus);

        var inOwnBurst = HasTargetDebuff(frame, target, KunaisBaneDebuffStatus)
            || HasTargetDebuff(frame, target, TrickAttackDebuffStatus)
            || HasTargetDebuff(frame, target, DokumoriDebuffStatus);
        var raid = NinjaPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var holdBurstForRaid = raid.ExpectedInMs is > BurstHoldArriveThresholdMs and <= BurstHoldWindowMs && !dumpBeforeFightEnd;
        var inBurst = inOwnBurst || raid.RemainingMs > ProcMarginMs;
        var kunaiCd = CooldownRemaining(frame, TrickAttack);
        var dokumoriCd = CooldownRemaining(frame, Mug);
        var bunshinCd = CooldownRemaining(frame, Bunshin);
        var burstAllowed = !frame.BurstDisabled && (timeline?.IsBurstAllowed(timelineNowMs) ?? true);

        // 0. 身位真北补偿：在可用且将打旋风刃/强甲破点突时自动开启。
        if (level >= TrueNorthLevel
            && context.ReadBool(NinjaSettings.AutoTrueNorth)
            && withinMeleeRange
            && !HasStatus(frame, TrueNorthStatus)
            && frame.Player.Combo is { RemainingMs: > 0, LastActionId: 2242 }
            && Ready(frame, TrueNorth)
            && NearChargeCap(FrameQuery.Action(frame, TrueNorth.Key), 3 * gcdMs))
        {
            return SelfOgcd(TrueNorth);
        }

        // 1. 预防介毒之术 +40 忍气溢出：若忍气 > 60 且介毒之术将就绪，先泄一次忍气。
        if (ninki > NinkiCap - 40
            && level >= DokumoriLevel
            && dokumoriCd <= gcdMs
            && TryPickNinkiSpender(frame, level, target, withinMeleeRange, distance, hits, hasHigi, hasMeisui, hostile, out var preDokumoriSpend))
        {
            return preDokumoriSpend;
        }

        // 2. 天理人道（天地人后续 1100 威力高优先范围能力技）。
        if (hasTenriReady && ReadyOnTarget(frame, TenriJindo, target, distance is <= RangedReach))
            return IntentBuild.Ogcd(TenriJindo.Key, target: hostile);

        // 3. 介毒之术 / 夺取（120s 团辅 5% 易伤 + 40 忍气 + 秘技预备）。
        if (burstAllowed && !holdBurstForRaid)
        {
            var mugReach = level >= DokumoriLevel ? DokumoriRange : MeleeRange;
            if (ReadyOnTarget(frame, Mug, target, distance <= mugReach))
                return IntentBuild.Ogcd(Mug.Key, target: hostile);
        }

        // 4. 百雷铳 / 攻其不备（60s 核心个人 +10% 增伤，需忍隐或隐遁）。
        if (burstAllowed && !holdBurstForRaid
            && (shadowWalker > 0 || HasStatus(frame, HideStatus))
            && ReadyOnTarget(frame, TrickAttack, target, withinMeleeRange))
        {
            return IntentBuild.Ogcd(TrickAttack.Key, target: hostile);
        }

        // 5. 双数分钟爆发药（可选开关）。
        if (burstAllowed && withinMeleeRange && inBurst
            && target is ({ IsBoss: true } or { IsDummy: true })
            && NinjaPartyBurst.Phase(frame) is <= 22_000
            && context.ReadBool(NinjaSettings.Potion)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        // 6. 生杀予夺（60s 冷却）：与百雷铳对齐或在百雷铳窗口中开启。
        if (burstAllowed && !holdBurstForRaid
            && level >= KassatsuLevel
            && target is not null
            && distance is <= NinjutsuLongReach
            && (inBurst || kunaiCd > 15_000 || dumpBeforeFightEnd)
            && FrameQuery.Action(frame, Ten.Key)?.CurrentCharges is > 0
            && Ready(frame, Kassatsu))
        {
            return SelfOgcd(Kassatsu);
        }

        // 7. 分身之术（90s 冷却，消耗 50 忍气）。
        if (burstAllowed && !holdBurstForRaid
            && level >= BunshinLevel
            && ninki >= NinkiCost
            && (withinMeleeRange || hits > 0)
            && (inBurst || kunaiCd > 15_000 || ninki >= 80 || dumpBeforeFightEnd)
            && Ready(frame, Bunshin))
        {
            return SelfOgcd(Bunshin);
        }

        // 8. 梦幻三段 / 断绝（60s 冷却）：优先落进百雷铳或团辅窗口。
        if (level >= AssassinateLevel
            && (inBurst || kunaiCd > 15_000 || dumpBeforeFightEnd || downtimeSoon)
            && ReadyOnTarget(frame, Assassinate, target, withinMeleeRange))
        {
            return IntentBuild.Ogcd(Assassinate.Key, target: hostile);
        }

        // 9. 天地人（120s 冷却）：在生杀予夺未激活时对齐爆发窗释放三连忍术。
        if (burstAllowed && !holdBurstForRaid
            && level >= TenChiJinLevel
            && !HasStatus(frame, KassatsuStatus)
            && (inBurst || kunaiCd > 15_000 || dumpBeforeFightEnd)
            && distance is <= RangedReach
            && Ready(frame, TenChiJin))
        {
            return SelfOgcd(TenChiJin);
        }

        // 10. 命水（120s 冷却）：将富余忍隐转化为 +50 忍气与命水增益（不抢百雷铳所需的忍隐，且防忍气溢出）。
        if (level >= MeisuiLevel
            && shadowWalker > 0
            && ninki <= NinkiCap - 50
            && (kunaiCd > 14_000 || dumpBeforeFightEnd)
            && Ready(frame, Meisui))
        {
            return SelfOgcd(Meisui);
        }

        // 11. 忍气消费（是生灭法 / 通灵之术·虾蟆仙 / 六道轮回 / 通灵之术·大虾蟆）。
        if (ninki >= NinkiCost)
        {
            var spendNow = inBurst
                || hasMeisui
                || hasHigi
                || ninki >= 85
                || dumpBeforeFightEnd
                || downtimeSoon
                || (!expectedSoon && (level < BunshinLevel || bunshinCd > 6_000) && kunaiCd > 10_000);
            if (spendNow
                && TryPickNinkiSpender(frame, level, target, withinMeleeRange, distance, hits, hasHigi, hasMeisui, hostile, out var spender))
            {
                return spender;
            }
        }

        return ResolverResult.NoDecision;
    }

    private ResolverResult ContinuePrePullSuiton(
        ICombatFrame frame,
        byte level,
        EntitySnapshot? target,
        float? distance,
        ActionTarget hostile,
        long countdown)
    {
        var stacks = MudraStacks(frame);
        var resolvedId = FrameQuery.Action(frame, Ninjutsu.Key)?.ResolvedId ?? 0;

        if (resolvedId == SuitonId || stacks >= 21)
        {
            return countdown <= PrePullSuitonReleaseMs && ReadyOnTarget(frame, Ninjutsu, target, distance is <= RangedReach)
                ? IntentBuild.Gcd(Ninjutsu.Key, hostile, prePull: true)
                : ResolverResult.NoDecision;
        }

        if ((resolvedId == RaitonId || (resolvedId == Ninjutsu.CanonicalId && stacks is >= 5 and <= 15 && stacks % 4 == 2))
            && level >= JinLevel
            && Ready(frame, Jin))
        {
            return IntentBuild.Gcd(Jin.Key, ActionTarget.Self, prePull: true);
        }

        if ((resolvedId == FumaShurikenId || (resolvedId == Ninjutsu.CanonicalId && stacks is >= 1 and <= 3))
            && level >= ChiLevel
            && Ready(frame, Chi))
        {
            return IntentBuild.Gcd(Chi.Key, ActionTarget.Self, prePull: true);
        }

        return ReadyOnTarget(frame, Ninjutsu, target, distance is <= RangedReach)
            ? IntentBuild.Gcd(Ninjutsu.Key, hostile, prePull: true)
            : ResolverResult.NoDecision;
    }

    private ResolverResult StartMudra(ICombatFrame frame, MudraGoal goal)
    {
        _mudraGoal = goal;
        var firstMudra = goal is MudraGoal.Katon or MudraGoal.Goka ? Chi : Ten;
        if (!Ready(frame, firstMudra))
            firstMudra = Ten;
        return IntentBuild.Gcd(firstMudra.Key, ActionTarget.Self);
    }

    private ResolverResult ContinueMudra(
        ICombatFrame frame,
        byte level,
        EntitySnapshot? target,
        float? distance,
        int hits,
        ActionTarget hostile,
        long fightRemainingMs)
    {
        var goal = _mudraGoal != MudraGoal.None
            ? _mudraGoal
            : HasStatus(frame, KassatsuStatus)
                ? ChooseKassatsuGoal(frame, level, hits)
                : ChooseStandardMudraGoal(frame, level, hits, fightRemainingMs, long.MaxValue);

        var resolvedId = FrameQuery.Action(frame, Ninjutsu.Key)?.ResolvedId ?? 0;
        var stacks = MudraStacks(frame);

        // 真机客户端会直接解析 Ninjutsu 的 ResolvedId；模拟器里 ResolvedId 为 2260，通过结印状态层数识别手势进度。
        if (resolvedId != Ninjutsu.CanonicalId)
        {
            switch (resolvedId)
            {
                case FumaShurikenId:
                    if (level < ChiLevel)
                        return CastNinjutsu(frame, target, distance, hostile, isDoton: false);
                    if (goal is MudraGoal.Katon or MudraGoal.Goka && Ready(frame, Ten))
                        return IntentBuild.Gcd(Ten.Key, ActionTarget.Self);
                    if (goal is MudraGoal.Hyosho or MudraGoal.Doton && level >= JinLevel && Ready(frame, Jin))
                        return IntentBuild.Gcd(Jin.Key, ActionTarget.Self);
                    if (Ready(frame, Chi))
                        return IntentBuild.Gcd(Chi.Key, ActionTarget.Self);
                    break;

                case RaitonId:
                    if (goal == MudraGoal.Suiton && level >= JinLevel && !HasStatus(frame, KassatsuStatus) && Ready(frame, Jin))
                        return IntentBuild.Gcd(Jin.Key, ActionTarget.Self);
                    return CastNinjutsu(frame, target, distance, hostile, isDoton: false);

                case HyotonId or HyoshoRanryuId:
                    if (goal == MudraGoal.Doton && !HasStatus(frame, KassatsuStatus) && Ready(frame, Chi))
                        return IntentBuild.Gcd(Chi.Key, ActionTarget.Self);
                    return CastNinjutsu(frame, target, distance, hostile, isDoton: false);

                case DotonId:
                    return CastNinjutsu(frame, target, distance, hostile, isDoton: true);

                case KatonId or GokaMekkyakuId or SuitonId or HutonId:
                    return CastNinjutsu(frame, target, distance, hostile, isDoton: false);
            }
        }
        else
        {
            if (stacks is >= 1 and <= 3)
            {
                if (level < ChiLevel)
                    return CastNinjutsu(frame, target, distance, hostile, isDoton: false);
                if (stacks == 1)
                {
                    if (goal is MudraGoal.Hyosho or MudraGoal.Doton && level >= JinLevel && Ready(frame, Jin))
                        return IntentBuild.Gcd(Jin.Key, ActionTarget.Self);
                    if (Ready(frame, Chi))
                        return IntentBuild.Gcd(Chi.Key, ActionTarget.Self);
                }
                else if (stacks == 2)
                {
                    if (Ready(frame, Ten))
                        return IntentBuild.Gcd(Ten.Key, ActionTarget.Self);
                }
                else if (Ready(frame, Chi))
                {
                    return IntentBuild.Gcd(Chi.Key, ActionTarget.Self);
                }
            }
            else if (stacks is >= 5 and <= 15)
            {
                var m2 = stacks % 4;
                if (m2 == 2 && goal == MudraGoal.Suiton && level >= JinLevel && !HasStatus(frame, KassatsuStatus) && Ready(frame, Jin))
                    return IntentBuild.Gcd(Jin.Key, ActionTarget.Self);
                if (m2 == 3 && goal == MudraGoal.Doton && level >= JinLevel && !HasStatus(frame, KassatsuStatus) && Ready(frame, Chi))
                    return IntentBuild.Gcd(Chi.Key, ActionTarget.Self);
                return CastNinjutsu(frame, target, distance, hostile, isDoton: false);
            }
            else if (stacks >= 21)
            {
                return CastNinjutsu(frame, target, distance, hostile, isDoton: false);
            }
        }

        return CastNinjutsu(frame, target, distance, hostile, isDoton: resolvedId == DotonId);
    }

    private static ResolverResult CastNinjutsu(
        ICombatFrame frame,
        EntitySnapshot? target,
        float? distance,
        ActionTarget hostile,
        bool isDoton)
    {
        if (isDoton)
            return Ready(frame, Ninjutsu) ? IntentBuild.Gcd(Ninjutsu.Key, ActionTarget.Self) : ResolverResult.NoDecision;

        return ReadyOnTarget(frame, Ninjutsu, target, distance is <= NinjutsuLongReach)
            ? IntentBuild.Gcd(Ninjutsu.Key, hostile)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult PickTenChiJinStep(
        ICombatFrame frame,
        EntitySnapshot? target,
        float? distance,
        int hits,
        ActionTarget hostile)
    {
        var useArea = hits >= 3 && !frame.AoeDisabled;
        if (ReadyOnTarget(frame, TcjFuma, target, distance is <= NinjutsuLongReach))
            return IntentBuild.Gcd(TcjFuma.Key, hostile);

        if (useArea && ReadyOnTarget(frame, TcjKaton, target, distance is <= RangedReach))
            return IntentBuild.Gcd(TcjKaton.Key, hostile);

        if (ReadyOnTarget(frame, TcjRaiton, target, distance is <= RangedReach))
            return IntentBuild.Gcd(TcjRaiton.Key, hostile);

        if (useArea && !HasStatus(frame, DotonStatus) && Ready(frame, TcjDoton))
            return IntentBuild.Gcd(TcjDoton.Key, ActionTarget.Self);

        if (ReadyOnTarget(frame, TcjSuiton, target, distance is <= RangedReach))
            return IntentBuild.Gcd(TcjSuiton.Key, hostile);

        if (Ready(frame, TcjDoton))
            return IntentBuild.Gcd(TcjDoton.Key, ActionTarget.Self);

        return ResolverResult.NoDecision;
    }

    private static MudraGoal ChooseKassatsuGoal(ICombatFrame frame, byte level, int hits)
    {
        if (!frame.AoeDisabled && hits >= 2)
            return level >= EnhancedKassatsuLevel ? MudraGoal.Goka : level >= ChiLevel ? MudraGoal.Katon : MudraGoal.Fuma;

        if (level >= EnhancedKassatsuLevel && level >= JinLevel)
            return MudraGoal.Hyosho;

        return level >= ChiLevel ? MudraGoal.Raiton : MudraGoal.Fuma;
    }

    private static MudraGoal ChooseStandardMudraGoal(
        ICombatFrame frame,
        byte level,
        int hits,
        long fightRemainingMs,
        long downtimeInMs)
    {
        if (level < ChiLevel)
            return MudraGoal.Fuma;

        if (!frame.AoeDisabled && hits >= 3)
        {
            if (level >= JinLevel && !HasStatus(frame, DotonStatus) && fightRemainingMs >= 12_000 && downtimeInMs >= 12_000)
                return MudraGoal.Doton;
            return MudraGoal.Katon;
        }

        return MudraGoal.Raiton;
    }

    private static bool CanStartGoal(
        ICombatFrame frame,
        MudraGoal goal,
        EntitySnapshot? target,
        float? distance,
        int hits) => goal switch
    {
        MudraGoal.Doton => hits > 0 && !frame.AoeDisabled,
        MudraGoal.Hyosho or MudraGoal.Fuma => target is not null && distance is <= NinjutsuLongReach,
        MudraGoal.Katon or MudraGoal.Goka or MudraGoal.Raiton or MudraGoal.Suiton => target is not null && distance is <= RangedReach,
        _ => false
    };

    private static bool TryPickRaiju(
        ICombatFrame frame,
        EntitySnapshot? target,
        bool withinMeleeRange,
        float? distance,
        ActionTarget hostile,
        out ResolverResult result)
    {
        if (ReadyOnTarget(frame, FleetingRaiju, target, withinMeleeRange))
        {
            result = IntentBuild.Gcd(FleetingRaiju.Key, hostile);
            return true;
        }

        if (ReadyOnTarget(frame, ForkedRaiju, target, distance is <= RangedReach))
        {
            result = IntentBuild.Gcd(ForkedRaiju.Key, hostile);
            return true;
        }

        result = ResolverResult.NoDecision;
        return false;
    }

    private static ActionCatalogEntry? PickCombo(
        ICombatFrame frame,
        byte level,
        EntitySnapshot? target,
        bool withinMeleeRange,
        int hits,
        byte kazematoi,
        bool inBurst,
        long fightRemainingMs,
        uint combo)
    {
        if (hits > 0 && level >= HakkeMujinsatsuLevel && combo == DeathBlossom.CanonicalId && Ready(frame, HakkeMujinsatsu))
            return HakkeMujinsatsu;

        var preferAreaCombo = !frame.AoeDisabled && level >= DeathBlossomLevel
            && (hits >= 3 || (hits == 2 && target is { IsHostile: true, IsBoss: not true, IsDummy: not true }));
        if (preferAreaCombo && Ready(frame, DeathBlossom))
            return DeathBlossom;

        if (combo == GustSlash.CanonicalId)
        {
            var needKazematoi = level >= ArmorCrushLevel
                && fightRemainingMs > 18_000
                && (kazematoi == 0 || (kazematoi <= 2 && !inBurst));
            if (needKazematoi && ReadyOnTarget(frame, ArmorCrush, target, withinMeleeRange))
                return ArmorCrush;

            if (ReadyOnTarget(frame, AeolianEdge, target, withinMeleeRange))
                return AeolianEdge;

            if (ReadyOnTarget(frame, ArmorCrush, target, withinMeleeRange))
                return ArmorCrush;
        }

        if (combo == SpinningEdge.CanonicalId && level >= GustSlashLevel && ReadyOnTarget(frame, GustSlash, target, withinMeleeRange))
            return GustSlash;

        return ReadyOnTarget(frame, SpinningEdge, target, withinMeleeRange) ? SpinningEdge : null;
    }

    private static bool TryPickNinkiSpender(
        ICombatFrame frame,
        byte level,
        EntitySnapshot? target,
        bool withinMeleeRange,
        float? distance,
        int hits,
        bool hasHigi,
        bool hasMeisui,
        ActionTarget hostile,
        out ResolverResult result)
    {
        if (hasHigi && level >= HigiLevel)
        {
            var areaThreshold = hasMeisui ? 3 : 2;
            if (!frame.AoeDisabled && hits >= areaThreshold
                && ReadyOnTarget(frame, DeathfrogMedium, target, distance is <= NinjutsuLongReach))
            {
                result = IntentBuild.Ogcd(DeathfrogMedium.Key, target: hostile);
                return true;
            }

            if (ReadyOnTarget(frame, ZeshoMeppo, target, withinMeleeRange))
            {
                result = IntentBuild.Ogcd(ZeshoMeppo.Key, target: hostile);
                return true;
            }

            if (!frame.AoeDisabled && hits > 0
                && ReadyOnTarget(frame, DeathfrogMedium, target, distance is <= NinjutsuLongReach))
            {
                result = IntentBuild.Ogcd(DeathfrogMedium.Key, target: hostile);
                return true;
            }
        }

        var bhavaThreshold = hasMeisui ? 3 : 2;
        if (!frame.AoeDisabled && (hits >= bhavaThreshold || level < BhavacakraLevel)
            && hits > 0
            && ReadyOnTarget(frame, HellfrogMedium, target, distance is <= NinjutsuLongReach))
        {
            result = IntentBuild.Ogcd(HellfrogMedium.Key, target: hostile);
            return true;
        }

        if (ReadyOnTarget(frame, Bhavacakra, target, withinMeleeRange))
        {
            result = IntentBuild.Ogcd(Bhavacakra.Key, target: hostile);
            return true;
        }

        if (!frame.AoeDisabled && hits > 0
            && ReadyOnTarget(frame, HellfrogMedium, target, distance is <= NinjutsuLongReach))
        {
            result = IntentBuild.Ogcd(HellfrogMedium.Key, target: hostile);
            return true;
        }

        result = ResolverResult.NoDecision;
        return false;
    }

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : (long)HastedGcdRecastMs;

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Ninja, MinLevel, MaxLevel, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        Ready(frame, action) && CanReach(frame, action, target, withinRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && (withinRange || frame.IsActionTargetReachable(action.Key, enemy.ObjectId) == true);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    private static byte MudraStacks(ICombatFrame frame) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, MudraStatus) is { RemainingMs: null or > 0 } mudra
            ? mudra.Stacks ?? 0
            : (byte)0;

    private static long CooldownRemaining(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key)?.CooldownRemainingMs ?? long.MaxValue;

    private static bool HasTargetDebuff(ICombatFrame frame, EntitySnapshot? target, uint statusId) =>
        target is { } enemy
        && FrameQuery.Status(frame, enemy.ObjectId, statusId) is { RemainingMs: null or > 0 } status
        && status.SourceObjectId == frame.Player.ObjectId;

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    private static int NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        var circle = new AoeCircle(position, AoeCircleRadius);
        return FrameQuery.CountHostileHits(frame, circle);
    }
}
