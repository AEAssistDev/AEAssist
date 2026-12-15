using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Warrior;
using static AEAssist4.Jobs.Warrior.WarriorActions;
using static AEAssist4.Jobs.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>按游戏连击、实际范围命中数和可用资源构建战士帧上下文并调度优先级链（单帧缓存怪群与近战目标统计）。</summary>
internal sealed class WarriorPolicy
{
    internal const long ProcMarginMs = 250;
    // 解放的三次消耗在 15 秒窗口内额外回转 15 秒战嚎。
    private const long ReleaseChargeHorizonMs = ReleaseDurationMs + ReleaseStacks * InfuriateReductionMs;

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 9_000,
        CarryHorizonMs: 24_000,
        TimelineSettledStartMs: 5_000,
        MinSettledWindowMs: 15_000,
        OnTimeBurstTailLimitMs: 36_000);

    internal static readonly TankEnmitySpec EnmitySpec = new(
        JobId.Warrior,
        MinLevel: 1,
        MaxLevel: 100,
        WarriorSettings.AutoPull,
        HeavySwing,
        Tomahawk,
        TomahawkLevel,
        Overpower,
        Tempest,
        Provoke,
        MeleeRange,
        RangedReach,
        ProvokeRange,
        CircleRadius,
        static (entry, id) => Accepts(in entry, id));

    private FrameSliceMemo<EntitySnapshot, (int Hits, bool PreferAreaSpenders)> _nearbyMemo;
    private FrameSliceMemo<EntitySnapshot, DungeonPackMetrics> _packMemo;

    public void Reset()
    {
        _nearbyMemo.Reset();
        _packMemo.Reset();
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
        _ = motion;
        if (!TryLevel(frame, out var level))
        {
            matchedRuleId = null;
            return ResolverResult.NoDecision;
        }

        var target = AttackTarget(frame) ?? TankDungeonEnmity.OwnedTarget(frame, context, in EnmitySpec);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;

        var (hits, preferAreaSpenders) = GetNearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var gcdLeadMs = frame.Encounter.InCombat == true && frame.ExecutionWindow.GcdRemainingMs is > 0 and { } rem ? rem : 0L;
        var timelineNowMs = TimelineNowMs(frame);
        var effectiveNowMs = timelineNowMs + gcdLeadMs;
        var fightRemainingMs = timeline?.FightRemainingMs(effectiveNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(effectiveNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var release = FrameQuery.Status(frame, frame.Player.ObjectId, ReleaseStatus);
        var releaseStacks = release is { RemainingMs: null or > 0 } ? release.Value.Stacks ?? 1 : 0;
        var inOwnBurst = releaseStacks > 0
            || HasStatus(frame, RendReadyStatus)
            || HasStatus(frame, RuinationReadyStatus)
            || HasStatus(frame, WrathReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, Burst.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, effectiveNowMs, inOwnBurst, in BurstOptions, gcdLeadMs);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var tempest = Remaining(frame, TempestStatus);
        var beast = frame.JobGauge?.Warrior?.Beast;
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, WarriorSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();
        var holdNonExpiringRend = frame.Player.IsMoving == true
            && SettingQuery.ReadBoolOrDefault(context, WarriorSettings.HoldOnslaughtWhileMoving, true);
        var infuriateNeedsRoom = NeedsInfuriateRoom(frame, beast, InfuriateCapHorizon(level, gcdMs));
        var roomBeforeRelease = !holdBurstForDyingTrash && NeedsRoomBeforeRelease(frame, level, beast, gcdMs);
        var extendWithRelease = !frame.BurstDisabled && !holdBurstForDyingTrash && !roomBeforeRelease && releaseStacks == 0
            && (Ready(frame, Burst) && tempest > 4 * gcdMs + ProcMarginMs
                || FrameQuery.ActionReadySoon(frame, Burst.Key, gcdMs) && tempest > 5 * gcdMs + ProcMarginMs);
        var tempestNeededForFight = tempest <= fightRemainingMs;
        var refreshTempest = tempest <= Math.Clamp(5 * gcdMs, 10_000, 15_000) && !extendWithRelease && tempestNeededForFight;
        var combo = PickCombo(frame, level, target, withinMeleeRange, hits, refreshTempest);
        var overflow = combo is { } next && beast + WarriorActionTable.ComboBeastGain(next, level) > BeastCap;

        var ruinationReady = HasStatus(frame, RuinationReadyStatus)
            && CanReach(frame, HeavySwing, target, withinMeleeRange)
            && ReadyOnTarget(frame, Ruination, target, withinMeleeRange);
        var rendReady = !frame.IsProactiveAttack && HasStatus(frame, RendReadyStatus)
            && CanReach(frame, HeavySwing, target, withinMeleeRange)
            && ReadyOnTarget(frame, Rend, target, withinMeleeRange);
        var chaos = beast is >= BeastCost && HasStatus(frame, NascentChaosStatus)
            ? PickChaos(frame, level, target, withinMeleeRange, hits, preferAreaSpenders) : null;
        var spender = beast is >= BeastCost || releaseStacks > 0
            ? PickSpender(frame, level, target, withinMeleeRange, hits, preferAreaSpenders) : null;
        var chaosRemaining = Math.Max(0L, Remaining(frame, NascentChaosStatus) - gcdLeadMs);
        var infuriateAtMax = beast is > BeastCap - BeastCost && !HasStatus(frame, NascentChaosStatus)
            && FrameQuery.Action(frame, Infuriate.Key) is { CurrentCharges: { } infCharges, MaximumCharges: > 1 and { } infMax }
            && infCharges >= infMax;

        var ctx = new WarriorGcdContext(
            frame,
            context,
            target,
            hostile,
            distance is <= RangedReach,
            gcdMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            release?.RemainingMs,
            releaseStacks,
            tempest,
            raid,
            expectedSoon,
            roomBeforeRelease,
            infuriateNeedsRoom,
            infuriateAtMax,
            holdNonExpiringRend,
            overflow,
            combo,
            ruinationReady,
            rendReady,
            chaos,
            spender,
            chaosRemaining);

        return WarriorGcdRules.Evaluate(in ctx, out matchedRuleId);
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

        var isSettled = motion?.IsSettled(frame, 1_000) ?? (frame.Player.IsMoving != true);
        var target = AttackTarget(frame) ?? TankDungeonEnmity.OwnedTarget(frame, context, in EnmitySpec);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var melee = CanReach(frame, HeavySwing, target, withinMeleeRange);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var hits = GetNearbyTargets(frame).Hits;
        var tempest = HasStatus(frame, TempestStatus);
        var canApplyTempest = level >= (frame.AoeDisabled ? TempestSingleLevel : TempestAoeLevel);
        var hasUptime = melee || hits > 0;
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var releaseStacks = FrameQuery.Status(frame, frame.Player.ObjectId, ReleaseStatus) is { RemainingMs: null or > 0 } rel
            ? rel.Stacks ?? 1 : 0;
        var releasing = releaseStacks > 0;
        var inOwnBurst = releasing
            || HasStatus(frame, RendReadyStatus)
            || HasStatus(frame, RuinationReadyStatus)
            || HasStatus(frame, WrathReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, Burst.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst, in BurstOptions);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var beast = frame.JobGauge?.Warrior?.Beast;
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, WarriorSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();
        var roomBeforeRelease = NeedsRoomBeforeRelease(frame, level, beast, gcdMs);

        var ctx = new WarriorOgcdContext(
            frame,
            context,
            level,
            target,
            hostile,
            withinMeleeRange,
            distance is <= RangedReach,
            melee,
            hasUptime,
            hits,
            gcdMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            releasing,
            canApplyTempest,
            tempest,
            beast,
            raid,
            expectedSoon,
            isSettled,
            holdBurstForDyingTrash,
            roomBeforeRelease);

        return WarriorOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static ActionCatalogEntry? PickCombo(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits, bool refreshTempest)
    {
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        if (hits > 0 && combo == Overpower.CanonicalId && Ready(frame, Tempest))
            return Tempest;

        // 拉小怪时覆盖两只即可起手打范围连击。40–49 级也可用秘银暴风建立战场风暴。
        var preferAreaCombo = hits >= 3 || hits == 2
            && (level < 26 || target is { IsHostile: true, IsBoss: not true, IsDummy: not true });
        var needsAreaTempest = hits > 0 && refreshTempest && level is >= TempestAoeLevel and < TempestSingleLevel;
        if ((preferAreaCombo || needsAreaTempest) && Ready(frame, Overpower))
            return Overpower;

        if (combo == Maim.CanonicalId)
        {
            if (refreshTempest && ReadyOnTarget(frame, StormsEye, target, withinMeleeRange))
                return StormsEye;
            if (ReadyOnTarget(frame, StormsPath, target, withinMeleeRange))
                return StormsPath;
        }
        if (combo == HeavySwing.CanonicalId && ReadyOnTarget(frame, Maim, target, withinMeleeRange))
            return Maim;
        return ReadyOnTarget(frame, HeavySwing, target, withinMeleeRange) ? HeavySwing : null;
    }

    private static ActionCatalogEntry? PickSpender(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits, bool preferAreaSpenders)
    {
        var singleReady = ReadyOnTarget(frame, SingleSpender, target, withinMeleeRange);
        var singleInRange = withinMeleeRange || singleReady;
        if (hits > 0 && (preferAreaSpenders || !singleInRange
            || hits * WarriorActionTable.AreaSpenderPotency(level) > WarriorActionTable.SingleSpenderPotency(level))
            && Ready(frame, AreaSpender))
            return AreaSpender;
        return singleReady ? SingleSpender : null;
    }

    private static ActionCatalogEntry? PickChaos(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits, bool preferAreaSpenders)
    {
        var singleReady = ReadyOnTarget(frame, InnerChaos, target, withinMeleeRange);
        var singleInRange = withinMeleeRange || singleReady;
        if (hits > 0 && (preferAreaSpenders || !singleInRange || level < InnerChaosLevel
            || hits * WarriorActionTable.ChaoticCyclonePotency > WarriorActionTable.InnerChaosPotency)
            && Ready(frame, ChaoticCyclone))
            return ChaoticCyclone;
        return singleReady ? InnerChaos : null;
    }

    private static bool NeedsInfuriateRoom(ICombatFrame frame, byte? beast, long horizon) =>
        beast is > BeastCap - BeastCost && !HasStatus(frame, NascentChaosStatus)
        && NearChargeCap(FrameQuery.Action(frame, Infuriate.Key), horizon);

    private static bool NeedsRoomBeforeRelease(ICombatFrame frame, byte level, byte? beast, long gcdMs) =>
        !frame.BurstDisabled && level >= ReleaseLevel
        && !HasStatus(frame, ReleaseStatus) && !HasStatus(frame, WrathReadyStatus)
        && FrameQuery.ActionReadySoon(frame, Burst.Key, gcdMs)
        && NeedsInfuriateRoom(frame, beast, ReleaseChargeHorizonMs);

    internal static long InfuriateCapHorizon(byte level, long gcdMs) =>
        gcdMs + (level >= InfuriateMasteryLevel ? InfuriateReductionMs : 0);

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Warrior, 1, 100, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

    // 无敌对标志的当前目标必须由游戏逐技能确认；超出常规射程时仍查原生射程和视线。
    internal static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        Ready(frame, action) && CanReach(frame, action, target, withinRange);

    private static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    private (int Hits, bool PreferAreaSpenders) GetNearbyTargets(ICombatFrame frame)
    {
        var pos = frame.Player.PositionYalms;
        var key1 = pos is { } p
            ? (ulong)BitConverter.SingleToUInt32Bits(p.X) | ((ulong)BitConverter.SingleToUInt32Bits(p.Z) << 32)
            : 0UL;
        var key2 = (pos is { } py ? (ulong)BitConverter.SingleToUInt32Bits(py.Y) : 0UL)
            | (pos.HasValue ? 1UL << 32 : 0UL)
            | (frame.AoeDisabled ? 1UL << 33 : 0UL)
            | (TriState(frame.Encounter.InCombat) << 34)
            | (TriState(frame.Encounter.InBossBattle) << 36)
            | (frame.Encounter.DutyState is { } duty ? (1UL << 38) | ((ulong)(byte)duty << 39) : 0UL);
        if (_nearbyMemo.TryGet(frame.Header, frame.Entities, key1, key2, out var cached))
            return cached;

        return _nearbyMemo.Store(frame.Header, frame.Entities, NearbyTargets(frame), key1, key2);
    }

    private DungeonPackMetrics GetPackMetrics(ICombatFrame frame, EntitySnapshot? target) =>
        target is { } targetEntity
            ? FrameMemo.GetDungeonPack(ref _packMemo, frame, in targetEntity)
            : default;

    private static ulong TriState(bool? value) => value switch
    {
        false => 1UL,
        true => 2UL,
        _ => 0UL,
    };

    private static (int Hits, bool PreferAreaSpenders) NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return default;

        var bossBattle = frame.Encounter is { InCombat: true, InBossBattle: true, DutyState: DutyState.InProgress };
        var circle = new AoeCircle(position, CircleRadius);
        var hits = 0;
        var includesBoss = false;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (!TargetQuery.CanBeHitByAoe(entity) || !circle.Contains(entity))
                continue;

            hits++;
            includesBoss |= bossBattle && entity is { IsBoss: true, CurrentHp: > 1, IsDummy: not true, HasIgnoreMarker: false };
        }

        // 同时命中首领与多个目标时，优先对部位和小怪分摊兽魂伤害。
        return (hits, includesBoss && hits >= 3);
    }
}
