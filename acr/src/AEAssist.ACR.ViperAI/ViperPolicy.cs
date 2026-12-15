using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Viper.ViperActions;
using static AEAssist4.Jobs.Viper.ViperJobFacts;

namespace AEAssist.ACR.ViperAI;

/// <summary>蝰蛇剑士（7.58 国服）纯优先级决策：维护跨帧时间轴与缓存状态，并装配 GCD/oGCD 栈上求值上下文。</summary>
internal sealed class ViperPolicy(ICombatTimeline? timelineSource = null)
{
    private const long CountdownLeadMs = 500;
    private const long FightEndDumpMs = 10_000;
    private const long DowntimeDumpMs = 5_000;
    private const long TimelineBurstHoldMaxWaitMs = 35_000;
    private const int AoeThreshold = 3;

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 5_000,
        CarryHorizonMs: 35_000,
        MinSettledWindowMs: 15_000,
        RequireOwnBurstForPhaseFallback: false);

    private readonly AcrTimelineView _timeline = new();
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _trashMemo;
    private FrameSliceMemo<StatusSnapshot, long> _raidMemo;

    /// <summary>重置跨帧时间轴与单帧切片缓存。</summary>
    public void Reset()
    {
        _timeline.Reset();
        _trashMemo.Reset();
        _raidMemo.Reset();
    }

    /// <summary>按帧刷新时间轴视图快照。</summary>
    public void Observe(ICombatFrame frame)
    {
        _ = frame;
        _timeline.Refresh(timelineSource);
    }

    /// <summary>预测下一发 GCD 战技所需的身位方向，供宿主身位提示 fact 使用。</summary>
    public byte EvaluateDesiredPositional(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || !TryState(frame, out var level, out var gauge)
            || HasStatus(frame, TrueNorthStatus)
            || !TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        _timeline.Refresh(timelineSource);
        var predicted = PickCombatGcd(frame, context, level, in gauge, true, in target, native, forecast: true, out _);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    /// <summary>求值蝰蛇剑士 GCD 动作并返回命中规则标识。</summary>
    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        _timeline.Refresh(timelineSource);
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
        {
            var pull = CountdownPull(frame, context, countdown);
            matchedRuleId = pull.Outcome == ResolverOutcome.Execute ? "vpr.gcd.countdown-pull" : null;
            return pull;
        }

        if (!TryState(frame, out var level, out var gauge))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var hasTarget = TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach);
        var allowCountdownZeroPull = hasTarget
            && SettingQuery.ReadBoolOrDefault(context, ViperSettings.CountdownPull, false)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && frame.Encounter.CountdownRemainingMs is >= 0 and <= CountdownLeadMs;
        var bypassedOutOfCombatForPull = frame.Encounter.InCombat != true
            && !frame.IsProactiveAttack
            && !FrameQuery.IsCurrentTargetInCombat(frame);
        if (bypassedOutOfCombatForPull && !allowCountdownZeroPull)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var result = PickCombatGcd(frame, context, level, in gauge, hasTarget, in target, native, forecast: false, out matchedRuleId);
        return bypassedOutOfCombatForPull && result.Outcome == ResolverOutcome.Execute
            ? ResolverResult.Execute(result.Intent with { PrePull = true })
            : result;
    }

    /// <summary>求值蝰蛇剑士 oGCD 动作并返回命中规则标识。</summary>
    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        _timeline.Refresh(timelineSource);
        if (!TryState(frame, out var level, out var gauge) || frame.Encounter.InCombat != true)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var hasTarget = TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach);
        var aoeHits = CountAoeHits(frame);
        if (!hasTarget && aoeHits == 0)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        EntitySnapshot? targetOpt = hasTarget ? target : null;
        var distance = hasTarget ? FrameQuery.HitboxDistanceYalms(frame.Player, target) : null;
        var withinMelee = hasTarget && distance is <= MeleeRange;
        var withinFollowup = hasTarget && distance is <= FollowupRange;
        var withinRanged = hasTarget && distance is <= RangedReach;
        var meleeReach = hasTarget && CanReach(frame, SteelFangs, in target, withinMelee);
        var hostile = hasTarget ? ActionTarget.ForObjectId(target.ObjectId) : default;

        var reawakenedMs = Remaining(frame, ReawakenedStatus);
        var readyToReawakenMs = Remaining(frame, ReadyToReawakenStatus);
        var maxTribute = level >= OuroborosLevel ? AnguineTributeCap : BaseAnguineTributeCap;
        var inReawakenWindow = reawakenedMs > 0 && gauge.AnguineTribute > 0;

        var nowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(nowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(nowMs);
        var timelineBurstHold = IsTimelineBurstHeld(nowMs, fightRemainingMs);
        var downtimeBurstHold = downtimeInMs is > 0 and <= 10_000;
        var inOwnBurst = reawakenedMs > 0
            || readyToReawakenMs > 0
            || FrameQuery.RecentlyUsedAction(frame, SerpentsIre.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, targetOpt, _timeline, nowMs, inOwnBurst,
            in BurstOptions, cachedRaidRemainingMs: ReadRaidBuffRemaining(frame, targetOpt?.ObjectId));

        var ireWindowReady = raid.RemainingMs > 0
            || raid.ExpectedWithin(4_000)
            || !RaidBuffQuery.HasPartyBuffer(frame);
        var coilCap = level >= EnhancedRattleLevel ? RattlingCoilCap : BaseRattlingCoilCap;
        var canGainCoilSafely = gauge.RattlingCoilStacks < coilCap
            || raid.RemainingMs > 0
            || frame.AoeDisabled
            || fightRemainingMs <= 15_000;

        var saveBurst = SettingQuery.ReadBoolOrDefault(context, ViperSettings.DungeonSaveBurst, true);
        var pack = hasTarget ? MeasureTrash(frame, in target) : default;
        var packDying = pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();

        var ctx = new ViperOgcdContext(
            frame,
            context,
            level,
            in gauge,
            hasTarget,
            in target,
            hostile,
            native,
            withinFollowup,
            withinRanged,
            meleeReach,
            aoeHits,
            reawakenedMs,
            readyToReawakenMs,
            maxTribute,
            inReawakenWindow,
            fightRemainingMs,
            timelineBurstHold,
            downtimeBurstHold,
            raid,
            ireWindowReady,
            canGainCoilSafely,
            packDying);

        return ViperOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private ResolverResult PickCombatGcd(
        ICombatFrame frame,
        ICallbackContext? context,
        byte level,
        in ViperGauge gauge,
        bool hasTarget,
        in EntitySnapshot target,
        ulong? native,
        bool forecast,
        out string? matchedRuleId)
    {
        var aoeHits = CountAoeHits(frame);
        if (!hasTarget && aoeHits == 0)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var distance = hasTarget ? FrameQuery.HitboxDistanceYalms(frame.Player, target) : null;
        var withinMelee = hasTarget && distance is <= MeleeRange;
        var withinFollowup = hasTarget && distance is <= FollowupRange;
        var withinRanged = hasTarget && distance is <= RangedReach;
        var hostile = hasTarget ? ActionTarget.ForObjectId(target.ObjectId) : default;
        var meleeReach = hasTarget && CanReach(frame, SteelFangs, in target, withinMelee);
        var nativeMeleeBlocked = hasTarget && withinMelee && frame.IsActionTargetReachable(SteelFangs.Key, target.ObjectId) == false;

        var aoe = aoeHits >= AoeThreshold || (!nativeMeleeBlocked && !meleeReach && aoeHits > 0);
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, ViperSettings.DungeonSaveBurst, true);
        var pack = hasTarget ? MeasureTrash(frame, in target) : default;
        var saveTrashBurst = hasTarget && pack.IsDungeonTrash && saveBurst;
        var packDying = saveTrashBurst && pack.IsDyingPack();
        var gcdMs = GcdDuration(frame);
        var gcdLeadMs = frame.Encounter.InCombat == true && frame.ExecutionWindow.GcdRemainingMs is > 0 and { } rem ? rem : 0L;
        var nowMs = TimelineNowMs(frame);
        var effectiveNowMs = nowMs + gcdLeadMs;
        var fightRemainingMs = _timeline.FightRemainingMs(effectiveNowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(effectiveNowMs);
        var dumpBeforeFightEnd = fightRemainingMs <= FightEndDumpMs;
        var downtimeSoon = downtimeInMs <= DowntimeDumpMs;
        var timelineBurstHold = IsTimelineBurstHeld(effectiveNowMs, fightRemainingMs);

        var huntersInstinctMs = Remaining(frame, HuntersInstinctStatus);
        var swiftscaledMs = Remaining(frame, SwiftscaledStatus);
        var needHuntersInstinct = level >= HuntersStingLevel && huntersInstinctMs == 0;
        var needSwiftscaled = level >= SwiftskinsStingLevel && swiftscaledMs == 0;

        var reawakenedMs = Remaining(frame, ReawakenedStatus);
        var readyToReawakenMs = Remaining(frame, ReadyToReawakenStatus);
        var inOwnBurst = reawakenedMs > 0
            || readyToReawakenMs > 0
            || FrameQuery.RecentlyUsedAction(frame, SerpentsIre.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, hasTarget ? target : null, _timeline, effectiveNowMs, inOwnBurst,
            in BurstOptions, gcdLeadMs, ReadRaidBuffRemaining(frame, hasTarget ? target.ObjectId : null));
        var hasPartyOrTimelineBurst = RaidBuffQuery.HasPartyBuffer(frame) || _timeline.HasBurstWindows;
        var coilCap = level >= EnhancedRattleLevel ? RattlingCoilCap : BaseRattlingCoilCap;

        // 追击仍显示就绪，不代表宿主还有插槽。GCD 已转好时即使 0/0 空闲窗允许能力技，也要先推进战技。
        var canWeaveFollowup = !forecast
            && frame.Encounter.InCombat == true
            && frame.ExecutionWindow is { GcdRemainingMs: > 0, CanSubmitOgcd: true };
        var inReawakenWindow = reawakenedMs > 0 && gauge.AnguineTribute > 0;
        var yieldForFollowup = !inReawakenWindow
            && canWeaveFollowup
            && HasPendingOgcdFollowup(frame, level, in gauge, in target, withinFollowup, withinRanged, aoeHits, native);
        var allowStandardGcd = !inReawakenWindow && !yieldForFollowup;
        var inCoilCombo = gauge.DreadCombo is ViperDreadCombo.Dreadwinder
            or ViperDreadCombo.HuntersCoil or ViperDreadCombo.SwiftskinsCoil;
        var allowMeleeOrAoe = allowStandardGcd && (meleeReach || (aoe && !inCoilCombo));

        var ctx = new ViperGcdContext(
            this,
            frame,
            context,
            level,
            in gauge,
            hasTarget,
            in target,
            hostile,
            native,
            withinMelee,
            withinFollowup,
            withinRanged,
            meleeReach,
            aoeHits,
            aoe,
            packDying,
            saveTrashBurst,
            gcdMs,
            fightRemainingMs,
            downtimeInMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            timelineBurstHold,
            huntersInstinctMs,
            swiftscaledMs,
            needHuntersInstinct,
            needSwiftscaled,
            reawakenedMs,
            readyToReawakenMs,
            raid,
            hasPartyOrTimelineBurst,
            coilCap,
            canWeaveFollowup,
            inReawakenWindow,
            allowStandardGcd,
            allowMeleeOrAoe,
            forecast);

        return ViperGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private static ResolverResult CountdownPull(ICombatFrame frame, IResolverContext? context, long countdown)
    {
        if (countdown > CountdownLeadMs || !TryLevel(frame, out var level) || level < WrithingSnapLevel)
            return ResolverResult.NoDecision;

        if (SettingQuery.ReadBoolOrDefault(context, ViperSettings.CountdownPull, false)
            && TargetQuery.TryAttackTarget(frame, out var target, out var native, RangedReach)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && ReadyOnTarget(frame, WrithingSnap, in target, FrameQuery.HitboxDistanceYalms(frame.Player, target) is <= RangedReach, native))
        {
            return IntentBuild.Gcd(WrithingSnap.Key, ActionTarget.ForObjectId(target.ObjectId), prePull: true);
        }

        return ResolverResult.NoDecision;
    }

    private static bool HasPendingOgcdFollowup(
        ICombatFrame frame,
        byte level,
        in ViperGauge gauge,
        in EntitySnapshot target,
        bool withinFollowup,
        bool withinRanged,
        int aoeHits,
        ulong? native)
    {
        if (level >= UncoiledTwinLevel
            && (ReadyOnTarget(frame, UncoiledTwinfang, in target, withinRanged, native)
                || ReadyOnTarget(frame, UncoiledTwinblood, in target, withinRanged, native)))
            return true;

        if (ReadyOnTarget(frame, TwinfangBite, in target, withinFollowup, native)
            || ReadyOnTarget(frame, TwinbloodBite, in target, withinFollowup, native))
            return true;
        if (level >= DeathRattleLevel && gauge.SerpentCombo == ViperSerpentCombo.DeathRattle
            && ReadyOnTarget(frame, DeathRattle, in target, withinFollowup, native))
            return true;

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

    private DungeonPackMetrics MeasureTrash(ICombatFrame frame, in EntitySnapshot target) =>
        FrameMemo.GetDungeonPack(ref _trashMemo, frame, in target);

    private long ReadRaidBuffRemaining(ICombatFrame frame, ulong? targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId);

    private bool IsTimelineBurstHeld(long nowMs, long fightRemainingMs)
    {
        if (!_timeline.HasBurstWindows || _timeline.IsBurstAllowed(nowMs))
            return false;

        var nextIn = _timeline.NextAllowedBurstInMs(nowMs);
        return nextIn <= TimelineBurstHoldMaxWaitMs
            && (fightRemainingMs == long.MaxValue || fightRemainingMs > nextIn + 10_000);
    }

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

    internal static bool HasPendingPoised(ICombatFrame frame, byte level) =>
        level >= UncoiledTwinLevel
        && (HasStatus(frame, PoisedForTwinfangStatus) || HasStatus(frame, PoisedForTwinbloodStatus));

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Viper, MinLevel, MaxLevel, out level);

    internal static bool TryState(ICombatFrame frame, out byte level, out ViperGauge gauge)
    {
        gauge = frame.JobGauge?.Viper ?? default;
        return TryLevel(frame, out level) && frame.JobGauge?.Viper is not null;
    }

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action, ulong? native = null, bool forecast = false)
    {
        var state = FrameQuery.Action(frame, action.Key);
        if (ActionReadyQuery.TryReadyResolved(state, action, frame.AoeDisabled, out var id)
            && Accepts(action, id)
            && ActionReadyQuery.AcceptsNativeTarget(state, native))
            return true;

        return forecast
            && ActionReadyQuery.TryReadyByResolved(state, action,
                Math.Max(0, frame.ExecutionWindow.GcdRemainingMs ?? 0), frame.AoeDisabled, out var future, native)
            && Accepts(action, future);
    }

    internal static bool ReadyOnTarget(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        in EntitySnapshot target,
        bool withinGeometryRange,
        ulong? native = null,
        bool forecast = false) =>
        Ready(frame, action, native, forecast) && CanReach(frame, action, in target, withinGeometryRange);

    internal static bool CanReach(
        ICombatFrame frame,
        in ActionCatalogEntry action,
        in EntitySnapshot target,
        bool withinGeometryRange) =>
        action.TargetCompatibility == ActionTargetCompatibility.Self
        || (target.ObjectId != 0
            && (target.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == target.ObjectId)
            && TargetQuery.CanReach(frame, action.Key, target.ObjectId, withinGeometryRange));

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, statusId) ?? 0;
}
