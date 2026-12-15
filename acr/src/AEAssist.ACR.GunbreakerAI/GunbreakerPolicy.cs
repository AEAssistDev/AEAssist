using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Gunbreaker;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerActions;
using static AEAssist4.Jobs.Gunbreaker.GunbreakerJobFacts;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>绝枪战士 7.58 纯优先级循环：构建单帧上下文并调度 GCD/oGCD 优先级链（单帧缓存怪群与近战目标统计）。</summary>
internal sealed class GunbreakerPolicy
{
    internal const long ProcMarginMs = 250;
    private const long TimelineBurstHoldLimitMs = 10_000;

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 9_000,
        CarryHorizonMs: 15_000);

    internal static readonly TankEnmitySpec EnmitySpec = new(
        JobId.Gunbreaker,
        MinLevel,
        MaxLevel,
        GunbreakerSettings.AutoPull,
        KeenEdge,
        LightningShot,
        LightningShotLevel,
        DemonSlice,
        DemonSlaughter,
        Provoke,
        MeleeRange,
        RangedReach,
        ProvokeRange,
        CircleRadius,
        static (entry, id) => Accepts(in entry, id));

    private FrameSliceMemo<EntitySnapshot, int> _nearbyMemo;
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

        var gauge = frame.JobGauge?.Gunbreaker;
        var ammo = gauge?.Ammo ?? 0;
        var ammoStep = gauge?.AmmoComboStep ?? 0;
        var baseCap = MaxAmmo(level);
        var bloodfestLeft = Remaining(frame, BloodfestCapStatus);
        var maxAmmo = bloodfestLeft > 0 ? 2 * baseCap : baseCap;
        var hits = GetNearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var noMercyRemaining = Remaining(frame, NoMercyStatus);
        var inNoMercy = noMercyRemaining > 0;
        var noMercyCd = CooldownRemaining(frame, NoMercy);
        var noMercySoon = !frame.BurstDisabled && noMercyCd <= 2 * gcdMs && !inNoMercy && !dumpBeforeFightEnd;
        var readyToBreakMs = Remaining(frame, ReadyToBreakStatus);
        var readyToReignMs = Remaining(frame, ReadyToReignStatus);

        var inOwnBurst = inNoMercy
            || readyToBreakMs > 0
            || readyToReignMs > 0
            || ammoStep > 0
            || FrameQuery.RecentlyUsedAction(frame, NoMercy.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst, in BurstOptions);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        var sonicBreakReady = readyToBreakMs > 0 && hits < (level >= FatedCircleLevel ? 6 : 7)
            && ReadyOnTarget(frame, SonicBreak, target, withinMeleeRange);
        var combo = PickCombo(frame, level, target, withinMeleeRange, hits);
        var comboWouldOvercap = maxAmmo > 0 && ammo >= maxAmmo
            && (combo == SolidBarrel || combo == DemonSlaughter);

        var doubleDownReady = level >= DoubleDownLevel && hits > 0 && ammo >= 2 && Ready(frame, DoubleDown);
        // 续剑、命运之环和近战精通分别改变烈牙三连的收益；只限制起手，已开连击照常接完。
        var gnashingTargetLimit = level switch
        {
            >= MeleeMasteryIILevel => 2,
            >= FatedCircleLevel => 3,
            >= ContinuationLevel => 5,
            _ => 3
        };
        var gnashingReady = level >= GnashingFangLevel && hits <= gnashingTargetLimit && ammo >= 1 && ammoStep == 0
            && ReadyOnTarget(frame, GnashingFang, target, withinMeleeRange);
        var reignReady = readyToReignMs > 0 && ammoStep == 0
            && ReadyOnTarget(frame, ReignOfBeasts, target, withinMeleeRange);
        var spender = ammo >= 1 ? PickCartridgeSpender(frame, level, target, withinMeleeRange, hits) : null;

        var ctx = new GunbreakerGcdContext(
            frame,
            context,
            level,
            target,
            hostile,
            withinMeleeRange,
            distance is <= RangedReach,
            gcdMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            ammo,
            ammoStep,
            baseCap,
            bloodfestLeft,
            inNoMercy,
            noMercyCd,
            noMercySoon,
            readyToBreakMs,
            readyToReignMs,
            raid,
            expectedSoon,
            combo,
            comboWouldOvercap,
            doubleDownReady,
            gnashingReady,
            reignReady,
            sonicBreakReady,
            spender);

        return GunbreakerGcdRules.Evaluate(in ctx, out matchedRuleId);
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

        var target = AttackTarget(frame) ?? TankDungeonEnmity.OwnedTarget(frame, context, in EnmitySpec);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var melee = CanReach(frame, KeenEdge, target, withinMeleeRange);
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        var hits = GetNearbyTargets(frame);
        var hasUptime = melee || hits > 0;
        var isSettled = motion?.IsSettled(frame, 1_000) ?? (frame.Player.IsMoving != true);
        var continuation = TryPickContinuation(frame, target, withinMeleeRange, hostile, hits);

        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var dumpBeforeFightEnd = fightRemainingMs <= 3 * gcdMs;
        var downtimeSoon = downtimeInMs <= 2 * gcdMs;

        var gauge = frame.JobGauge?.Gunbreaker;
        var ammo = gauge?.Ammo ?? 0;
        var ammoStep = gauge?.AmmoComboStep ?? 0;
        var inNoMercy = HasStatus(frame, NoMercyStatus);
        var noMercyCd = CooldownRemaining(frame, NoMercy);
        var readyToReign = HasStatus(frame, ReadyToReignStatus);

        var inOwnBurst = inNoMercy
            || HasStatus(frame, ReadyToBreakStatus)
            || readyToReign
            || ammoStep > 0
            || FrameQuery.RecentlyUsedAction(frame, NoMercy.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst, in BurstOptions);

        // 若小队有团辅职业且起手尚未打完第一套基础连击攒晶壤，或团辅将在 ~1 个 GCD 内落地，短暂延后无情对齐团辅。
        var openerWaitingForRaidBuff = frame.Encounter.CombatElapsedMs is >= 0 and < 7_000
            && raid.RemainingMs == 0
            && RaidBuffQuery.HasPartyBuffer(frame)
            && ammo == 0
            && level >= SolidBarrelLevel;
        var waitingForImminentRaidBuff = !dumpBeforeFightEnd
            && raid.RemainingMs == 0
            && raid.ExpectedInMs is > 0 and <= 3_500;
        var timelineBurstHold = timeline is { HasBurstWindows: true }
            && !timeline.IsBurstAllowed(timelineNowMs)
            && timeline.NextAllowedBurstInMs(timelineNowMs) <= TimelineBurstHoldLimitMs
            && (fightRemainingMs == long.MaxValue || fightRemainingMs > timeline.NextAllowedBurstInMs(timelineNowMs) + TimelineBurstHoldLimitMs);
        var downtimeBurstHold = downtimeInMs is > 0 and <= TimelineBurstHoldLimitMs;
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, GunbreakerSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();

        var ctx = new GunbreakerOgcdContext(
            frame,
            context,
            level,
            target,
            hostile,
            withinMeleeRange,
            distance is <= BloodfestRange,
            melee,
            hasUptime,
            hits,
            gcdMs,
            fightRemainingMs,
            dumpBeforeFightEnd,
            downtimeSoon,
            inNoMercy,
            noMercyCd,
            readyToReign,
            openerWaitingForRaidBuff,
            waitingForImminentRaidBuff,
            timelineBurstHold,
            downtimeBurstHold,
            holdBurstForDyingTrash,
            isSettled,
            continuation);

        return GunbreakerOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    private static ResolverResult? TryPickContinuation(
        ICombatFrame frame,
        EntitySnapshot? target,
        bool withinMeleeRange,
        ActionTarget hostile,
        int hits)
    {
        if (HasStatus(frame, ReadyToRipStatus) && ReadyOnTarget(frame, JugularRip, target, withinMeleeRange))
            return IntentBuild.Ogcd(JugularRip.Key, target: hostile);
        if (HasStatus(frame, ReadyToTearStatus) && ReadyOnTarget(frame, AbdomenTear, target, withinMeleeRange))
            return IntentBuild.Ogcd(AbdomenTear.Key, target: hostile);
        if (HasStatus(frame, ReadyToGougeStatus) && ReadyOnTarget(frame, EyeGouge, target, withinMeleeRange))
            return IntentBuild.Ogcd(EyeGouge.Key, target: hostile);
        if (HasStatus(frame, ReadyToBlastStatus) && ReadyOnTarget(frame, Hypervelocity, target, withinMeleeRange))
            return IntentBuild.Ogcd(Hypervelocity.Key, target: hostile);
        if (hits > 0 && HasStatus(frame, ReadyToRazeStatus) && Ready(frame, FatedBrand))
            return SelfOgcd(FatedBrand);
        return null;
    }

    private static ActionCatalogEntry? PickCombo(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits)
    {
        var combo = frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0;

        if (hits > 0 && combo == DemonSlice.CanonicalId && Ready(frame, DemonSlaughter))
            return DemonSlaughter;

        var preferAreaCombo = (hits >= 3 || hits == 2 && (level < SolidBarrelLevel
            || level is >= DemonSlaughterLevel and < MeleeMasteryIILevel && combo != BrutalShell.CanonicalId
            || !CanReach(frame, KeenEdge, target, withinMeleeRange)))
            && level >= DemonSliceLevel && Ready(frame, DemonSlice);
        if (preferAreaCombo)
            return DemonSlice;

        if (combo == BrutalShell.CanonicalId && ReadyOnTarget(frame, SolidBarrel, target, withinMeleeRange))
            return SolidBarrel;
        if (combo == KeenEdge.CanonicalId && ReadyOnTarget(frame, BrutalShell, target, withinMeleeRange))
            return BrutalShell;
        return ReadyOnTarget(frame, KeenEdge, target, withinMeleeRange) ? KeenEdge : null;
    }

    private static ActionCatalogEntry? PickCartridgeSpender(ICombatFrame frame, byte level, EntitySnapshot? target,
        bool withinMeleeRange, int hits)
    {
        var singleReady = ReadyOnTarget(frame, BurstStrike, target, withinMeleeRange);
        var singleInRange = withinMeleeRange || singleReady;
        if (hits >= 2 || (hits > 0 && !singleInRange))
        {
            if (level >= FatedCircleLevel && Ready(frame, FatedCircle))
                return FatedCircle;
        }

        return singleReady && hits < 3 ? BurstStrike : null;
    }

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Gunbreaker, MinLevel, MaxLevel, out level);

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

    private static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    private static long CooldownRemaining(ICombatFrame frame, in ActionCatalogEntry action) =>
        FrameQuery.Action(frame, action.Key) is { IsUnlocked: true, CooldownRemainingMs: { } ms } ? Math.Max(0L, ms) : long.MaxValue;

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    private int GetNearbyTargets(ICombatFrame frame)
    {
        var pos = frame.Player.PositionYalms;
        var key1 = pos is { } p
            ? (ulong)BitConverter.SingleToUInt32Bits(p.X) | ((ulong)BitConverter.SingleToUInt32Bits(p.Z) << 32)
            : 0UL;
        var key2 = (pos is { } py ? (ulong)BitConverter.SingleToUInt32Bits(py.Y) : 0UL)
            | (pos.HasValue ? 1UL << 32 : 0UL)
            | (frame.AoeDisabled ? 1UL << 33 : 0UL);
        if (_nearbyMemo.TryGet(frame.Header, frame.Entities, key1, key2, out var cached))
            return cached;

        return _nearbyMemo.Store(frame.Header, frame.Entities, NearbyTargets(frame), key1, key2);
    }

    private DungeonPackMetrics GetPackMetrics(ICombatFrame frame, EntitySnapshot? target) =>
        target is { } targetEntity
            ? FrameMemo.GetDungeonPack(ref _packMemo, frame, in targetEntity)
            : default;

    private static int NearbyTargets(ICombatFrame frame)
    {
        if (frame.AoeDisabled || frame.Player.PositionYalms is not { } position)
            return 0;

        var circle = new AoeCircle(position, CircleRadius);
        var hits = 0;
        foreach (ref readonly var entity in frame.Entities.Span)
        {
            if (TargetQuery.CanBeHitByAoe(entity) && circle.Contains(entity))
                hits++;
        }

        return hits;
    }
}
