using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Dragoon.DragoonActions;
using static AEAssist4.Jobs.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>按 7.58 龙骑士 5 段双循环、天龙眼、苍天龙血与时间轴/团辅对齐装配零分配求值上下文。</summary>
internal sealed class DragoonPolicy(ICombatTimeline? timelineSource = null)
{
    private const long CountdownPullLeadMs = 500;
    private const long FightEndDumpMs = 12_000;
    private const long DowntimeDumpMs = 4_500;
    private const long OpenerWindowMs = 15_000;
    private const long OpenerLitanyMinElapsedMs = 4_500;
    private const long PowerSurgeRefreshThresholdMs = 16_000;
    private const long DotRefreshThresholdMs = 11_000;
    private const long SecondaryDotRefreshThresholdMs = 5_000;
    private const long CoreBuffWaitMs = 2_500;

    private readonly AcrTimelineView _timeline = new();
    private bool _inCombat;
    private long _combatStartSampledAtMs = long.MinValue;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _trashMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    /// <summary>重置跨帧时间轴、入战时间戳与单帧切片缓存。</summary>
    public void Reset()
    {
        _timeline.Reset();
        _inCombat = false;
        _combatStartSampledAtMs = long.MinValue;
        _trashMemo.Reset();
        _raidMemo.Reset();
    }

    /// <summary>按帧刷新时间轴并追踪入战时刻。</summary>
    public void Observe(ICombatFrame frame)
    {
        _timeline.Refresh(timelineSource);
        var inCombat = frame.Encounter.InCombat == true;
        if (inCombat && !_inCombat)
            _combatStartSampledAtMs = frame.Header.SampledAtMs;
        else if (!inCombat)
            _combatStartSampledAtMs = long.MinValue;
        _inCombat = inCombat;
    }

