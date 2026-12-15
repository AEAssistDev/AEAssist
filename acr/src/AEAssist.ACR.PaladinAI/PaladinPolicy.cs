using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Paladin;
using static AEAssist4.Jobs.Paladin.PaladinActions;
using static AEAssist4.Jobs.Paladin.PaladinJobFacts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>按游戏连击、实际范围命中数、战逃/安魂窗与时间轴状态构建骑士帧上下文并调度优先级链。</summary>
internal sealed class PaladinPolicy
{
    internal const long ProcMarginMs = 250;

    private static readonly PartyBurstOptions BurstOptions = new(
        ExpectedBuffStartMs: 9_000,
        CarryHorizonMs: 15_000);

    internal static readonly TankEnmitySpec EnmitySpec = new(
        JobId.Paladin,
        MinLevel: 1,
        MaxLevel: 100,
        PaladinSettings.AutoPull,
        FastBlade,
        ShieldLob,
        ShieldLobLevel,
        TotalEclipse,
        Prominence,
        Provoke,
        MeleeRange,
        RangedReach,
        ProvokeRange,
        CircleRadius,
        static (entry, id) => Accepts(in entry, id),
        ChannelGuardStatusId: PassageOfArmsStatus);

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

        if (ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold)
        {
            matchedRuleId = "pld.gcd.channel-guard";
            return channelHold;
        }

        var target = AttackTarget(frame) ?? TankDungeonEnmity.OwnedTarget(frame, context, in EnmitySpec);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var req = FrameQuery.Status(frame, frame.Player.ObjectId, RequiescatStatus);
        var reqStacks = req is { RemainingMs: null or > 0 } ? req.Value.Stacks ?? 1 : 0;
        var fofRemainingMs = Remaining(frame, FightOrFlightStatus);
        var inOwnBurst = fofRemainingMs > 0
            || reqStacks > 0
            || HasStatus(frame, ConfiteorReadyStatus)
            || HasStatus(frame, BladeOfHonorReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, FightOrFlight.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst, in BurstOptions);
        var hits = GetNearbyTargets(frame);

        var ctx = new PaladinGcdContext(
            frame,
            context,
            level,
            target,
            target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default,
            distance,
            distance is <= MeleeRange,
            distance is <= RangedReach,
            distance is <= SpellRange,
            hits,
            gcdMs,
            fightRemainingMs,
            downtimeInMs,
            fightRemainingMs <= 3 * gcdMs,
            downtimeInMs <= 2 * gcdMs,
            fofRemainingMs,
            req?.RemainingMs ?? 0,
            reqStacks,
            inOwnBurst,
            raid);

        return PaladinGcdRules.Evaluate(in ctx, out matchedRuleId);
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

        if (ChannelGuard.HoldIfChanneling(frame, PassageOfArmsStatus) is { } channelHold)
        {
            matchedRuleId = "pld.ogcd.channel-guard";
            return channelHold;
        }

        var target = AttackTarget(frame) ?? TankDungeonEnmity.OwnedTarget(frame, context, in EnmitySpec);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var melee = CanReach(frame, FastBlade, target, withinMeleeRange);
        var hits = GetNearbyTargets(frame);
        var gcdMs = GcdDuration(frame);
        var timelineNowMs = TimelineNowMs(frame);
        var fightRemainingMs = timeline?.FightRemainingMs(timelineNowMs) ?? long.MaxValue;
        var downtimeInMs = timeline?.NextDowntimeInMs(timelineNowMs) ?? long.MaxValue;
        var fofRemainingMs = Remaining(frame, FightOrFlightStatus);
        var reqStacks = FrameQuery.Status(frame, frame.Player.ObjectId, RequiescatStatus) is { RemainingMs: null or > 0 } rel
            ? rel.Stacks ?? 1 : 0;
        var inOwnBurst = fofRemainingMs > 0
            || reqStacks > 0
            || HasStatus(frame, ConfiteorReadyStatus)
            || HasStatus(frame, BladeOfHonorReadyStatus)
            || FrameQuery.RecentlyUsedAction(frame, FightOrFlight.Key, 20_000);
        var raid = PartyBurstWindow.Read(frame, target, timeline, timelineNowMs, inOwnBurst, in BurstOptions);
        var isSettled = motion?.IsSettled(frame, 1_000) ?? (frame.Player.IsMoving != true);
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, PaladinSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();

        var ctx = new PaladinOgcdContext(
            frame,
            context,
            level,
            target,
            target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default,
            distance,
            withinMeleeRange,
            melee,
            melee || hits > 0,
            hits,
            gcdMs,
            fightRemainingMs <= 3 * gcdMs,
            downtimeInMs <= 2 * gcdMs,
            fofRemainingMs,
            reqStacks,
            raid,
            isSettled,
            holdBurstForDyingTrash);

        return PaladinOgcdRules.Evaluate(in ctx, out matchedRuleId);
    }

    internal static uint ActiveCombo(ICombatFrame frame) =>
        frame.Player.Combo is { RemainingMs: > 0 } active ? active.LastActionId : 0u;

    internal static long TimelineNowMs(ICombatFrame frame) =>
        frame.Encounter.InCombat == true && frame.Encounter.CombatElapsedMs is { } elapsed
            ? Math.Max(0L, elapsed)
            : 0L;

    internal static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    internal static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    internal static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Paladin, 1, 100, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

    // 无敌对标志的当前目标必须由游戏逐技能确认；超出常规射程时仍查原生射程和视线。
    internal static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        Ready(frame, action) && CanReach(frame, action, target, withinRange);

    internal static bool CanReach(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
        target is { } enemy
        && (enemy.IsHostile == true || FrameQuery.Action(frame, action.Key)?.NativeAcceptedTargetObjectId == enemy.ObjectId)
        && TargetQuery.CanReach(frame, action.Key, enemy.ObjectId, withinRange);

    internal static ResolverResult SelfOgcd(in ActionCatalogEntry action) =>
        IntentBuild.Ogcd(action.Key, target: ActionTarget.Self);

    internal static bool HasStatus(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId) is { RemainingMs: null or > 0 };

    internal static long Remaining(ICombatFrame frame, uint statusId) =>
        FrameQuery.Status(frame, frame.Player.ObjectId, statusId)?.RemainingMs ?? 0;

    internal static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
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
