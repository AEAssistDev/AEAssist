using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs;
using static AEAssist4.Jobs.Samurai.SamuraiActions;
using static AEAssist4.Jobs.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>武士纯优先级决策：维护跨帧时间轴与切片缓存，按三闪居合、彼岸花 DoT、燕回返与剑气防溢出装配栈上上下文。</summary>
internal sealed class SamuraiPolicy(ICombatTimeline? timelineSource = null)
{
    private const long EnpiPullLeadMs = 500;
    private const long HiganbanaRefreshMs = 5_000;
    private const long HiganbanaBurstRefreshMs = 8_000;
    private const long HiganbanaMinHorizonMs = 24_000;

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 9_000,
        AfterFirstMinuteExpectedStartMs: 5_000,
        AllowNullBossInHighEndDuty: true,
        CarryHorizonMs: 15_000);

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

    /// <summary>预测下一发 GCD 战技所需的身位方向，供宿主身位提示与自动真北共用。</summary>
    public byte EvaluateDesiredPositional(ICombatFrame frame, ICallbackContext? context)
    {
        if (frame.Encounter.InCombat != true
            || frame.Encounter.IsPvp == true
            || frame.Player.IsDead == true
            || !TryLevel(frame, out var level)
            || HasStatus(frame, TrueNorthStatus)
            || !TargetQuery.TryAttackTarget(frame, out var target, out _)
            || target.IsDead == true
            || target.IsOmnidirectional == true)
        {
            return JobActionPositional.None;
        }

        _timeline.Refresh(timelineSource);
        var distance = FrameQuery.HitboxDistanceYalms(frame.Player, target);
        var withinMelee = distance is <= MeleeRange;
        var meleeReach = CanReach(frame, Hakaze, target, withinMelee);
        var nativeMeleeBlocked = withinMelee && frame.IsActionTargetReachable(Hakaze.Key, target.ObjectId) == false;
        var moving = FrameQuery.CannotHardcast(frame);
        var hostile = ActionTarget.ForObjectId(target.ObjectId);
        var predicted = PickCombatGcd(frame, context, level, target, distance, withinMelee, meleeReach,
            nativeMeleeBlocked, moving, hostile, forecast: true, out _);
        if (predicted.Outcome != ResolverOutcome.Execute || predicted.Intent.Kind != ActionKind.Gcd)
            return JobActionPositional.None;

        return FrameQuery.Action(frame, predicted.Intent.ActionKey)?.ResolvedId is { } resolvedId
            ? JobActionPositional.Of(resolvedId)
            : JobActionPositional.None;
    }

    /// <summary>求值武士 GCD 动作并返回命中规则标识。</summary>
    public ResolverResult Gcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        _timeline.Refresh(timelineSource);
        if (!TryLevel(frame, out var level))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.SamuraiMeditateStatus) is { } channelHold)
        {
            matchedRuleId = "sam.gcd.channel-guard";
            return channelHold;
        }

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMelee = distance is <= MeleeRange;
        var meleeReach = target is { } meleeTarget && CanReach(frame, Hakaze, meleeTarget, withinMelee);
        var nativeMeleeBlocked = target is { } blockedTarget && withinMelee && frame.IsActionTargetReachable(Hakaze.Key, blockedTarget.ObjectId) == false;
        var moving = FrameQuery.CannotHardcast(frame);
        var hostile = target is { } selectedTarget ? ActionTarget.ForObjectId(selectedTarget.ObjectId) : default;

        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
        {
            var pull = countdown <= EnpiPullLeadMs
                && target is { } preTarget
                && (preTarget.IsBoss == true || preTarget.IsDummy == true)
                && SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.CountdownPull, false)
                && ReadyOnTarget(frame, preTarget, distance is <= EnpiRange, Enpi)
                ? IntentBuild.Gcd(Enpi.Key, hostile, prePull: true)
                : ResolverResult.NoDecision;
            matchedRuleId = pull.Outcome == ResolverOutcome.Execute ? "sam.gcd.countdown-pull" : null;
            return pull;
        }

        var allowCountdownZeroPull = SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.CountdownPull, false)
            && target is ({ IsBoss: true } or { IsDummy: true })
            && frame.Encounter.CountdownRemainingMs is >= 0 and <= EnpiPullLeadMs;
        var bypassedOutOfCombatForPull = frame.Encounter.InCombat != true
            && !frame.IsProactiveAttack
            && !FrameQuery.IsCurrentTargetInCombat(frame);
        if (bypassedOutOfCombatForPull && !allowCountdownZeroPull)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var result = PickCombatGcd(frame, context, level, target, distance, withinMelee, meleeReach,
            nativeMeleeBlocked, moving, hostile, forecast: false, out matchedRuleId);
        return bypassedOutOfCombatForPull && result.Outcome == ResolverOutcome.Execute
            ? ResolverResult.Execute(result.Intent with { PrePull = true })
            : result;
    }

    /// <summary>求值武士 oGCD 动作并返回命中规则标识。</summary>
    public ResolverResult Ogcd(ICombatFrame frame, IResolverContext? context, out string? matchedRuleId)
    {
        _timeline.Refresh(timelineSource);
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        if (ChannelGuard.HoldIfChanneling(frame, ChannelGuard.SamuraiMeditateStatus) is { } channelHold)
        {
            matchedRuleId = "sam.ogcd.channel-guard";
            return channelHold;
        }

        var target = AttackTarget(frame);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMelee = distance is <= MeleeRange;
        var melee = CanReach(frame, Hakaze, target, withinMelee);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var (circleHits, gokenHits) = NearbyTargets(frame);
        var hasUptime = melee || !frame.AoeDisabled && circleHits > 0;
        var hasTargetOrUptime = target is not null || hasUptime;

        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(timelineNowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(timelineNowMs);
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.Samurai;
        var kenki = gauge?.Kenki ?? 0;
        var meditation = gauge?.MeditationStacks ?? 0;
        var sen = gauge?.Sen ?? SamuraiSen.None;
        var senCount = BitOperations.PopCount((uint)sen);
        var hasMeikyo = HasStatus(frame, MeikyoShisuiStatus);
        var hasTendo = level >= TendoLevel && HasStatus(frame, TendoStatus);
        var hasFugetsu = level < JinpuLevel || HasStatus(frame, FugetsuStatus);
        var hasZanshinReady = level >= ZanshinLevel && HasStatus(frame, ZanshinReadyStatus);

        var inOwnBurst = hasTendo
            || HasStatus(frame, OgiNamikiriReadyStatus)
            || hasZanshinReady
            || FrameQuery.RecentlyUsedAction(frame, Ikishoten.Key, 20_000);
        PartyBurstWindow raid = default;
        var expectedSoon = false;
        var saveTrashBurst = false;
        var packDying = false;
        var skipTrashHiganbana = false;
        if (hasTargetOrUptime)
        {
            raid = PartyBurstWindow.Read(frame, target, _timeline, timelineNowMs, inOwnBurst,
                in BurstOptions, cachedRaidRemainingMs: ReadRaidBuffRemaining(frame, target?.ObjectId));
            expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
            var saveBurst = SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.DungeonSaveBurst, true);
            var pack = target is { } packTarget ? MeasureTrash(frame, in packTarget) : default;
            saveTrashBurst = pack.IsDungeonTrash && saveBurst;
            packDying = saveTrashBurst && pack.IsDyingPack();
            skipTrashHiganbana = saveTrashBurst && pack.IsDyingPack(maxSingleHp: 40f, maxPackAvgHp: 45f);
        }

        var ctx = new SamuraiOgcdContext(
            this,
            _timeline,
            frame,
            context,
            level,
            hasTargetOrUptime,
            target,
            hostile,
            distance,
            withinMelee,
            melee,
            hasUptime,
            circleHits,
            gokenHits,
            gcdMs,
            timelineNowMs,
            fightRemainingMs,
            downtimeInMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            kenki,
            meditation,
            sen,
            senCount,
            hasMeikyo,
            hasTendo,
            hasFugetsu,
            hasZanshinReady,
            inOwnBurst,
            raid,
            expectedSoon,
            saveTrashBurst,
            packDying,
            skipTrashHiganbana);

        return SamuraiOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private ResolverResult PickCombatGcd(
        ICombatFrame frame,
        ICallbackContext? context,
        byte level,
        EntitySnapshot? target,
        float? distance,
        bool withinMelee,
        bool meleeReach,
        bool nativeMeleeBlocked,
        bool moving,
        ActionTarget hostile,
        bool forecast,
        out string? matchedRuleId)
    {
        var saveBurst = SettingQuery.ReadBoolOrDefault(context, SamuraiSettings.DungeonSaveBurst, true);
        var pack = target is { } packTarget ? MeasureTrash(frame, in packTarget) : default;
        var packDying = target is not null && pack.IsDungeonTrash && saveBurst && pack.IsDyingPack();
        var skipTrashHiganbana = target is not null && pack.IsDungeonTrash && saveBurst
            && pack.IsDyingPack(maxSingleHp: 40f, maxPackAvgHp: 45f);

        var (circleHits, gokenHits) = NearbyTargets(frame);
        if (target is null && circleHits == 0 && gokenHits == 0)
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = _timeline.FightRemainingMs(timelineNowMs);
        var downtimeInMs = _timeline.NextDowntimeInMs(timelineNowMs);
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.Samurai;
        var sen = gauge?.Sen ?? SamuraiSen.None;
        var senCount = BitOperations.PopCount((uint)sen);
        var kaeshi = gauge?.Kaeshi ?? SamuraiKaeshi.None;
        var hasMeikyo = HasStatus(frame, MeikyoShisuiStatus);
        var hasTendo = level >= TendoLevel && HasStatus(frame, TendoStatus);
        var hasFugetsu = level < JinpuLevel || HasStatus(frame, FugetsuStatus);
        var hasFuka = level < ShifuLevel || HasStatus(frame, FukaStatus);

        var inOwnBurst = hasTendo
            || HasStatus(frame, OgiNamikiriReadyStatus)
            || HasStatus(frame, ZanshinReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, Ikishoten.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, _timeline, timelineNowMs, inOwnBurst,
            in BurstOptions, cachedRaidRemainingMs: ReadRaidBuffRemaining(frame, target?.ObjectId));
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        var useAoeRotation = !frame.AoeDisabled
            && (circleHits >= 3 || !nativeMeleeBlocked && !meleeReach && circleHits > 0 && (level >= FukoLevel || hasMeikyo && level >= MangetsuLevel));
        // 40–49 级还没有雪风，月花两闪已是上限。保留两闪会卡住下次彼岸花。
        var useAoeIaijutsu = !frame.AoeDisabled && (gokenHits >= 3
            || level is >= TenkaGokenLevel and < YukikazeLevel && gokenHits > 0
            || !nativeMeleeBlocked && !meleeReach && gokenHits > 0 && (sen & SamuraiSen.Setsu) == 0 && !hasMeikyo);
        var needsHiganbana = !skipTrashHiganbana && target is { } higanTarget
            && NeedsHiganbana(frame, higanTarget, level, _timeline, timelineNowMs,
                fightRemainingMs, downtimeInMs, gcdMs, raid.RemainingMs, !frame.AoeDisabled && gokenHits >= 3);

        var ctx = new SamuraiGcdContext(
            _timeline,
            frame,
            context,
            level,
            target,
            hostile,
            distance,
            withinMelee,
            meleeReach,
            moving,
            circleHits,
            gokenHits,
            useAoeRotation,
            useAoeIaijutsu,
            packDying,
            skipTrashHiganbana,
            gcdMs,
            timelineNowMs,
            fightRemainingMs,
            downtimeInMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            sen,
            senCount,
            kaeshi,
            hasMeikyo,
            hasTendo,
            hasFugetsu,
            hasFuka,
            inOwnBurst,
            raid,
            expectedSoon,
            needsHiganbana,
            forecast);

        return SamuraiGcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private DungeonPackMetrics MeasureTrash(ICombatFrame frame, in EntitySnapshot target) =>
        FrameMemo.GetDungeonPack(ref _trashMemo, frame, in target);

    private long ReadRaidBuffRemaining(ICombatFrame frame, ulong? targetObjectId) =>
        FrameMemo.GetRaidBuffRemainingMs(ref _raidMemo, frame, targetObjectId);

    internal static bool NeedsHiganbana(
        ICombatFrame frame,
        EntitySnapshot target,
        byte level,
        AcrTimelineView? timeline,
        long timelineNowMs,
        long fightRemainingMs,
        long downtimeInMs,
        long gcdMs,
        long raidRemainingMs,
        bool useAoeIaijutsu)
    {
        if (level < HiganbanaLevel || useAoeIaijutsu)
            return false;
        if (timeline is not null && target.DataId != 0 && timeline.IsDotBlacklisted(target.DataId))
            return false;

        var despawnMs = timeline is not null && target.DataId != 0 ? timeline.TargetDespawnMs(target.DataId) : null;
        var targetRemainingMs = despawnMs is { } despawn ? Math.Max(0, despawn - timelineNowMs) : long.MaxValue;
        var horizonMs = Math.Min(fightRemainingMs, Math.Min(downtimeInMs, targetRemainingMs));
        if (horizonMs < HiganbanaMinHorizonMs)
            return false;

        var dotRemaining = FrameQuery.OwnedStatusRemaining(frame, target.ObjectId, HiganbanaStatus) ?? 0;
        var threshold = raidRemainingMs > 0 && raidRemainingMs <= gcdMs + 500 ? HiganbanaBurstRefreshMs : HiganbanaRefreshMs;
        return dotRemaining <= threshold;
    }

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2_500;

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static ResolverResult SelfGcd(in ActionCatalogEntry action) =>
        IntentBuild.Gcd(action.Key, ActionTarget.Self);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Samurai, MinLevel, MaxLevel, out level);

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

    internal static bool ReadyOnTarget(ICombatFrame frame, EntitySnapshot target, bool withinRange, in ActionCatalogEntry action, bool forecast = false) =>
        ReadyOnTarget(frame, action, target, withinRange, forecast);

    internal static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange, bool forecast = false) =>
        Ready(frame, action, forecast) && CanReach(frame, action, target, withinRange);

    internal static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    // 红莲与五剑的覆盖范围不同，按当前目标方向检查是否能顺劈第二个敌人。
    internal static bool GurenHitsAnotherEnemy(ICombatFrame frame, EntitySnapshot target)
    {
        if (frame.Player.PositionYalms is not { } origin || target.PositionYalms is not { } position)
            return false;

        var direction = position - origin;
        var facing = direction.X != 0 || direction.Z != 0
            ? MathF.Atan2(direction.X, direction.Z)
            : frame.Player.FacingRadians ?? float.NaN;
        var line = new AoeRect(origin, facing, LineLength, LineHalfWidth);
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (entity.ObjectId != target.ObjectId && TargetQuery.CanBeHitByAoe(entity) && line.Contains(entity))
                return true;
        }

        return false;
    }

    private static (int CircleHits, int GokenHits) NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return default;

        var circle5 = new AoeCircle(position, CircleRadius);
        var circle8 = new AoeCircle(position, GokenRadius);
        var hits5 = 0;
        var hits8 = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (!TargetQuery.CanBeHitByAoe(entity))
                continue;
            if (circle5.Contains(entity))
                hits5++;
            if (circle8.Contains(entity))
                hits8++;
        }

        return (hits5, hits8);
    }
}
