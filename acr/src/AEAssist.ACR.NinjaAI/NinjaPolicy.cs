using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Ninja.NinjaActions;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>
/// 忍者 7.58 跨帧状态与纯优先级调度：管理倒计时水遁、结印目标追踪及 GCD/oGCD 优先级链求值（零堆分配）。
/// </summary>
internal sealed class NinjaPolicy
{
    private const long ProcMarginMs = 250;
    private const long PrePullMudraLeadMs = 3_500;
    private const long PrePullSuitonReleaseMs = 1_300;
    private const long CountdownCancelThresholdMs = 1_000;
    private const long BurstHoldWindowMs = 8_500;
    private const long BurstHoldArriveThresholdMs = 1_500;
    private const long StationaryDotonThresholdMs = 1_500;

    internal enum MudraGoal : byte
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

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 8_500,
        ReactiveBurstEndMs: 24_000,
        CarryHorizonMs: 15_000);

    private MudraGoal _mudraGoal;
    private long? _lastPrePullCountdownMs;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _trashMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    public void Reset()
    {
        _mudraGoal = MudraGoal.None;
        _lastPrePullCountdownMs = null;
        _trashMemo.Reset();
        _raidMemo.Reset();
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

        var predicted = PickGcd(frame, context, timeline, motion, forecast: true, out _);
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
        MotionStateTracker? motion = null) =>
        Gcd(frame, context, timeline, out _, motion);

    public ResolverResult Gcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline,
        out string? matchedRuleId,
        MotionStateTracker? motion = null)
    {
        Observe(frame);
        return PickGcd(frame, context, timeline, motion, forecast: false, out matchedRuleId);
    }

    public ResolverResult Ogcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null) =>
        Ogcd(frame, context, timeline, out _, motion);

    public ResolverResult Ogcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline,
        out string? matchedRuleId,
        MotionStateTracker? motion = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        // 结印或天地人期间严禁插入任何能力技，否则会立刻打断忍术或结印失败（变兔子）。
        if (HasStatus(frame, MudraStatus) || HasStatus(frame, TenChiJinStatus))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var meleeReachable = CanReach(frame, SpinningEdge, target, withinMeleeRange);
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
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst,
            in BurstOptions, cachedRaidRemainingMs: ReadRaidBuffRemainingCached(frame, target?.ObjectId));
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

        var ctx = new NinjaOgcdContext(
            this,
            frame,
            context,
            timeline,
            motion,
            level,
            target,
            hostile,
            distance,
            withinMeleeRange,
            meleeReachable,
            selfHits,
            targetAoeHits,
            frogHits,
            gcdMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            ninki,
            shadowWalker,
            hasHigi,
            hasMeisui,
            hasTenriReady,
            expectedSoon,
            holdBurstForRaid,
            inBurst,
            kunaiCd,
            dokumoriCd,
            bunshinCd,
            burstAllowed,
            in pack,
            holdLongTrashBurst,
            holdShortTrashBurst);

        return NinjaOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal ResolverResult PickGcd(
        ICombatFrame frame,
        ICallbackContext? context,
        AcrTimelineView? timeline,
        MotionStateTracker? motion,
        bool forecast,
        out string? matchedRuleId)
    {
        if (!TryLevel(frame, out var level))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;

        // 倒计时预备水遁开怪：仅在启用倒计时开关且面对首领/训练假人时于开怪前结印释放。
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown && target is not { InCombat: true })
        {
            if (forecast
                || !SettingQuery.ReadBoolOrDefault(context, NinjaSettings.CountdownPull, true)
                || target is not ({ IsBoss: true } or { IsDummy: true }))
            {
                matchedRuleId = null;
                return ResolverResult.NoDecision;
            }

            if (HasStatus(frame, MudraStatus))
            {
                var prePullResult = ContinuePrePullSuiton(frame, level, target, distance, hostile, countdown);
                matchedRuleId = prePullResult.Outcome == ResolverOutcome.NoDecision ? null : "nin.gcd.prepull-suiton";
                return prePullResult;
            }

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
                matchedRuleId = "nin.gcd.prepull-suiton";
                return IntentBuild.Gcd(Ten.Key, ActionTarget.Self, prePull: true);
            }

            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack && !FrameQuery.IsCurrentTargetInCombat(frame))
        {
            if (forecast)
            {
                matchedRuleId = null;
                return ResolverResult.NoDecision;
            }

            if (_mudraGoal == MudraGoal.Suiton && _lastPrePullCountdownMs is <= CountdownCancelThresholdMs
                && HasStatus(frame, MudraStatus)
                && SettingQuery.ReadBoolOrDefault(context, NinjaSettings.CountdownPull, true)
                && target is ({ IsBoss: true } or { IsDummy: true }))
            {
                var cancelSuiton = ContinuePrePullSuiton(frame, level, target, distance, hostile, 0);
                matchedRuleId = cancelSuiton.Outcome == ResolverOutcome.NoDecision ? null : "nin.gcd.prepull-suiton";
                return cancelSuiton;
            }

            if (!HasStatus(frame, MudraStatus))
                _mudraGoal = MudraGoal.None;
            if (target is not { InCombat: true })
            {
                matchedRuleId = null;
                return ResolverResult.NoDecision;
            }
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

        var hasTenChiJin = HasStatus(frame, TenChiJinStatus);
        var hasMudra = HasStatus(frame, MudraStatus);
        if (!forecast && !hasTenChiJin && !hasMudra)
            _mudraGoal = MudraGoal.None;

        byte ninki = 0;
        byte kazematoi = 0;
        long shadowWalker = 0;
        long kassatsu = 0;
        byte raijuStacks = 0;
        long raijuRemaining = 0;
        long kamaitachiRemaining = 0;
        long kunaiCd = long.MaxValue;
        var expectedSoon = false;
        var inBurst = false;
        uint combo = 0;

        if (!hasTenChiJin && !hasMudra)
        {
            var gauge = frame.JobGauge?.Ninja;
            ninki = gauge?.Ninki ?? 0;
            kazematoi = gauge?.Kazematoi ?? 0;
            shadowWalker = Remaining(frame, ShadowWalkerStatus);
            kassatsu = Remaining(frame, KassatsuStatus);
            var raiju = FrameQuery.Status(frame, frame.Player.ObjectId, RaijuReadyStatus);
            raijuStacks = raiju is { RemainingMs: null or > 0 } ? raiju.Value.Stacks ?? 1 : (byte)0;
            raijuRemaining = raiju?.RemainingMs ?? 0;
            kamaitachiRemaining = Remaining(frame, PhantomKamaitachiReadyStatus);
            kunaiCd = CooldownRemaining(frame, TrickAttack);
            var inOwnBurst = HasTargetDebuff(frame, target, KunaisBaneDebuffStatus)
                || HasTargetDebuff(frame, target, TrickAttackDebuffStatus)
                || HasTargetDebuff(frame, target, DokumoriDebuffStatus);
            var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst,
                in BurstOptions, cachedRaidRemainingMs: ReadRaidBuffRemainingCached(frame, target?.ObjectId));
            expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
            inBurst = inOwnBurst || raid.RemainingMs > ProcMarginMs;
            combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        }

        var ctx = new NinjaGcdContext(
            this,
            frame,
            level,
            target,
            hostile,
            distance,
            withinMeleeRange,
            selfHits,
            targetAoeHits,
            trashDyingSave,
            dotonStationaryOk,
            gcdMs,
            fightRemainingMs,
            downtimeInMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            hasTenChiJin,
            hasMudra,
            ninki,
            kazematoi,
            shadowWalker,
            kassatsu,
            raijuStacks,
            raijuRemaining,
            kamaitachiRemaining,
            kunaiCd,
            expectedSoon,
            inBurst,
            combo,
            forecast);

        return NinjaGcdRules.Evaluate(in ctx, out matchedRuleId);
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

    internal ResolverResult StartMudra(ICombatFrame frame, MudraGoal goal, bool forecast = false)
    {
        var firstMudra = goal is MudraGoal.Katon or MudraGoal.Goka ? Chi : Ten;
        if (!Ready(frame, firstMudra, forecast) || (!forecast && frame.ExecutionWindow.AnimationLockRemainingMs is > 0))
            return ResolverResult.NoDecision;
        if (!forecast)
            _mudraGoal = goal;
        return IntentBuild.Gcd(firstMudra.Key, ActionTarget.Self);
    }

    internal ResolverResult ContinueMudra(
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

    internal static MudraGoal ChooseKassatsuGoal(ICombatFrame frame, byte level, int targetAoeHits)
    {
        if (!frame.AoeDisabled && targetAoeHits >= 2)
            return level >= EnhancedKassatsuLevel ? MudraGoal.Goka : level >= ChiLevel ? MudraGoal.Katon : MudraGoal.Fuma;

        if (level >= EnhancedKassatsuLevel && level >= JinLevel)
            return MudraGoal.Hyosho;

        return level >= ChiLevel ? MudraGoal.Raiton : MudraGoal.Fuma;
    }

    internal static MudraGoal ChooseStandardMudraGoal(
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

    internal static bool CanStartGoal(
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

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : (long)HastedGcdRecastMs;

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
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

    internal static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange, bool forecast = false) =>
        Ready(frame, action, forecast) && CanReach(frame, action, target, withinRange);

    private DungeonPackMetrics MeasureTrashCached(ICombatFrame frame, in EntitySnapshot target) =>
        FrameMemo.GetDungeonPack(ref _trashMemo, frame, in target);

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong? targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId);

    internal static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    internal static bool IsSettledForDoton(ICombatFrame frame, MotionStateTracker? motion) =>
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
