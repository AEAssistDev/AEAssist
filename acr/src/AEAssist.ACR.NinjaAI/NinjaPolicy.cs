using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using AEAssist4.Jobs.Ninja;
using static AEAssist4.Jobs.Ninja.NinjaActions;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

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
    private const long PrePullSuitonReleaseMs = 1_300;
    private const long CountdownCancelThresholdMs = 1_000;
    private const long BurstHoldWindowMs = 8_500;
    private const long BurstHoldArriveThresholdMs = 1_500;

    private const long StationaryDotonThresholdMs = 1_500;
    private const byte MeleeComboMasteryLevel = 94;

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
    private long? _lastPrePullCountdownMs;
    private long _trashCacheSampledAtMs = long.MinValue;
    private ulong _trashCacheSessionId;
    private ReadOnlyMemory<EntitySnapshot> _trashCacheEntities;
    private ulong _trashCacheTargetId;
    private DungeonPackMetrics _trashCacheValue;
    private long _raidCacheSampledAtMs = long.MinValue;
    private ulong _raidCacheSessionId;
    private ReadOnlyMemory<StatusSnapshot> _raidCacheStatuses;
    private ulong _raidCacheTargetId;
    private long _raidCacheRemainingMs;

    public void Reset()
    {
        _mudraGoal = MudraGoal.None;
        _lastPrePullCountdownMs = null;
        _trashCacheSampledAtMs = long.MinValue;
        _trashCacheSessionId = 0;
        _trashCacheEntities = default;
        _trashCacheTargetId = 0;
        _trashCacheValue = default;
        _raidCacheSampledAtMs = long.MinValue;
        _raidCacheSessionId = 0;
        _raidCacheStatuses = default;
        _raidCacheTargetId = 0;
        _raidCacheRemainingMs = 0;
    }

    public void Observe(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat == true)
        {
            _lastPrePullCountdownMs = null;
            return;
        }

        if (frame.Encounter.CountdownRemainingMs is > 0 and var activeCountdown)
        {
            _lastPrePullCountdownMs = activeCountdown;
            return;
        }

        if (frame.Encounter.CountdownRemainingMs is 0)
        {
            _lastPrePullCountdownMs = 0;
            return;
        }

        if (_lastPrePullCountdownMs is > CountdownCancelThresholdMs)
        {
            Reset();
            return;
        }

        // 取消倒计时后双方仍脱战且无激活结印时宿主不再调度 GCD，不能等到下次结印才清理旧意图。
        if (_mudraGoal != MudraGoal.None
            && frame.ExecutionWindow.PrePullOpenMs is not > 0
            && !FrameQuery.IsCurrentTargetInCombat(frame)
            && !HasStatus(frame, MudraStatus))
            Reset();
    }

    public ResolverResult Pull(ICombatFrame frame, IResolverContext? context = null)
    {
        if (!TryLevel(frame, out var level)
            || level < HideLevel
            || level < TenLevel
            || frame.Encounter.InCombat == true
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || frame.ExecutionWindow.PrePullOpenMs is > 0
            || frame.Player.IsDead == true
            || frame.Encounter.IsBetweenAreas == true
            || frame.Encounter.DutyState == DutyState.Complete
            || HasStatus(frame, MudraStatus)
            || HasStatus(frame, TenChiJinStatus)
            || HasStatus(frame, HideStatus)
            || !SettingQuery.ReadBoolOrDefault(context, NinjaSettings.AutoHide, true))
        {
            return ResolverResult.NoDecision;
        }

        var tenState = FrameQuery.Action(frame, Ten.Key);
        if (tenState is { CurrentCharges: < 2 }
            && (frame.ExecutionWindow.CanSubmitOgcd || frame.ExecutionWindow.CanSubmitIdleOgcd)
            && Ready(frame, Hide))
        {
            return ResolverResult.Execute(IntentBuild.Ogcd(Hide.Key, target: ActionTarget.Self).Intent with { AllowIdleOgcd = true });
        }

        return ResolverResult.NoDecision;
    }

    internal byte EvaluateDesiredPositional(
        ICombatFrame frame,
        ICallbackContext? context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null)
    {
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || HasStatus(frame, TrueNorthStatus)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        var predicted = PickGcd(frame, context, timeline, motion, forecast: true);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    public ResolverResult Gcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null)
    {
        Observe(frame);
        return PickGcd(frame, context, timeline, motion, forecast: false);
    }

    internal ResolverResult PickGcd(
        ICombatFrame frame,
        ICallbackContext? context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null,
        bool forecast = false)
    {
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;

        // 倒计时预备水遁开怪：仅在启用倒计时开关且面对首领/木桩时于开怪前结印释放。
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown && target is not { InCombat: true })
        {
            if (forecast
                || !SettingQuery.ReadBoolOrDefault(context, NinjaSettings.CountdownPull, true)
                || target is not ({ IsBoss: true } or { IsDummy: true }))
            {
                return ResolverResult.NoDecision;
            }

            if (HasStatus(frame, MudraStatus))
                return ContinuePrePullSuiton(frame, level, target, distance, hostile, countdown);

            if (countdown <= PrePullMudraLeadMs
                && target is { } prePullTarget
                && TargetQuery.CanReach(frame, Ninjutsu.Key, prePullTarget.ObjectId, distance is <= RangedReach)
                && frame.ExecutionWindow.AnimationLockRemainingMs is not > 0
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

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
        {
            if (forecast)
                return ResolverResult.NoDecision;
            if (_mudraGoal == MudraGoal.Suiton && _lastPrePullCountdownMs is <= CountdownCancelThresholdMs
                && HasStatus(frame, MudraStatus)
                && SettingQuery.ReadBoolOrDefault(context, NinjaSettings.CountdownPull, true)
                && target is ({ IsBoss: true } or { IsDummy: true }))
                return ContinuePrePullSuiton(frame, level, target, distance, hostile, 0);
            if (!HasStatus(frame, MudraStatus))
                _mudraGoal = MudraGoal.None;
            if (target is not { InCombat: true })
                return ResolverResult.NoDecision;
        }

        var selfHits = NearbyTargets(frame);
        var targetAoeHits = frame.AoeDisabled
            ? 0
            : TargetQuery.CountHostileInCircle(frame.Entities.Span, target?.PositionYalms, AoeCircleRadius);
        var pack = target is { } trashTarget ? MeasureTrashCached(frame, trashTarget) : default;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, NinjaSettings.DungeonSaveBurst, true);
        var trashDyingSave = pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();
        var dotonStationaryOk = frame.Player.IsMoving != true
            && (!pack.IsDungeonTrash || (IsSettledForDoton(frame, motion) && !pack.IsDyingPack()));
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 4 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        // 1. 天地人连发阶段：严格按 1 -> 2 -> 3 步完成，绝不穿插其他技能打断。
        if (HasStatus(frame, TenChiJinStatus))
            return PickTenChiJinStep(frame, target, distance, selfHits, hostile, dotonStationaryOk, forecast);

        // 2. 已进入结印状态：必须完成当前忍术手势并施放忍术。
        if (HasStatus(frame, MudraStatus))
            return ContinueMudra(frame, level, target, distance, selfHits, targetAoeHits, dotonStationaryOk, hostile, fightRemainingMs, forecast);

        if (!forecast)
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
        var raid = NinjaPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst,
            ReadRaidBuffRemainingCached(frame, target?.ObjectId));
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var inBurst = inOwnBurst || raid.RemainingMs > ProcMarginMs;

        // 3. 生杀予夺期间优先打出强化忍术（冰晶乱流/劫火灭却）。
        if (kassatsu > 0 && Ready(frame, Ten, forecast))
        {
            var goal = ChooseKassatsuGoal(frame, level, targetAoeHits);
            if (CanStartGoal(frame, goal, target, distance, selfHits))
                return StartMudra(frame, goal, forecast);
        }

        // 4. 满层月影雷兽或临期预备：优先消耗以防与下一发雷遁互相覆盖。
        if (raijuStacks > 0)
        {
            var urgentRaiju = raijuRemaining <= 2 * gcdMs + ProcMarginMs
                || raijuStacks >= 3
                || downtimeSoon
                || dumpBeforeFightEnd;
            if ((urgentRaiju || (inBurst && kassatsu == 0))
                && TryPickRaiju(frame, target, withinMeleeRange, distance, hostile, forecast, out var raijuResult))
            {
                return raijuResult;
            }
        }

        // 5. 残影镰鼬：爆发期内或临期倾泻（含 +10 忍气，不破坏普通连击）。
        if (kamaitachiRemaining > 0
            && (inBurst || kamaitachiRemaining <= 2 * gcdMs + ProcMarginMs || downtimeSoon || dumpBeforeFightEnd
                || (!expectedSoon && kamaitachiRemaining <= 12_000 && ninki <= NinkiCap - 10))
            && ReadyOnTarget(frame, PhantomKamaitachi, target, distance is <= RangedReach, forecast))
        {
            return IntentBuild.Gcd(PhantomKamaitachi.Key, hostile);
        }

        // 6. 忍术结印决策：水遁预备百雷铳、多目标土遁/火遁、或防充能溢出/爆发期雷遁。
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        if (level >= NinjutsuLevel && Ready(frame, Ten, forecast))
        {
            var mudraState = FrameQuery.Action(frame, Ten.Key);
            var nearCap = NearChargeCap(mudraState, 2 * gcdMs + 1500);
            var needSuiton = !frame.BurstDisabled
                && !trashDyingSave
                && level >= JinLevel
                && shadowWalker == 0
                && !HasStatus(frame, HideStatus)
                && kunaiCd <= SuitonPrepLeadMs
                && fightRemainingMs > 10_000
                && !downtimeSoon;

            if (needSuiton && CanStartGoal(frame, MudraGoal.Suiton, target, distance, selfHits))
                return StartMudra(frame, MudraGoal.Suiton, forecast);

            // 只剩一层且下一层赶不上百雷铳时，留给水遁，不提前打空。
            var reserveSuiton = !frame.BurstDisabled && level >= JinLevel && shadowWalker == 0
                && kunaiCd > SuitonPrepLeadMs && kunaiCd < MudraRecastMs
                && mudraState is { CurrentCharges: 1, NextChargeRemainingMs: { } next } && next > kunaiCd;
            var shouldSpendMudra = inBurst
                || nearCap
                || dumpBeforeFightEnd
                || downtimeSoon
                || (!expectedSoon && kunaiCd > SuitonPrepLeadMs + 3_000 && raijuStacks < 3);

            if (shouldSpendMudra && (!reserveSuiton || dumpBeforeFightEnd))
            {
                var goal = ChooseStandardMudraGoal(frame, level, selfHits, targetAoeHits, dotonStationaryOk, fightRemainingMs, downtimeInMs);
                if (goal != MudraGoal.None && CanStartGoal(frame, goal, target, distance, selfHits))
                    return StartMudra(frame, goal, forecast);
            }
        }

        // 7. 近身战技会清空全部雷兽预备。忍术与镰鼬之后、普通连击之前必须先用雷兽。
        if (raijuStacks > 0
            && TryPickRaiju(frame, target, withinMeleeRange, distance, hostile, forecast, out var regularRaiju))
        {
            return regularRaiju;
        }

        // 8. 基础连击：按等级和土遁追加攻击选择单体或范围。
        var comboAction = PickCombo(frame, level, target, withinMeleeRange, selfHits, kazematoi, inBurst, fightRemainingMs, combo, forecast);
        if (comboAction is { } selectedCombo)
            return WeaponSkill(selectedCombo, hostile);

        // 9. 远离近战且无忍术/雷兽/镰鼬可用时以飞刀保持 GCD 运转。
        if (ReadyOnTarget(frame, ThrowingDagger, target, distance is <= RangedReach, forecast))
            return IntentBuild.Gcd(ThrowingDagger.Key, hostile);

        return ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        // 结印或天地人期间严禁插入任何能力技，否则会立刻打断忍术或结印失败（变兔子）。
        if (HasStatus(frame, MudraStatus) || HasStatus(frame, TenChiJinStatus))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var meleeReachable = CanReach(frame, SpinningEdge, target, withinMeleeRange);

        if (NinjaMitigation.Personal(frame, meleeReachable) is { } mitigation)
            return mitigation;

        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var selfHits = NearbyTargets(frame);
        var targetAoeHits = frame.AoeDisabled
            ? 0
            : TargetQuery.CountHostileInCircle(frame.Entities.Span, target?.PositionYalms, AoeCircleRadius);
        var frogHits = frame.AoeDisabled
            ? 0
            : TargetQuery.CountHostileInCircle(frame.Entities.Span, target?.PositionYalms, HellfrogRadius);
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
        var raid = NinjaPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst,
            ReadRaidBuffRemainingCached(frame, target?.ObjectId));
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var holdBurstForRaid = raid.ExpectedInMs is > BurstHoldArriveThresholdMs and <= BurstHoldWindowMs && !dumpBeforeFightEnd;
        var inBurst = inOwnBurst || raid.RemainingMs > ProcMarginMs;
        var kunaiCd = CooldownRemaining(frame, TrickAttack);
        var dokumoriCd = CooldownRemaining(frame, Mug);
        var bunshinCd = CooldownRemaining(frame, Bunshin);
        var burstAllowed = !frame.BurstDisabled && (timeline?.IsBurstAllowed(timelineNowMs) ?? true);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, NinjaSettings.DungeonSaveBurst, true);
        var pack = target is { } targetEnemy ? MeasureTrashCached(frame, targetEnemy) : default;
        var trashSave = pack.IsDungeonTrash && saveBurst;
        var holdLongTrashBurst = trashSave && !pack.HasHealthyPack();
        var holdShortTrashBurst = trashSave && pack.IsDyingPack();

        // 0. 身位真北补偿：目标非全向且下一发真实 GCD 需要背/侧身位（旋风刃/强甲破点突，排除 AoE/雷兽/忍术）时自动开启。
        if (level >= TrueNorthLevel
            && target is not { IsOmnidirectional: true }
            && SettingQuery.ReadBoolOrDefault(context, NinjaSettings.AutoTrueNorth, true)
            && !HasStatus(frame, TrueNorthStatus)
            && frame.Player.Combo is { RemainingMs: > 0, LastActionId: var comboId }
            && comboId == GustSlash.CanonicalId
            && Ready(frame, TrueNorth)
            && NearChargeCap(FrameQuery.Action(frame, TrueNorth.Key), 3 * gcdMs)
            && EvaluateDesiredPositional(frame, context, timeline, motion) is JobActionPositional.Rear or JobActionPositional.Flank)
        {
            return SelfOgcd(TrueNorth);
        }

        // 1. 预防夺取/介毒之术 +40 忍气溢出：若忍气 > 60 且即将施放夺取/介毒之术，先泄一次忍气。
        if (ninki > NinkiCap - 40
            && level >= NinkiMasteryLevel
            && dokumoriCd <= gcdMs
            && burstAllowed
            && !holdBurstForRaid
            && !holdLongTrashBurst
            && TryPickNinkiSpender(frame, level, target, withinMeleeRange, distance, frogHits, hasHigi, hasMeisui, hostile, out var preDokumoriSpend))
        {
            return preDokumoriSpend;
        }

        // 2. 天理人道（天地人后续 1100 威力高优先范围能力技）。
        if (hasTenriReady && ReadyOnTarget(frame, TenriJindo, target, distance is <= RangedReach))
            return IntentBuild.Ogcd(TenriJindo.Key, target: hostile);

        // 3. 介毒之术 / 夺取（120s 团辅 5% 易伤 + 40 忍气 + 秘技预备）。
        if (burstAllowed && !holdBurstForRaid && !holdLongTrashBurst)
        {
            var mugReach = level >= DokumoriLevel ? DokumoriRange : MeleeRange;
            if (ReadyOnTarget(frame, Mug, target, distance <= mugReach))
                return IntentBuild.Ogcd(Mug.Key, target: hostile);
        }

        // 4. 百雷铳 / 攻其不备（60s 核心个人 +10% 增伤，需忍隐或隐遁）。
        if (burstAllowed && !holdBurstForRaid && !holdShortTrashBurst
            && (shadowWalker > 0 || HasStatus(frame, HideStatus))
            && ReadyOnTarget(frame, TrickAttack, target, withinMeleeRange))
        {
            return IntentBuild.Ogcd(TrickAttack.Key, target: hostile);
        }

        // 5. 双数分钟爆发药（可选开关）。
        if (burstAllowed && !holdLongTrashBurst && meleeReachable && inBurst
            && target is ({ IsBoss: true } or { IsDummy: true })
            && NinjaPartyBurst.Phase(frame) is <= 22_000
            && SettingQuery.ReadBoolOrDefault(context, NinjaSettings.Potion, false)
            && FrameQuery.ActionReady(frame, Potion.Key))
        {
            return IntentBuild.Potion(Potion.Key);
        }

        // 6. 生杀予夺（60s 冷却）：与百雷铳对齐或在百雷铳窗口中开启。
        var kassatsuGoal = ChooseKassatsuGoal(frame, level, targetAoeHits);
        var kassatsuRange = kassatsuGoal is MudraGoal.Hyosho or MudraGoal.Fuma ? NinjutsuLongReach : RangedReach;
        if (burstAllowed && !holdBurstForRaid && !holdShortTrashBurst
            && level >= KassatsuLevel
            && target is { } kassatsuTarget
            && TargetQuery.CanReach(frame, Ninjutsu.Key, kassatsuTarget.ObjectId, distance <= kassatsuRange)
            && TargetQuery.IsReachableOrUnknown(frame, kassatsuRange > RangedReach ? HellfrogMedium.Key : ThrowingDagger.Key, kassatsuTarget.ObjectId)
            && (inBurst || kunaiCd > 15_000 || dumpBeforeFightEnd)
            && Ready(frame, Kassatsu))
        {
            return SelfOgcd(Kassatsu);
        }

        // 7. 天地人（120s 冷却）：在生杀予夺未激活时对齐爆发窗释放三连忍术；必须静止（四人本小怪需站定 >=1.5s）。
        if (burstAllowed && !holdBurstForRaid && !holdLongTrashBurst
            && level >= TenChiJinLevel
            && frame.Player.IsMoving != true
            && (!pack.IsDungeonTrash || IsSettledForDoton(frame, motion))
            && !HasStatus(frame, KassatsuStatus)
            && (inBurst || kunaiCd > 15_000 || dumpBeforeFightEnd)
            && target is { } tcjTarget
            && TargetQuery.CanReach(frame, ThrowingDagger.Key, tcjTarget.ObjectId, distance is <= RangedReach)
            && Ready(frame, TenChiJin))
        {
            return SelfOgcd(TenChiJin);
        }

        // 8. 分身之术（90s 冷却，消耗 50 忍气）。
        if (burstAllowed && !holdBurstForRaid && !holdLongTrashBurst
            && level >= BunshinLevel
            && ninki >= NinkiCost
            && (meleeReachable || selfHits > 0)
            && (inBurst || kunaiCd > 15_000 || ninki >= 80 || dumpBeforeFightEnd)
            && Ready(frame, Bunshin))
        {
            return SelfOgcd(Bunshin);
        }

        // 9. 梦幻三段 / 断绝（60s 冷却）：优先落进百雷铳或团辅窗口。
        if (level >= AssassinateLevel
            && !holdShortTrashBurst
            && (inBurst || kunaiCd > 15_000 || dumpBeforeFightEnd || downtimeSoon)
            && ReadyOnTarget(frame, Assassinate, target, withinMeleeRange))
        {
            return IntentBuild.Ogcd(Assassinate.Key, target: hostile);
        }

        // 10. 命水（120s 冷却）：将富余忍隐转化为 +50 忍气与命水增益（不抢百雷铳所需的忍隐，且防忍气溢出）。
        if (level >= MeisuiLevel
            && !holdLongTrashBurst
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
                || (!expectedSoon && level >= MeisuiLevel && !holdLongTrashBurst && shadowWalker > 0 && kunaiCd > 14_000 && Ready(frame, Meisui))
                || (!expectedSoon && (level < BunshinLevel || bunshinCd > 6_000) && kunaiCd > 10_000);
            if (spendNow
                && TryPickNinkiSpender(frame, level, target, withinMeleeRange, distance, frogHits, hasHigi, hasMeisui, hostile, out var spender))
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
        if (level < JinLevel || _mudraGoal != MudraGoal.Suiton)
            return ResolverResult.NoDecision;
        return ResolveMudra(frame, MudraGoal.Suiton, target, distance, hostile, countdown);
    }

    private ResolverResult StartMudra(ICombatFrame frame, MudraGoal goal, bool forecast = false)
    {
        var firstMudra = goal is MudraGoal.Katon or MudraGoal.Goka ? Chi : Ten;
        if (!Ready(frame, firstMudra, forecast) || (!forecast && frame.ExecutionWindow.AnimationLockRemainingMs is > 0))
            return ResolverResult.NoDecision;
        if (!forecast)
            _mudraGoal = goal;
        return IntentBuild.Gcd(firstMudra.Key, ActionTarget.Self);
    }

    private ResolverResult ContinueMudra(
        ICombatFrame frame,
        byte level,
        EntitySnapshot? target,
        float? distance,
        int selfHits,
        int targetAoeHits,
        bool dotonStationaryOk,
        ActionTarget hostile,
        long fightRemainingMs,
        bool forecast = false)
    {
        var goal = _mudraGoal != MudraGoal.None
            ? _mudraGoal
            : HasStatus(frame, KassatsuStatus)
                ? ChooseKassatsuGoal(frame, level, targetAoeHits)
                : ChooseStandardMudraGoal(frame, level, selfHits, targetAoeHits, dotonStationaryOk, fightRemainingMs, long.MaxValue);

        return ResolveMudra(frame, goal, target, distance, hostile, forecast: forecast);
    }

    private static ResolverResult ResolveMudra(ICombatFrame frame, MudraGoal goal, EntitySnapshot? target,
        float? distance, ActionTarget hostile, long? countdown = null, bool forecast = false)
    {
        // 真机 496 从低位开始每两位一印。只续合法前缀；变招与状态不同步时等待下一帧。
        var seals = MudraStacks(frame);
        var resolved = FrameQuery.Action(frame, Ninjutsu.Key)?.ResolvedId;
        var current = seals switch
        {
            1 or 2 or 3 => FumaShurikenId,
            6 or 7 => HasStatus(frame, KassatsuStatus) && goal == MudraGoal.Goka ? GokaMekkyakuId : KatonId,
            9 or 11 => RaitonId,
            13 or 14 => HasStatus(frame, KassatsuStatus) && goal == MudraGoal.Hyosho ? HyoshoRanryuId : HyotonId,
            30 or 27 => HutonId,
            45 or 39 => DotonId,
            57 or 54 => SuitonId,
            _ => 0u
        };
        if (current == 0 || (resolved != Ninjutsu.CanonicalId && resolved != current))
            return ResolverResult.NoDecision;

        ActionCatalogEntry? next = (seals, goal) switch
        {
            (1, MudraGoal.Suiton or MudraGoal.Raiton) => Chi,
            (1, MudraGoal.Doton or MudraGoal.Hyosho) => Jin,
            (2, MudraGoal.Katon or MudraGoal.Goka) => Ten,
            (9, MudraGoal.Suiton) => Jin,
            (13, MudraGoal.Doton) => Chi,
            _ => null
        };
        if (next is { } seal)
            return Ready(frame, seal, forecast) ? IntentBuild.Gcd(seal.Key, ActionTarget.Self, prePull: countdown > 0) : ResolverResult.NoDecision;

        if (countdown is { } remaining && (remaining > PrePullSuitonReleaseMs || current != SuitonId))
            return ResolverResult.NoDecision;
        if (current == DotonId)
            return Ready(frame, Ninjutsu, forecast) ? IntentBuild.Gcd(Ninjutsu.Key, ActionTarget.Self) : ResolverResult.NoDecision;
        var range = current is FumaShurikenId or HyoshoRanryuId ? NinjutsuLongReach : RangedReach;
        return ReadyOnTarget(frame, Ninjutsu, target, distance <= range, forecast)
            ? IntentBuild.Gcd(Ninjutsu.Key, hostile, prePull: countdown > 0)
            : ResolverResult.NoDecision;
    }

    private static ResolverResult PickTenChiJinStep(
        ICombatFrame frame, EntitySnapshot? target, float? distance, int selfHits, ActionTarget hostile, bool dotonStationaryOk, bool forecast = false)
    {
        // 真机各忍术可同时显示可用，不能靠 Ready 顺序推断进度。按已结印锁定后续路线。
        var area = selfHits >= 3 && !frame.AoeDisabled && !HasStatus(frame, DotonStatus) && dotonStationaryOk;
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
        if (step is not { } action || !Ready(frame, action, forecast))
            return ResolverResult.NoDecision;
        if (action == TcjDoton)
            return IntentBuild.Gcd(action.Key, ActionTarget.Self);
        return CanReach(frame, action, target, distance <= (action == TcjFuma || action == TcjFumaJin ? NinjutsuLongReach : RangedReach))
            ? IntentBuild.Gcd(action.Key, hostile) : ResolverResult.NoDecision;
    }

    private static MudraGoal ChooseKassatsuGoal(ICombatFrame frame, byte level, int targetAoeHits)
    {
        if (!frame.AoeDisabled && targetAoeHits >= 2)
            return level >= EnhancedKassatsuLevel ? MudraGoal.Goka : level >= ChiLevel ? MudraGoal.Katon : MudraGoal.Fuma;

        if (level >= EnhancedKassatsuLevel && level >= JinLevel)
            return MudraGoal.Hyosho;

        return level >= ChiLevel ? MudraGoal.Raiton : MudraGoal.Fuma;
    }

    private static MudraGoal ChooseStandardMudraGoal(
        ICombatFrame frame,
        byte level,
        int selfHits,
        int targetAoeHits,
        bool dotonStationaryOk,
        long fightRemainingMs,
        long downtimeInMs)
    {
        if (level < ChiLevel)
            return MudraGoal.Fuma;

        if (!frame.AoeDisabled)
        {
            if (selfHits >= 3 && dotonStationaryOk && level >= JinLevel && !HasStatus(frame, DotonStatus)
                && fightRemainingMs >= 12_000 && downtimeInMs >= 12_000)
                return MudraGoal.Doton;
            if (targetAoeHits >= 3)
                return MudraGoal.Katon;
        }

        return MudraGoal.Raiton;
    }

    private static bool CanStartGoal(
        ICombatFrame frame,
        MudraGoal goal,
        EntitySnapshot? target,
        float? distance,
        int selfHits) => goal switch
    {
        MudraGoal.Doton => selfHits > 0 && !frame.AoeDisabled,
        MudraGoal.Hyosho or MudraGoal.Fuma => target is { } longTarget
            && TargetQuery.CanReach(frame, Ninjutsu.Key, longTarget.ObjectId, distance is <= NinjutsuLongReach)
            && TargetQuery.IsReachableOrUnknown(frame, HellfrogMedium.Key, longTarget.ObjectId),
        MudraGoal.Katon or MudraGoal.Goka or MudraGoal.Raiton or MudraGoal.Suiton => target is { } rangedTarget
            && TargetQuery.CanReach(frame, Ninjutsu.Key, rangedTarget.ObjectId, distance is <= RangedReach)
            && TargetQuery.IsReachableOrUnknown(frame, ThrowingDagger.Key, rangedTarget.ObjectId),
        _ => false
    };

    private static bool TryPickRaiju(
        ICombatFrame frame,
        EntitySnapshot? target,
        bool withinMeleeRange,
        float? distance,
        ActionTarget hostile,
        bool forecast,
        out ResolverResult result)
    {
        if (ReadyOnTarget(frame, FleetingRaiju, target, withinMeleeRange, forecast))
        {
            result = IntentBuild.Gcd(FleetingRaiju.Key, hostile);
            return true;
        }

        if (!frame.IsProactiveAttack
            && frame.WorldHints.IsDashSafe != false
            && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement
            && ReadyOnTarget(frame, ForkedRaiju, target, distance is <= RangedReach, forecast))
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
        uint combo,
        bool forecast)
    {
        if (hits > 0 && level >= HakkeMujinsatsuLevel && combo == DeathBlossom.CanonicalId && Ready(frame, HakkeMujinsatsu, forecast))
            return HakkeMujinsatsu;

        // 94 级单体连击强化后，三目标无土遁时仍以单体为优。够不到单体时保留范围输出。
        var areaThreshold = level >= MeleeComboMasteryLevel && !HasStatus(frame, DotonStatus) ? 4 : 3;
        var preferAreaCombo = !frame.AoeDisabled && level >= DeathBlossomLevel
            && (hits >= areaThreshold || (hits >= 2 && !CanReach(frame, SpinningEdge, target, withinMeleeRange)));
        if (preferAreaCombo && Ready(frame, DeathBlossom, forecast))
            return DeathBlossom;

        if (combo == GustSlash.CanonicalId)
        {
            var needKazematoi = level >= ArmorCrushLevel
                && (kazematoi == 0 || (kazematoi <= 2 && !inBurst && fightRemainingMs > 18_000));
            if (needKazematoi && ReadyOnTarget(frame, ArmorCrush, target, withinMeleeRange, forecast))
                return ArmorCrush;

            if (ReadyOnTarget(frame, AeolianEdge, target, withinMeleeRange, forecast))
                return AeolianEdge;

            if (ReadyOnTarget(frame, ArmorCrush, target, withinMeleeRange, forecast))
                return ArmorCrush;
        }

        if (combo == SpinningEdge.CanonicalId && level >= GustSlashLevel && ReadyOnTarget(frame, GustSlash, target, withinMeleeRange, forecast))
            return GustSlash;

        return ReadyOnTarget(frame, SpinningEdge, target, withinMeleeRange, forecast) ? SpinningEdge : null;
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

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var id)
            && Accepts(action, id))
            return true;

        return forecast
            && ActionReadyQuery.TryReadyByResolved(state, action,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future)
            && Accepts(action, future);
    }

    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange, bool forecast = false) =>
        Ready(frame, action, forecast) && CanReach(frame, action, target, withinRange);

    private DungeonPackMetrics MeasureTrashCached(ICombatFrame frame, in EntitySnapshot target)
    {
        if (_trashCacheSampledAtMs == frame.Header.SampledAtMs
            && _trashCacheSessionId == frame.Header.RuntimeSessionId
            && _trashCacheTargetId == target.ObjectId
            && _trashCacheEntities.Equals(frame.Entities))
        {
            return _trashCacheValue;
        }

        var metrics = DungeonTrashQuery.Measure(frame, target);
        _trashCacheSampledAtMs = frame.Header.SampledAtMs;
        _trashCacheSessionId = frame.Header.RuntimeSessionId;
        _trashCacheTargetId = target.ObjectId;
        _trashCacheEntities = frame.Entities;
        _trashCacheValue = metrics;
        return metrics;
    }

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong? targetObjectId)
    {
        var targetId = targetObjectId is > 0 ? targetObjectId.Value : 0UL;
        if (_raidCacheSampledAtMs == frame.Header.SampledAtMs
            && _raidCacheSessionId == frame.Header.RuntimeSessionId
            && _raidCacheTargetId == targetId
            && _raidCacheStatuses.Equals(frame.Statuses))
        {
            return _raidCacheRemainingMs;
        }

        var remaining = RaidBuffQuery.ActiveRemainingMs(frame, targetObjectId);
        _raidCacheSampledAtMs = frame.Header.SampledAtMs;
        _raidCacheSessionId = frame.Header.RuntimeSessionId;
        _raidCacheTargetId = targetId;
        _raidCacheStatuses = frame.Statuses;
        _raidCacheRemainingMs = remaining;
        return remaining;
    }

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    private static bool IsSettledForDoton(ICombatFrame frame, MotionStateTracker? motion) =>
        motion?.IsSettled(frame, StationaryDotonThresholdMs) ?? (frame.Player.IsMoving != true);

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
        && FrameQuery.OwnedStatusRemaining(frame, enemy.ObjectId, statusId) is > 0;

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
