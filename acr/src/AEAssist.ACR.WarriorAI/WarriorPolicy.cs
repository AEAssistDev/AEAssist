using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Warrior;
using static AEAssist4.Jobs.Warrior.WarriorActions;
using static AEAssist4.Jobs.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>按游戏连击、实际范围命中数和可用资源选择战士动作（单帧缓存怪群与近战目标统计）。</summary>
internal sealed class WarriorPolicy
{
    private const long NeverMs = long.MinValue;
    private const long ProcMarginMs = 250;
    private const long TomahawkLeadMs = 500;
    // 解放的三次消耗在 15 秒窗口内额外回转 15 秒战嚎。
    private const long ReleaseChargeHorizonMs = ReleaseDurationMs + ReleaseStacks * InfuriateReductionMs;

    private long _nearbySampledAtMs = NeverMs;
    private ulong _nearbyRuntimeSessionId;
    private long _nearbySamplerGeneration;
    private bool _nearbyAoeDisabled;
    private System.Numerics.Vector3? _nearbyPlayerPosition;
    private bool? _nearbyInCombat;
    private bool? _nearbyInBossBattle;
    private DutyState? _nearbyDutyState;
    private ReadOnlyMemory<EntitySnapshot> _nearbyEntities;
    private (int Hits, bool PreferAreaSpenders) _nearbyResult;

    private long _packSampledAtMs = NeverMs;
    private ulong _packRuntimeSessionId;
    private long _packSamplerGeneration;
    private ulong _packTargetObjectId;
    private uint? _packTargetCurrentHp;
    private uint? _packTargetMaxHp;
    private bool? _packTargetIsBoss;
    private bool? _packTargetIsDummy;
    private bool? _packIsDungeon;
    private bool? _packInBossBattle;
    private ReadOnlyMemory<EntitySnapshot> _packEntities;
    private DungeonPackMetrics _packMetrics;

    public void Reset()
    {
        _nearbySampledAtMs = NeverMs;
        _nearbyEntities = default;
        _nearbyResult = default;
        _packSampledAtMs = NeverMs;
        _packTargetObjectId = 0;
        _packEntities = default;
        _packMetrics = default;
    }

