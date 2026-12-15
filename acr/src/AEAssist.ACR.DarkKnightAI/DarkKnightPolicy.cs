using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.DarkKnight;
using static AEAssist4.Jobs.DarkKnight.DarkKnightActions;
using static AEAssist4.Jobs.DarkKnight.DarkKnightJobFacts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>按游戏连击、实际范围命中数、暗血、魔力与暗黑时长构建暗黑骑士帧上下文并调度优先级链（单帧缓存怪群与近战目标统计）。</summary>
internal sealed class DarkKnightPolicy
{
    internal const long ProcMarginMs = 250;
    private const long DarksideRefreshThresholdMs = 5_000;
    private const uint MpCapReserveThreshold = 8_800;

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 5_000,
        CarryHorizonMs: 15_000);

    internal static readonly TankEnmitySpec EnmitySpec = new(
        JobId.DarkKnight,
        MinLevel,
        MaxLevel,
        DarkKnightSettings.AutoPull,
        HardSlash,
        Unmend,
        UnmendLevel,
        Unleash,
        StalwartSoul,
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
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.DarkKnight;
        var blood = gauge?.Blood ?? 0;
        var shadowRemaining = gauge?.ShadowRemainingMs ?? 0;

        var deliriumNew = FrameQuery.Status(frame, frame.Player.ObjectId, Delirium3836Status);
        var deliriumNewStacks = deliriumNew is { RemainingMs: null or > 0 } ? deliriumNew.Value.Stacks ?? 1 : 0;
        var deliriumOld = FrameQuery.Status(frame, frame.Player.ObjectId, Delirium1972Status);
        var deliriumOldStacks = deliriumOld is { RemainingMs: null or > 0 } ? deliriumOld.Value.Stacks ?? 1 : 0;
        var inOwnBurst = deliriumNewStacks > 0
            || deliriumOldStacks > 0
            || HasStatus(frame, BloodWeaponStatus)
            || HasStatus(frame, ScornStatus)
            || shadowRemaining > 0
            || FrameQuery.RecentlyUsedAction(frame, LivingShadow.Key, 22_000)
            || FrameQuery.RecentlyUsedAction(frame, BloodWeapon.Key, 16_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst, in BurstOptions);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        var combo = PickCombo(frame, level, target, withinMeleeRange, hits);
        var comboBloodOverflow = combo is { } nextCombo
            && blood + DarkKnightActionTable.ComboBloodGain(nextCombo, level) > BloodCap;
        var bloodWeaponStacks = FrameQuery.Status(frame, frame.Player.ObjectId, BloodWeaponStatus) is { RemainingMs: null or > 0 } bw
            ? bw.Stacks ?? 1 : 0;
        var bloodWeaponOverflow = level >= BloodspillerLevel && bloodWeaponStacks > 0
            && blood + BloodWeaponBloodGain > BloodCap;

        var disesteemReady = HasStatus(frame, ScornStatus)
            && ReadyOnTarget(frame, Disesteem, target, distance is <= LineLength);
        var scornRemaining = Remaining(frame, ScornStatus);
        var delirium3Step = deliriumNewStacks > 0
            ? PickDelirium3Step(frame, gauge?.DeliriumStep ?? DarkKnightDeliriumStep.ScarletDelirium,
                target, withinMeleeRange, hits, preferAreaSpenders)
            : null;
        var bloodSpender = deliriumOldStacks > 0 || (blood >= BloodCost && deliriumNewStacks == 0)
            ? PickBloodSpender(frame, level, target, withinMeleeRange, hits, preferAreaSpenders)
            : null;
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, DarkKnightSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();
        var roomBeforeBurst = !holdBurstForDyingTrash && NeedsBloodRoomBeforeDelirium(frame, level, blood, gcdMs);

        var ctx = new DarkKnightGcdContext(
            frame,
            context,
            target,
            hostile,
            distance is <= RangedReach,
            gcdMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            blood,
            deliriumNew?.RemainingMs,
            deliriumNewStacks,
            deliriumOldStacks,
            raid,
            expectedSoon,
            combo,
            comboBloodOverflow,
            bloodWeaponOverflow,
            disesteemReady,
            scornRemaining,
            delirium3Step,
            bloodSpender,
            holdBurstForDyingTrash,
            roomBeforeBurst);

        return DarkKnightGcdRules.Evaluate(in ctx, out matchedRuleId);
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
        var melee = CanReach(frame, HardSlash, target, withinMeleeRange);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var (hits, preferArea) = GetNearbyTargets(frame);
        var hasUptime = melee || hits > 0 || distance is <= LineLength;
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, DarkKnightSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();

        var gauge = frame.JobGauge?.DarkKnight;
        var darksideMs = gauge?.DarksideRemainingMs ?? 0;
        var hasDarkArts = gauge?.HasDarkArts == true;
        var blood = gauge?.Blood ?? 0;
        var shadowRemaining = gauge?.ShadowRemainingMs ?? 0;
        var mp = frame.Player.CurrentMp ?? 0;

        var inOwnBurst = HasStatus(frame, Delirium3836Status)
            || HasStatus(frame, Delirium1972Status)
            || HasStatus(frame, BloodWeaponStatus)
            || HasStatus(frame, ScornStatus)
            || shadowRemaining > 0
            || FrameQuery.RecentlyUsedAction(frame, LivingShadow.Key, 22_000)
            || FrameQuery.RecentlyUsedAction(frame, BloodWeapon.Key, 16_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst, in BurstOptions);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        var darksideAction = PickDarksideSpender(frame, level, target, withinMeleeRange, distance, hits, preferArea);
        var needInitialDarkside = darksideMs == 0 && darksideAction is not null;
        var urgentDarkside = (darksideMs <= DarksideRefreshThresholdMs || downtimeSoon && darksideMs <= 35_000)
            && darksideAction is not null;
        var nearMpCap = mp >= MpCapReserveThreshold
            || (mp >= 7_800 && (HasStatus(frame, BloodWeaponStatus) || HasStatus(frame, Delirium3836Status)));

        var ctx = new DarkKnightOgcdContext(
            frame,
            context,
            timeline,
            timelineNowMs,
            level,
            target,
            hostile,
            withinMeleeRange,
            distance is <= RangedReach,
            distance is <= LineLength,
            melee,
            hasUptime,
            hits,
            gcdMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            pack.IsDungeonTrash,
            holdBurstForDyingTrash,
            darksideMs,
            hasDarkArts,
            blood,
            mp,
            inOwnBurst,
            raid,
            expectedSoon,
            darksideAction,
            needInitialDarkside,
            urgentDarkside,
            nearMpCap,
            isSettled);

        return DarkKnightOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static ActionCatalogEntry? PickCombo(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits)
    {
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;
        if (hits > 0 && combo == Unleash.CanonicalId && Ready(frame, StalwartSoul))
            return StalwartSoul;

        // 刚魂解锁后双目标能更快回蓝和积累暗血，94 级近战精通后单体连击反超。
        var preferAreaCombo = hits >= 3 || hits == 2
            && (level < SouleaterLevel || level is >= StalwartSoulLevel and < MeleeMastery2Level
                || !CanReach(frame, HardSlash, target, withinMeleeRange));
        if (preferAreaCombo && Ready(frame, Unleash))
            return Unleash;

        if (combo == SyphonStrike.CanonicalId && ReadyOnTarget(frame, Souleater, target, withinMeleeRange))
            return Souleater;
        if (combo == HardSlash.CanonicalId && ReadyOnTarget(frame, SyphonStrike, target, withinMeleeRange))
            return SyphonStrike;
        return ReadyOnTarget(frame, HardSlash, target, withinMeleeRange) ? HardSlash : null;
    }

    private static ActionCatalogEntry? PickDelirium3Step(ICombatFrame frame, DarkKnightDeliriumStep step,
        EntitySnapshot? target, bool withinMeleeRange, int hits, bool preferAreaSpenders)
    {
        if (hits >= 3 || (hits > 0 && (preferAreaSpenders || !withinMeleeRange)))
        {
            if (Ready(frame, Impalement))
                return Impalement;
        }

        var candidate = step switch
        {
            DarkKnightDeliriumStep.Comeuppance => Comeuppance,
            DarkKnightDeliriumStep.Torcleaver => Torcleaver,
            _ => ScarletDelirium
        };
        if (ReadyOnTarget(frame, candidate, target, withinMeleeRange))
            return candidate;

        return hits > 0 && Ready(frame, Impalement) ? Impalement : null;
    }

    private static ActionCatalogEntry? PickBloodSpender(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits, bool preferAreaSpenders)
    {
        var singleReady = ReadyOnTarget(frame, Bloodspiller, target, withinMeleeRange);
        var singleInRange = singleReady || CanReach(frame, Bloodspiller, target, withinMeleeRange);
        if (hits > 0 && (preferAreaSpenders || !singleInRange
            || hits * DarkKnightActionTable.QuietusPotency > DarkKnightActionTable.BloodspillerPotency(level))
            && Ready(frame, Quietus))
            return Quietus;

        return singleReady ? Bloodspiller : null;
    }

    private static ActionCatalogEntry? PickDarksideSpender(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, float? distance, int hits, bool preferArea)
    {
        var edgeReady = ReadyOnTarget(frame, EdgeOfDarkness, target, withinMeleeRange);
        var floodReady = ReadyOnTarget(frame, FloodOfDarkness, target, distance is <= LineLength);
        var edgeInRange = edgeReady || CanReach(frame, EdgeOfDarkness, target, withinMeleeRange);
        // 30–39 级只有暗黑波动能维持暗黑。直线技能只需主目标可达，不要求身边另有敌人。
        if (floodReady && (level < EdgeOfDarknessLevel || !edgeInRange || preferArea
            || hits * DarkKnightActionTable.FloodPotency(level) > DarkKnightActionTable.EdgePotency(level)))
            return FloodOfDarkness;

        return edgeReady ? EdgeOfDarkness : null;
    }

    internal static bool NeedsBloodRoomBeforeDelirium(ICombatFrame frame, byte level, byte blood, long gcdMs) =>
        !frame.BurstDisabled
        && level >= BloodspillerLevel
        && blood > BloodCap - 3 * BloodWeaponBloodGain
        && !HasStatus(frame, Delirium3836Status)
        && !HasStatus(frame, Delirium1972Status)
        && !HasStatus(frame, BloodWeaponStatus)
        && FrameQuery.ActionReadySoon(frame, BloodWeapon.Key, gcdMs);

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.DarkKnight, MinLevel, MaxLevel, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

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

        return (hits, includesBoss && hits >= 3);
    }
}