    /// <summary>求值龙骑士 GCD 动作并返回命中规则标识。</summary>
    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId) =>
        TrySuggested(frame, ActionKind.Gcd, context, out var suggested, out matchedRuleId)
            ? suggested
            : PickGcd(frame, context, out matchedRuleId);

    /// <summary>求值龙骑士 oGCD 动作并返回命中规则标识。</summary>
    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId) =>
        TrySuggested(frame, ActionKind.Ogcd, context, out var suggested, out matchedRuleId)
            ? suggested
            : PickOgcd(frame, context, out matchedRuleId);

    private bool TrySuggested(
        ICombatFrame frame,
        ActionKind kind,
        IResolverContext? context,
        out ResolverResult result,
        out string? matchedRuleId)
    {
        result = ResolverResult.NoDecision;
        matchedRuleId = null;
        var advice = frame.AoeTargeting;
        if (frame.AoeDisabled || !advice.IsValid
            || TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown
            || FrameQuery.Action(frame, advice.ActionKey) is not { TargetCompatibility: ActionTargetCompatibility.Hostile }
            || !TargetSelection.TryFindEntity(frame, advice.ObjectId, out var candidate))
            return false;

        var maxRange = MaxRangeForKey(advice.ActionKey);
        if (!AoeTargetingHelper.CanAim(frame, in candidate, advice.ActionKey, maxRange))
            return false;

        var lineHits = frame.Player.PositionYalms is { } origin && candidate.PositionYalms is { } pos
            ? DragoonTargeting.CountLineHits(origin, pos, frame.Player.FacingRadians, frame.Entities.Span, DoomSpikeLineLength)
            : 1;

        var decision = kind == ActionKind.Gcd
            ? PickGcd(frame, context, out var ruleId, candidate, lineHits)
            : PickOgcd(frame, context, out ruleId, candidate, lineHits);
        if (decision.Outcome != ResolverOutcome.Execute || decision.Intent.ActionKey != advice.ActionKey)
            return false;

        result = ResolverResult.Execute(decision.Intent with { Target = ActionTarget.ForObjectId(advice.ObjectId) });
        matchedRuleId = ruleId;
        return true;
    }

    /// <summary>预测下一发 GCD 战技所需的身位方向，供宿主身位提示 fact 使用。</summary>
    internal byte EvaluateDesiredPositional(ICombatFrame frame, ICallbackContext? context)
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

        var predicted = PickGcd(frame, context, out _, forecast: true);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    internal ResolverResult PickGcd(ICombatFrame frame, ICallbackContext? context,
        out string? matchedRuleId, EntitySnapshot? aimedAt = null, int? lineHits = null, bool forecast = false)
    {
        if ((!forecast && !frame.ExecutionWindow.CanSubmitGcd) || !TryState(frame, out var level, out _))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        if (TargetSelection.PhaseOf(frame) == TargetSelectionPhase.Countdown)
        {
            var pull = CountdownPull(frame, context);
            matchedRuleId = pull.Outcome == ResolverOutcome.Execute ? "drg.gcd.countdown-pull" : null;
            return pull;
        }

        if (frame.Encounter.InCombat != true && !frame.IsProactiveAttack)
        {
            var preCombat = PickPreCombatJoinGcd(frame, level, lineHits, forecast);
            matchedRuleId = preCombat.Outcome == ResolverOutcome.Execute ? "drg.gcd.pre-combat-join" : null;
            return preCombat;
        }

        if (!TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var gcdMs = GcdDuration(frame);
        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);

        var hits = LineHits(frame, in target, lineHits);
        var aoe = !frame.AoeDisabled && level >= DoomSpikeLevel && hits >= 3;
        var comboAction = frame.Player.Combo is { RemainingMs: > 0 } activeCombo ? activeCombo.LastActionId : 0u;
        var draconianFire = Remaining(frame, DraconianFireStatus) > 0;
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DragoonSettings.DungeonSaveBurst, true);
        var meleeEntry = comboAction == 0 && draconianFire && level >= RaidenThrustLevel ? RaidenThrust : TrueThrust;
        var meleeReach = CanReach(frame, meleeEntry, in target, distance, MeleeRange);

        var ctx = new DragoonGcdContext(
            this,
            _timeline,
            frame,
            context,
            level,
            in target,
            distance,
            native,
            aimedAt,
            aoe,
            comboAction,
            draconianFire,
            meleeReach,
            saveBurst,
            gcdMs,
            nowMs,
            fightRemainingMs,
            downtimeInMs,
            forecast);

        return DragoonGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal ResolverResult PickOgcd(ICombatFrame frame, ICallbackContext? context,
        out string? matchedRuleId, EntitySnapshot? aimedAt = null, int? lineHits = null)
    {
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true
            || !TryAttackTarget(frame, aimedAt, out var target, out var native))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        _timeline.Refresh(timelineSource);
        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var fightEnding = fightRemainingMs <= FightEndDumpMs;
        var downtimeImminent = downtimeInMs is > 0 and <= DowntimeDumpMs;
        var downtimeBurstHold = downtimeInMs is > 0 and <= 10_000;
        var litanyBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs, 35_000);
        var shortBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs, 30_000);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, DragoonSettings.DungeonSaveBurst, true);
        var pack = MeasureTrashCached(frame, in target);
        var trashSave = pack.IsDungeonTrash && saveBurst;
        var holdLongTrashBurst = trashSave && !pack.HasHealthyPack();
        var holdShortTrashBurst = trashSave && pack.IsDyingPack();
        var isDyingPack = pack.IsDyingPack();

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var hits = LineHits(frame, in target, lineHits);
        var aoe = !frame.AoeDisabled && level >= DoomSpikeLevel && hits >= 3;
        var comboAction = frame.Player.Combo is { RemainingMs: > 0 } activeCombo ? activeCombo.LastActionId : 0u;

        var powerSurgeLeft = Remaining(frame, PowerSurgeStatus);
        var openerWaitingPowerSurge = level >= DisembowelLevel
            && frame.Encounter.CombatElapsedMs is >= 0 and < OpenerWindowMs
            && powerSurgeLeft <= 0;
        var openerEarlyForLitany = frame.Encounter.CombatElapsedMs is >= 0 and < OpenerLitanyMinElapsedMs;

        var lanceChargeLeft = Remaining(frame, LanceChargeStatus);
        var battleLitanyLeft = Remaining(frame, BattleLitanyStatus);
        var lifeLeft = gauge.IsLifeOfTheDragonActive ? Math.Max(0, gauge.LifeOfTheDragonRemainingMs) : 0;
        var raidBuffLeft = ReadRaidBuffRemainingCached(frame, target.ObjectId);
        var inOwnBurst = lanceChargeLeft > 0 || battleLitanyLeft > 0 || lifeLeft > 0;
        var inHighBuff = inOwnBurst || raidBuffLeft > 0;

        var lanceChargeCd = Cooldown(frame, LanceCharge);
        var battleLitanyCd = Cooldown(frame, BattleLitany);
        var geirskogulCd = Cooldown(frame, Geirskogul);
        var hasPartyLitany = HasStatus(frame, BattleLitanyStatus);
        var lifeSurgeLeft = Remaining(frame, LifeSurgeStatus);
        var starcrossLeft = Remaining(frame, StarcrossReadyStatus);
        var nastrondLeft = Remaining(frame, NastrondReadyStatus);
        var dragonsFlightLeft = Remaining(frame, DragonsFlightStatus);
        var diveReadyLeft = Remaining(frame, DiveReadyStatus);

        var moving = frame.Player.IsMoving == true;
        var holdJumpMoving = moving && SettingQuery.ReadBoolOrDefault(context, DragoonSettings.HoldJumpWhileMoving, true);
        var stardiverCd = Cooldown(frame, Stardiver);
        var elapsedInCurrentGcdMs = Math.Max(0, GcdDuration(frame) - (frame.ExecutionWindow.GcdRemainingMs ?? 0));
        var stardiverSingleWeaveBusy = frame.ExecutionWindow.ConfirmedWeaveCount > 0
            && stardiverCd < long.MaxValue
            && (StardiverRecastMs - stardiverCd) <= elapsedInCurrentGcdMs;

        var dashSafe = frame.WorldHints.IsDashSafe != false
            && frame.WorldHints.ImminentSpecialMode != WorldSpecialMode.NoMovement;

        var waitForLitany = level >= BattleLitanyLevel && !frame.BurstDisabled && !litanyBurstHold && battleLitanyCd is > 0 and <= 6_000;
        var waitForLanceCharge = level >= LanceChargeLevel && !frame.BurstDisabled && lanceChargeLeft == 0
            && (lanceChargeCd <= 5_000 || shortBurstHold);

        var lanceChargeImminent = level >= LanceChargeLevel && !frame.BurstDisabled && !holdShortTrashBurst
            && !downtimeBurstHold && !shortBurstHold && !waitForLitany && fightRemainingMs > 6_000
            && lanceChargeLeft == 0 && lanceChargeCd <= CoreBuffWaitMs;
        var battleLitanyWaitUntilReadyMs = openerEarlyForLitany && frame.Encounter.CombatElapsedMs is { } elapsedMs
            ? Math.Max(battleLitanyCd, OpenerLitanyMinElapsedMs - elapsedMs)
            : battleLitanyCd;
        var battleLitanyImminent = level >= BattleLitanyLevel && !frame.BurstDisabled && !holdLongTrashBurst
            && !downtimeBurstHold && !litanyBurstHold && !hasPartyLitany && fightRemainingMs > 8_000
            && battleLitanyLeft == 0 && battleLitanyWaitUntilReadyMs <= CoreBuffWaitMs;
        var geirskogulImminent = level >= GeirskogulLevel && !frame.BurstDisabled && !holdShortTrashBurst
            && !downtimeBurstHold && !waitForLanceCharge && fightRemainingMs > 6_000
            && lifeLeft == 0 && geirskogulCd <= CoreBuffWaitMs;
        var waitForCoreBuffs = !fightEnding && !downtimeImminent
            && (lanceChargeImminent || battleLitanyImminent || geirskogulImminent);

        var ctx = new DragoonOgcdContext(
            frame,
            context,
            level,
            in gauge,
            in target,
            distance,
            native,
            aoe,
            comboAction,
            fightRemainingMs,
            downtimeInMs,
            fightEnding,
            downtimeImminent,
            downtimeBurstHold,
            litanyBurstHold,
            shortBurstHold,
            trashSave,
            holdLongTrashBurst,
            holdShortTrashBurst,
            isDyingPack,
            openerWaitingPowerSurge,
            openerEarlyForLitany,
            lanceChargeLeft,
            battleLitanyLeft,
            lifeLeft,
            inHighBuff,
            lanceChargeCd,
            battleLitanyCd,
            geirskogulCd,
            hasPartyLitany,
            lifeSurgeLeft,
            starcrossLeft,
            nastrondLeft,
            dragonsFlightLeft,
            diveReadyLeft,
            holdJumpMoving,
            stardiverSingleWeaveBusy,
            dashSafe,
            waitForLitany,
            waitForLanceCharge,
            waitForCoreBuffs,
            battleLitanyWaitUntilReadyMs);

        return DragoonOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private ResolverResult PickPreCombatJoinGcd(ICombatFrame frame, byte level, int? lineHits, bool forecast)
    {
        if (TargetQuery.TryAttackTarget(frame, out var preTarget, out var preNative, RangedReach)
            && preTarget.InCombat == true)
        {
            _timeline.Refresh(timelineSource);
            var preDist = FrameQuery.HitboxDistanceYalms(frame.Player, preTarget);
            var preHits = LineHits(frame, in preTarget, lineHits);
            var preAoe = !frame.AoeDisabled && level >= DoomSpikeLevel && preHits >= 3;
            var preDraconianFire = Remaining(frame, DraconianFireStatus) > 0;

            if (preAoe)
            {
                if (preDraconianFire && level >= DraconianFuryLevel
                    && ReadyOnTarget(frame, DraconianFury, in preTarget, preDist, DoomSpikeLineLength, preNative, forecast))
                    return HostileGcd(DraconianFury, in preTarget);
                if (ReadyOnTarget(frame, DoomSpike, in preTarget, preDist, DoomSpikeLineLength, preNative, forecast))
                    return HostileGcd(DoomSpike, in preTarget);
            }

            if (preDraconianFire && level >= RaidenThrustLevel
                && ReadyOnTarget(frame, RaidenThrust, in preTarget, preDist, MeleeRange, preNative, forecast))
                return HostileGcd(RaidenThrust, in preTarget);
            if (ReadyOnTarget(frame, TrueThrust, in preTarget, preDist, MeleeRange, preNative, forecast))
                return HostileGcd(TrueThrust, in preTarget);
            if (level >= PiercingTalonLevel
                && ReadyOnTarget(frame, PiercingTalon, in preTarget, preDist, RangedReach, preNative, forecast))
                return HostileGcd(PiercingTalon, in preTarget);
        }

        return ResolverResult.NoDecision;
    }

    private DungeonPackMetrics MeasureTrashCached(ICombatFrame frame, in EntitySnapshot target) =>
        FrameMemo.GetDungeonPack(ref _trashMemo, frame, in target);

    private long ReadRaidBuffRemainingCached(ICombatFrame frame, ulong targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId, excludePlayerSource: true);

    private static ResolverResult CountdownPull(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.ExecutionWindow.PrePullOpenMs is not (> 0 and { } countdown)
            || !SettingQuery.ReadBoolOrDefault(context, DragoonSettings.CountdownPull, true))
            return ResolverResult.NoDecision;

        if (!TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach)
            || target is not ({ IsBoss: true } or { IsDummy: true }))
            return ResolverResult.StopLane;

        if (countdown > CountdownPullLeadMs)
            return ResolverResult.StopLane;

        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        if (ReadyOnTarget(frame, TrueThrust, in target, distance, MeleeRange, native))
            return IntentBuild.Gcd(TrueThrust.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true);

        return ReadyOnTarget(frame, PiercingTalon, in target, distance, RangedReach, native)
            ? IntentBuild.Gcd(PiercingTalon.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true)
            : ResolverResult.StopLane;
    }

    internal bool ShouldTakeDisembowelBranch(ICombatFrame frame, in EntitySnapshot target, byte level, long gcdMs,
        long nowMs, long fightRemainingMs, long downtimeInMs, bool saveBurst, bool allowSecondaryDot, bool forecast)
    {
        if (level < DisembowelLevel)
            return false;

        var pack = MeasureTrashCached(frame, in target);
        if (pack.IsDungeonTrash && saveBurst && pack.IsDyingPack())
            return false;

        var powerSurgeLeft = Remaining(frame, PowerSurgeStatus);
        if (level < ChaosThrustLevel)
            return powerSurgeLeft <= 4 * gcdMs;

        if (powerSurgeLeft <= PowerSurgeRefreshThresholdMs)
            return true;

        if (fightRemainingMs > 12_000 && powerSurgeLeft <= 20_000
            && (downtimeInMs is > 0 and <= 6_000 || AllTargetsUntargetableSoon(nowMs, 6_000)))
            return true;

        if (fightRemainingMs < 12_000 || downtimeInMs < 10_000)
            return false;

        var dotStatusId = level >= ChaoticSpringLevel ? ChaoticSpringStatus : ChaosThrustStatus;
        if (!_timeline.IsDotBlacklisted(target.DataId))
        {
            var dotRemaining = FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, dotStatusId) ?? 0;
            if (dotRemaining <= DotRefreshThresholdMs)
                return true;
        }

        return allowSecondaryDot
            && TryFindSecondaryDotTarget(frame, target.ObjectId, level, saveBurst,
                SecondaryDotRefreshThresholdMs, forecast, out _);
    }

    internal bool TryFindSecondaryDotTarget(ICombatFrame frame, ulong primaryId, byte level, bool saveBurst,
        long refreshThresholdMs, bool forecast, out EntitySnapshot secondaryTarget)
    {
        Span<ulong> candidateIds = stackalloc ulong[8];
        var count = TargetSelection.Collect(frame, candidateIds);
        if (count <= 1)
        {
            secondaryTarget = default;
            return false;
        }

        var dotStatusId = level >= ChaoticSpringLevel ? ChaoticSpringStatus : ChaosThrustStatus;
        var bestRemaining = long.MaxValue;
        secondaryTarget = default;
        var found = false;

        for (var i = 0; i < count; i++)
        {
            var id = candidateIds[i];
            if (id == 0 || id == primaryId)
                continue;
            if (!FrameQuery.TryFindEntity(frame, id, out var candidate)
                || candidate is not { IsHostile: true, IsTargetable: true, IsDead: false }
                || _timeline.IsDotBlacklisted(candidate.DataId))
                continue;

            var candPack = MeasureTrashCached(frame, in candidate);
            if (candPack.IsDungeonTrash && saveBurst && !candPack.HasHealthyPack())
                continue;

            var candDistance = FrameQuery.HitboxDistanceYalms(frame.Player, candidate);
            if (!ReadyOnTarget(frame, ChaosThrust, in candidate, candDistance, MeleeRange, native: null, forecast))
                continue;

            var remaining = FrameQuery.OwnedStatusRemaining(frame, candidate.ObjectId, dotStatusId) ?? 0;
            if (remaining > refreshThresholdMs || remaining >= bestRemaining)
                continue;

            bestRemaining = remaining;
            secondaryTarget = candidate;
            found = true;
        }

        return found;
    }

    internal bool AllTargetsUntargetableSoon(long nowMs, long windowMs)
    {
        if (timelineSource?.Current?.Targets is not { Count: > 0 } targets)
            return false;

        var checkAt = nowMs + windowMs;
        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.DespawnMs <= checkAt || target.SpawnMs > checkAt)
                continue;
            var intervals = target.Targetable;
            if (intervals.Count == 0)
                return false;
            for (var j = 0; j < intervals.Count; j++)
            {
                if (intervals[j].StartMs <= checkAt && intervals[j].EndMs > checkAt)
                    return false;
            }
        }
        return true;
    }

    private long TimelineNowMs(ICombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
            return 0;
        if (frame.Encounter.CombatElapsedMs is { } elapsed)
            return Math.Max(0, elapsed);
        return _combatStartSampledAtMs != long.MinValue
            ? Math.Max(0, frame.Header.SampledAtMs - _combatStartSampledAtMs)
            : 0;
    }

    private bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs, long maxHoldMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;
        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= maxHoldMs && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

    internal static bool TryState(ICombatFrame frame, out byte level, out DragoonGauge gauge)
    {
        gauge = frame.JobGauge?.Dragoon ?? default;
        return RoutineGuard.TryActiveLevel(frame, JobId.Dragoon, MinLevel, MaxLevel, out level)
            && frame.JobGauge?.Dragoon is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var current)
            && Accepts(action, current) && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;

        return forecast && ActionReadyQuery.TryReadyByResolved(state, action,
            Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && Accepts(action, future);
    }

    internal static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, in EntitySnapshot target,
        float? distance, float maxRange, ulong? native = null, bool forecast = false) =>
        Ready(frame, action, native, forecast) && CanReach(frame, action, in target, distance, maxRange);

    internal static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, in EntitySnapshot target,
        float? distance, float maxRange)
    {
        if (target.IsHostile != true && FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId != target.ObjectId)
            return false;

        return TargetQuery.CanReach(frame, action.Key, target.ObjectId, distance is { } d && d <= maxRange);
    }

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || (charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon));

    private static bool TryAttackTarget(ICombatFrame frame, EntitySnapshot? aimedAt, out EntitySnapshot target, out ulong? native)
    {
        if (aimedAt is not { } candidate)
            return TargetQuery.TryAttackTarget(frame, out target, out native, RangedReach);

        target = candidate;
        native = candidate.IsHostile == true ? null : candidate.ObjectId;
        return true;
    }

    private static int LineHits(ICombatFrame frame, in EntitySnapshot target, int? lineHits)
    {
        if (frame.AoeDisabled)
            return 1;
        if (lineHits is { } precomputed)
            return precomputed;
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } pos)
            return 1;
        return DragoonTargeting.CountLineHits(origin, pos, frame.Player.FacingRadians, frame.Entities.Span, DoomSpikeLineLength);
    }

    private static float MaxRangeForKey(ActionCatalogKey key)
    {
        if (key == DoomSpike.Key || key == DraconianFury.Key || key == SonicThrust.Key || key == CoerthanTorment.Key)
            return DoomSpikeLineLength;
        if (key == Geirskogul.Key || key == Nastrond.Key || key == WyrmwindThrust.Key)
            return DragonLineLength;
        return DiveRange;
    }

    internal static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : BaseGcdMs;

    private static long Cooldown(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms }
            ? Math.Max(0, ms) : long.MaxValue;

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;

    private static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    internal static ResolverResult HostileGcd(in ActionCatalogEntry action, in EntitySnapshot target) =>
        IntentBuild.Gcd(action.Key, ActionTarget.ForObjectId(target.ObjectId));

    internal static ResolverResult HostileOgcd(in ActionCatalogEntry action, in EntitySnapshot target) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.ForObjectId(target.ObjectId));

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);
}