    public ResolverResult Gcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null)
    {
        _ = motion;
        if (!TryLevel(frame, out var level))
            return ResolverResult.NoDecision;

        var target = AttackTarget(frame) ?? WarriorEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
            return countdown <= TomahawkLeadMs && target is ({ IsBoss: true } or { IsDummy: true })
                && SettingQuery.ReadBoolOrDefault(context, WarriorSettings.CountdownPull, false)
                && ReadyOnTarget(frame, Tomahawk, target, distance is <= RangedReach)
                ? IntentBuild.Gcd(Tomahawk.Key, hostile, prePull: true)
                : ResolverResult.NoDecision;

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
        var raid = WarriorPartyBurst.Read(frame, target, timeline, effectiveNowMs, inOwnBurst, gcdLeadMs);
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

        var releaseDeadline = releaseStacks * gcdMs + ProcMarginMs;
        if (releaseStacks > 0 && spender is { } urgentSpender && release?.RemainingMs <= releaseDeadline)
            return WeaponSkill(urgentSpender, hostile);
        // 混沌可能把两个消费按钮都替换掉，先留一拍解锁剩余的免费消费。
        if (releaseStacks > 0 && spender is null && chaos is { } clearChaos && release?.RemainingMs <= releaseDeadline + gcdMs)
            return WeaponSkill(clearChaos, hostile);
        if (ruinationReady && Remaining(frame, RuinationReadyStatus) <= gcdMs + ProcMarginMs)
            return IntentBuild.Gcd(Ruination.Key, hostile);
        if (rendReady && Remaining(frame, RendReadyStatus) <= gcdMs + ProcMarginMs)
            return IntentBuild.Gcd(Rend.Key, hostile);
        var chaosRemaining = Math.Max(0L, Remaining(frame, NascentChaosStatus) - gcdLeadMs);
        if (chaos is { } urgentChaos && chaosRemaining <= gcdMs + ProcMarginMs)
            return WeaponSkill(urgentChaos, hostile);
        // 先完成能建立战场风暴的连击，并在有余裕时把混沌留到团辅。
        if (tempest == 0 && !overflow && combo is { } setup && (setup == StormsEye || setup == Tempest))
            return WeaponSkill(setup, hostile);
        if (chaos is { } chaosAction && (overflow || dumpBeforeFightEnd
            || downtimeSoon && chaosRemaining <= 18_000
            || tempest > 0 && (raid.RemainingMs > ProcMarginMs || !raid.CanCarry(chaosRemaining, gcdMs + ProcMarginMs))))
            return WeaponSkill(chaosAction, hostile);
        if ((dumpBeforeFightEnd || downtimeSoon && Remaining(frame, RuinationReadyStatus) <= 18_000) && ruinationReady)
            return IntentBuild.Gcd(Ruination.Key, hostile);
        if ((dumpBeforeFightEnd || downtimeSoon && Remaining(frame, RendReadyStatus) <= 18_000) && rendReady)
            return IntentBuild.Gcd(Rend.Key, hostile);
        // 解放期间先打完免费消费以提前解锁 700 威力蛮荒怒震并加速战嚎回转。
        if (releaseStacks > 0 && spender is { } releaseSpend)
            return WeaponSkill(releaseSpend, hostile);
        if (raid.RemainingMs > ProcMarginMs && ruinationReady)
            return IntentBuild.Gcd(Ruination.Key, hostile);
        if (raid.RemainingMs > ProcMarginMs && rendReady && !holdNonExpiringRend)
            return IntentBuild.Gcd(Rend.Key, hostile);
        var infuriateAtMax = beast is > BeastCap - BeastCost && !HasStatus(frame, NascentChaosStatus)
            && FrameQuery.Action(frame, Infuriate.Key) is { CurrentCharges: { } infCharges, MaximumCharges: > 1 and { } infMax }
            && infCharges >= infMax;
        // 狂暴的每一层都会被普通战技消耗；解放解锁前优先把已有兽魂打进狂暴。
        if (spender is { } spend && (HasStatus(frame, BerserkStatus) || overflow || roomBeforeRelease || dumpBeforeFightEnd
            || tempest > 0 && (raid.RemainingMs > ProcMarginMs || infuriateAtMax || infuriateNeedsRoom && !expectedSoon)))
            return WeaponSkill(spend, hostile);
        if (ruinationReady && !raid.CanCarry(Remaining(frame, RuinationReadyStatus), gcdMs + ProcMarginMs))
            return IntentBuild.Gcd(Ruination.Key, hostile);
        if (rendReady && !holdNonExpiringRend && !raid.CanCarry(Remaining(frame, RendReadyStatus), gcdMs + ProcMarginMs))
            return IntentBuild.Gcd(Rend.Key, hostile);
        if (combo is { } comboAction)
            return WeaponSkill(comboAction, hostile);

        return ReadyOnTarget(frame, Tomahawk, target, distance is <= RangedReach)
            ? IntentBuild.Gcd(Tomahawk.Key, hostile) : ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (WarriorDefense.Personal(frame) is { } defense)
            return defense;
        if (WarriorDefense.AllyEmergency(frame, level) is { } allyDefense)
            return allyDefense;
        var isSettled = motion?.IsSettled(frame, 1_000) ?? (frame.Player.IsMoving != true);
        if (WarriorDefense.TrashMitigation(frame, isSettled) is { } trash)
            return trash;
        if (SettingQuery.ReadBoolOrDefault(context, WarriorSettings.AutoInterrupt, true)
            && InterruptQuery.TryInterrupt(frame, Interject, MeleeRange) is { } interrupt)
            return interrupt;
        if (WarriorEnmity.Ogcd(frame, context) is { Outcome: ResolverOutcome.Execute } enmity)
            return enmity;

        var target = AttackTarget(frame) ?? WarriorEnmity.OwnedTarget(frame, context);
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
        var raid = WarriorPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);
        var beast = frame.JobGauge?.Warrior?.Beast;
        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, WarriorSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();
        if (hits > 0 && HasStatus(frame, WrathReadyStatus) && Ready(frame, Wrath)
            && (!expectedSoon || Remaining(frame, WrathReadyStatus) <= gcdMs || Ready(frame, Burst)
                || downtimeSoon && Remaining(frame, WrathReadyStatus) <= 18_000))
            return SelfOgcd(Wrath);

        if (!frame.BurstDisabled && !holdBurstForDyingTrash && hasUptime && (!canApplyTempest || tempest)
            && !releasing && !HasStatus(frame, BerserkStatus) && !HasStatus(frame, WrathReadyStatus)
            && Ready(frame, Burst) && !NeedsRoomBeforeRelease(frame, level, beast, gcdMs))
            return SelfOgcd(Burst);

        if (!frame.BurstDisabled && melee && releasing && target is ({ IsBoss: true } or { IsDummy: true })
            && WarriorPartyBurst.Phase(frame) is <= 22_000
            && SettingQuery.ReadBoolOrDefault(context, WarriorSettings.Potion, false)
            && FrameQuery.ActionReady(frame, Potion.Key))
            return IntentBuild.Potion(Potion.Key);

        // 第一层战嚎可于飞斧之后开始回转，原初混沌留到战场风暴建立。
        var infuriate = FrameQuery.Action(frame, Infuriate.Key);
        var capSoon = NearChargeCap(infuriate, InfuriateCapHorizon(level, gcdMs));
        if ((hasUptime || distance is <= RangedReach) && beast is <= BeastCap - BeastCost
            && !HasStatus(frame, NascentChaosStatus) && Ready(frame, Infuriate)
            && (capSoon || (!holdBurstForDyingTrash && hasUptime && tempest && (HasStatus(frame, BerserkStatus)
                || raid.RemainingMs > gcdMs || dumpBeforeFightEnd))))
            return SelfOgcd(Infuriate);

        if (hasUptime && (!canApplyTempest || tempest) && (dumpBeforeFightEnd || !(raid.ExpectedInMs <= gcdMs)))
        {
            if (hits * WarriorActionTable.OrogenyPotency > WarriorActionTable.UpheavalPotency(level)
                && Ready(frame, Orogeny))
                return SelfOgcd(Orogeny);
            if (ReadyOnTarget(frame, Upheaval, target, withinMeleeRange))
                return IntentBuild.Ogcd(Upheaval.Key, target: hostile);
            if (!melee && hits > 0 && Ready(frame, Orogeny))
                return SelfOgcd(Orogeny);
        }

        // 团辅中或终战前倾泻猛攻，停手前防充能停转，平时给下一轮团辅蓄层。
        var holdOnslaughtMoving = frame.Player.IsMoving == true
            && SettingQuery.ReadBoolOrDefault(context, WarriorSettings.HoldOnslaughtWhileMoving, true);
        var onslaught = FrameQuery.Action(frame, Onslaught.Key);
        if (melee && tempest && !holdOnslaughtMoving && ReadyOnTarget(frame, Onslaught, target, withinMeleeRange)
            && (holdBurstForDyingTrash
                ? NearChargeCap(onslaught, 2 * gcdMs)
                : (raid.RemainingMs > ProcMarginMs || dumpBeforeFightEnd
                    || downtimeSoon && NearChargeCap(onslaught, 15_000)
                    || !expectedSoon && NearChargeCap(onslaught, 2 * gcdMs))))
            return IntentBuild.Ogcd(Onslaught.Key, target: hostile);

        return ResolverResult.NoDecision;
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

    private static long InfuriateCapHorizon(byte level, long gcdMs) =>
        gcdMs + (level >= InfuriateMasteryLevel ? InfuriateReductionMs : 0);

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.Warrior, 1, 100, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

    // 无敌对标志的当前目标必须由游戏逐技能确认；超出常规射程时仍查原生射程和视线。
    private static bool ReadyOnTarget(ICombatFrame frame, in ActionCatalogEntry action, EntitySnapshot? target, bool withinRange) =>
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

    private static EntitySnapshot? AttackTarget(ICombatFrame frame) =>
        TargetQuery.TryAttackTarget(frame, out var target, out _) ? target : null;

    private (int Hits, bool PreferAreaSpenders) GetNearbyTargets(ICombatFrame frame)
    {
        if (_nearbySampledAtMs == frame.Header.SampledAtMs
            && _nearbyRuntimeSessionId == frame.Header.RuntimeSessionId
            && _nearbySamplerGeneration == frame.Header.SamplerGeneration
            && _nearbyAoeDisabled == frame.AoeDisabled
            && _nearbyPlayerPosition == frame.Player.PositionYalms
            && _nearbyInCombat == frame.Encounter.InCombat
            && _nearbyInBossBattle == frame.Encounter.InBossBattle
            && _nearbyDutyState == frame.Encounter.DutyState
            && _nearbyEntities.Equals(frame.Entities))
        {
            return _nearbyResult;
        }

        _nearbyResult = NearbyTargets(frame);
        _nearbySampledAtMs = frame.Header.SampledAtMs;
        _nearbyRuntimeSessionId = frame.Header.RuntimeSessionId;
        _nearbySamplerGeneration = frame.Header.SamplerGeneration;
        _nearbyAoeDisabled = frame.AoeDisabled;
        _nearbyPlayerPosition = frame.Player.PositionYalms;
        _nearbyInCombat = frame.Encounter.InCombat;
        _nearbyInBossBattle = frame.Encounter.InBossBattle;
        _nearbyDutyState = frame.Encounter.DutyState;
        _nearbyEntities = frame.Entities;
        return _nearbyResult;
    }

    private DungeonPackMetrics GetPackMetrics(ICombatFrame frame, EntitySnapshot? target)
    {
        if (target is not { } targetEntity)
            return default;

        if (_packSampledAtMs == frame.Header.SampledAtMs
            && _packRuntimeSessionId == frame.Header.RuntimeSessionId
            && _packSamplerGeneration == frame.Header.SamplerGeneration
            && _packTargetObjectId == targetEntity.ObjectId
            && _packTargetCurrentHp == targetEntity.CurrentHp
            && _packTargetMaxHp == targetEntity.MaxHp
            && _packTargetIsBoss == targetEntity.IsBoss
            && _packTargetIsDummy == targetEntity.IsDummy
            && _packIsDungeon == frame.Encounter.IsDungeon
            && _packInBossBattle == frame.Encounter.InBossBattle
            && _packEntities.Equals(frame.Entities))
        {
            return _packMetrics;
        }

        _packMetrics = DungeonTrashQuery.Measure(frame, in targetEntity);
        _packSampledAtMs = frame.Header.SampledAtMs;
        _packRuntimeSessionId = frame.Header.RuntimeSessionId;
        _packSamplerGeneration = frame.Header.SamplerGeneration;
        _packTargetObjectId = targetEntity.ObjectId;
        _packTargetCurrentHp = targetEntity.CurrentHp;
        _packTargetMaxHp = targetEntity.MaxHp;
        _packTargetIsBoss = targetEntity.IsBoss;
        _packTargetIsDummy = targetEntity.IsDummy;
        _packIsDungeon = frame.Encounter.IsDungeon;
        _packInBossBattle = frame.Encounter.InBossBattle;
        _packEntities = frame.Entities;
        return _packMetrics;
    }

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
