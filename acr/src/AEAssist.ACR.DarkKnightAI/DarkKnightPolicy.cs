using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.DarkKnight;
using static AEAssist4.Jobs.DarkKnight.DarkKnightActions;
using static AEAssist4.Jobs.DarkKnight.DarkKnightJobFacts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>按游戏连击、实际范围命中数、暗血、魔力与暗黑时长选择暗黑骑士动作（单帧缓存怪群与近战目标统计）。</summary>
internal sealed class DarkKnightPolicy
{
    private const long NeverMs = long.MinValue;
    private const long ProcMarginMs = 250;
    private const long UnmendLeadMs = 500;
    private const long DarksideRefreshThresholdMs = 5_000;
    private const uint MpCapReserveThreshold = 8_800;
    private const uint MpPoolReserve = 3_000;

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

        var target = AttackTarget(frame) ?? DarkKnightEnmity.OwnedTarget(frame, context);
        var distance = target is { } enemy ? FrameQuery.HitboxDistanceYalms(frame.Player, enemy) : null;
        var withinMeleeRange = distance is <= MeleeRange;
        var hostile = target is { } selected ? ActionTarget.ForObjectId(selected.ObjectId) : default;
        if (frame.ExecutionWindow.PrePullOpenMs is > 0 and { } countdown)
        {
            return countdown <= UnmendLeadMs && target is ({ IsBoss: true } or { IsDummy: true })
                && SettingQuery.ReadBoolOrDefault(context, DarkKnightSettings.CountdownPull, false)
                && ReadyOnTarget(frame, Unmend, target, distance is <= RangedReach)
                ? IntentBuild.Gcd(Unmend.Key, hostile, prePull: true)
                : ResolverResult.NoDecision;
        }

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
        var raid = DarkKnightPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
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

        if (disesteemReady && scornRemaining <= gcdMs + ProcMarginMs)
            return IntentBuild.Gcd(Disesteem.Key, hostile);

        if (deliriumNewStacks > 0
            && PickDelirium3Step(frame, gauge?.DeliriumStep ?? DarkKnightDeliriumStep.ScarletDelirium,
                target, withinMeleeRange, hits, preferAreaSpenders) is { } deliriumGcd
            && deliriumNew?.RemainingMs <= deliriumNewStacks * gcdMs + ProcMarginMs)
        {
            return WeaponSkill(deliriumGcd, hostile);
        }

        if (disesteemReady && (dumpBeforeFightEnd
            || downtimeSoon && scornRemaining <= 18_000
            || raid.RemainingMs > ProcMarginMs && raid.RemainingMs <= 2 * gcdMs + ProcMarginMs))
        {
            return IntentBuild.Gcd(Disesteem.Key, hostile);
        }

        if (deliriumNewStacks > 0
            && PickDelirium3Step(frame, gauge?.DeliriumStep ?? DarkKnightDeliriumStep.ScarletDelirium,
                target, withinMeleeRange, hits, preferAreaSpenders) is { } activeDeliriumGcd)
        {
            return WeaponSkill(activeDeliriumGcd, hostile);
        }

        if (disesteemReady && (raid.RemainingMs > ProcMarginMs
            || raid.ExpectedInMs is null
            || !raid.CanCarry(scornRemaining, gcdMs + ProcMarginMs)))
        {
            return IntentBuild.Gcd(Disesteem.Key, hostile);
        }

        if (deliriumOldStacks > 0
            && PickBloodSpender(frame, level, target, withinMeleeRange, hits, preferAreaSpenders) is { } oldDeliriumSpend)
        {
            return WeaponSkill(oldDeliriumSpend, hostile);
        }

        var pack = GetPackMetrics(frame, target);
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, DarkKnightSettings.DungeonSaveBurst, true)
            && pack.IsDyingPack();
        var roomBeforeBurst = !holdBurstForDyingTrash && NeedsBloodRoomBeforeDelirium(frame, level, blood, gcdMs);
        if (blood >= BloodCost && deliriumNewStacks == 0
            && PickBloodSpender(frame, level, target, withinMeleeRange, hits, preferAreaSpenders) is { } spender
            && (comboBloodOverflow || bloodWeaponOverflow || roomBeforeBurst || dumpBeforeFightEnd
                || (!holdBurstForDyingTrash && raid.RemainingMs > ProcMarginMs && (!expectedSoon || raid.RemainingMs > 0))))
        {
            return WeaponSkill(spender, hostile);
        }

        if (combo is { } comboAction)
            return WeaponSkill(comboAction, hostile);

        return ReadyOnTarget(frame, Unmend, target, distance is <= RangedReach)
            ? IntentBuild.Gcd(Unmend.Key, hostile)
            : ResolverResult.NoDecision;
    }

    public ResolverResult Ogcd(
        ICombatFrame frame,
        IResolverContext context,
        AcrTimelineView? timeline = null,
        MotionStateTracker? motion = null)
    {
        if (!TryLevel(frame, out var level) || frame.Encounter.InCombat != true)
            return ResolverResult.NoDecision;

        if (DarkKnightDefense.Personal(frame) is { } defense)
            return defense;
        if (DarkKnightDefense.AllyEmergency(frame, level, context) is { } allyDefense)
            return allyDefense;
        var isSettled = motion?.IsSettled(frame, 1_000) ?? (frame.Player.IsMoving != true);
        if (DarkKnightDefense.TrashMitigation(frame, isSettled) is { } trash)
            return trash;
        if (SettingQuery.ReadBoolOrDefault(context, DarkKnightSettings.AutoInterrupt, true)
            && InterruptQuery.TryInterrupt(frame, Interject, MeleeRange) is { } interrupt)
            return interrupt;
        if (DarkKnightEnmity.Ogcd(frame, context) is { Outcome: ResolverOutcome.Execute } enmity)
            return enmity;

        var target = AttackTarget(frame) ?? DarkKnightEnmity.OwnedTarget(frame, context);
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
        var raid = DarkKnightPartyBurst.Read(frame, target, timeline, timelineNowMs, inOwnBurst);
        var expectedSoon = !dumpBeforeFightEnd && raid.ExpectedSoon(gcdMs);

        var darksideAction = PickDarksideSpender(frame, level, target, withinMeleeRange, distance, hits, preferArea);
        var needInitialDarkside = darksideMs == 0 && darksideAction is not null;
        var urgentDarkside = (darksideMs <= DarksideRefreshThresholdMs || downtimeSoon && darksideMs <= 35_000)
            && darksideAction is not null;
        if (urgentDarkside)
            return DarksideIntent(darksideAction!.Value, hostile);

        if (!frame.BurstDisabled && hasUptime && !needInitialDarkside)
        {
            if (!holdBurstForDyingTrash && Ready(frame, LivingShadow) && (!expectedSoon || raid.RemainingMs > 0 || dumpBeforeFightEnd))
                return SelfOgcd(LivingShadow);

            if (melee && (inOwnBurst || raid.RemainingMs > 0) && target is ({ IsBoss: true } or { IsDummy: true })
                && DarkKnightPartyBurst.Phase(frame) is <= 22_000
                && SettingQuery.ReadBoolOrDefault(context, DarkKnightSettings.Potion, false)
                && FrameQuery.ActionReady(frame, Potion.Key))
                return IntentBuild.Potion(Potion.Key);

            if (!holdBurstForDyingTrash && Ready(frame, BloodWeapon) && !NeedsBloodRoomBeforeDelirium(frame, level, blood, gcdMs)
                && (dumpBeforeFightEnd || raid.RemainingMs > 0 || !expectedSoon))
                return SelfOgcd(BloodWeapon);
        }

        if (darksideAction is { } dsAction)
        {
            var nearMpCap = mp >= MpCapReserveThreshold
                || (mp >= 7_800 && (HasStatus(frame, BloodWeaponStatus) || HasStatus(frame, Delirium3836Status)));
            if (hasDarkArts || nearMpCap)
                return DarksideIntent(dsAction, hostile);
        }

        if (!frame.BurstDisabled && hasUptime && !needInitialDarkside)
        {
            if (darksideMs > 0 && ReadyOnTarget(frame, Shadowbringer, target, distance is <= LineLength))
            {
                var shadowbringer = FrameQuery.Action(frame, Shadowbringer.Key);
                if (holdBurstForDyingTrash
                    ? NearChargeCap(shadowbringer, 2 * gcdMs)
                    : (raid.RemainingMs > ProcMarginMs || dumpBeforeFightEnd
                        || downtimeSoon && NearChargeCap(shadowbringer, 15_000)
                        || !expectedSoon && NearChargeCap(shadowbringer, 2 * gcdMs)))
                    return IntentBuild.Ogcd(Shadowbringer.Key, target: hostile);
            }

            if (HasStatus(frame, SaltedEarthStatus) && Ready(frame, SaltAndDarkness)
                && (raid.RemainingMs > ProcMarginMs || dumpBeforeFightEnd
                    || Remaining(frame, SaltedEarthStatus) <= 4_000 || !expectedSoon))
                return SelfOgcd(SaltAndDarkness);

            if (!holdBurstForDyingTrash
                && (!pack.IsDungeonTrash || isSettled)
                && Ready(frame, SaltedEarth) && (hits > 0 || melee)
                && (dumpBeforeFightEnd || raid.RemainingMs > 0 || !expectedSoon))
                return SelfOgcd(SaltedEarth);
        }

        if (hasUptime && !needInitialDarkside && !holdBurstForDyingTrash
            && (dumpBeforeFightEnd || raid.RemainingMs > 0 || !expectedSoon))
        {
            if ((level < CarveAndSpitLevel || hits * DarkKnightActionTable.AbyssalDrainPotency > DarkKnightActionTable.CarvePotency)
                && ReadyOnTarget(frame, AbyssalDrain, target, distance is <= RangedReach))
                return IntentBuild.Ogcd(AbyssalDrain.Key, target: hostile);
            if (ReadyOnTarget(frame, CarveAndSpit, target, withinMeleeRange))
                return IntentBuild.Ogcd(CarveAndSpit.Key, target: hostile);
            if (!melee && hits > 0 && ReadyOnTarget(frame, AbyssalDrain, target, distance is <= RangedReach))
                return IntentBuild.Ogcd(AbyssalDrain.Key, target: hostile);
        }

        var burstMpFloor = ShouldReserveMpForBlackestNight(frame, level, timeline, timelineNowMs, dumpBeforeFightEnd)
            ? DarkArtsMpCost + MpPoolReserve
            : DarkArtsMpCost;
        if (darksideAction is { } burstDsAction && !holdBurstForDyingTrash && (raid.RemainingMs > ProcMarginMs || dumpBeforeFightEnd)
            && (hasDarkArts || mp >= burstMpFloor))
            return DarksideIntent(burstDsAction, hostile);

        return ResolverResult.NoDecision;
    }

    private static bool ShouldReserveMpForBlackestNight(
        ICombatFrame frame,
        byte level,
        AcrTimelineView? timeline,
        long timelineNowMs,
        bool dumpBeforeFightEnd)
    {
        if (!frame.AutoMitigationEnabled
            || level < TheBlackestNightLevel
            || dumpBeforeFightEnd
            || HasStatus(frame, TheBlackestNightStatus)
            || FrameQuery.RecentlyUsedAction(frame, TheBlackestNight.Key, 1_500))
        {
            return false;
        }

        var impactInMs = long.MaxValue;
        if (TankMitigationQuery.TryFindIncomingBossTankBuster(frame, TankMitigationQuery.DefaultBossBusterLeadMs, out var boss, out var selfBusterMs)
            && (timeline is null
                || !timeline.TryMatchCastEvent(boss.CastActionId ?? 0, out var matched)
                || matched?.Kind == TimelineEncounterEventKind.TankBuster))
        {
            impactInMs = selfBusterMs;
        }

        if (HealerThreatQuery.TryFindIncomingTankBuster(
                frame,
                timeline,
                timelineNowMs,
                TankMitigationQuery.DefaultBossBusterLeadMs,
                SupportRange,
                out _,
                out var partyOrTimelineBusterMs,
                out _)
            && partyOrTimelineBusterMs < impactInMs)
        {
            impactInMs = partyOrTimelineBusterMs;
        }

        if (impactInMs == long.MaxValue)
            return false;

        return FrameQuery.ActionReadyForExplicitTarget(frame, TheBlackestNight.Key)
            || FrameQuery.ActionReadySoon(frame, TheBlackestNight.Key, Math.Max(0L, impactInMs - 650));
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

    private static ResolverResult DarksideIntent(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Ogcd(action.Key, target: hostile);

    private static bool NeedsBloodRoomBeforeDelirium(ICombatFrame frame, byte level, byte blood, long gcdMs) =>
        !frame.BurstDisabled
        && level >= BloodspillerLevel
        && blood > BloodCap - 3 * BloodWeaponBloodGain
        && !HasStatus(frame, Delirium3836Status)
        && !HasStatus(frame, Delirium1972Status)
        && !HasStatus(frame, BloodWeaponStatus)
        && FrameQuery.ActionReadySoon(frame, BloodWeapon.Key, gcdMs);

    private static bool NearChargeCap(ActionStateSnapshot? action, long horizon) =>
        action is { CurrentCharges: { } charges, MaximumCharges: > 1 and { } max }
        && (charges >= max || charges == max - 1 && action.Value.NextChargeRemainingMs is > 0 and { } next && next <= horizon);

    private static long GcdDuration(ICombatFrame frame) =>
        frame.ExecutionWindow.GcdDurationMs is > 0 and { } ms ? ms : 2500;

    private static ResolverResult WeaponSkill(in ActionCatalogEntry action, ActionTarget hostile) =>
        IntentBuild.Gcd(action.Key, action.TargetCompatibility == ActionTargetCompatibility.Self ? ActionTarget.Self : hostile);

    internal static bool TryLevel(ICombatFrame frame, out byte level) =>
        RoutineGuard.TryActiveLevel(frame, JobId.DarkKnight, MinLevel, MaxLevel, out level);

    internal static bool Ready(ICombatFrame frame, in ActionCatalogEntry action) =>
        ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, action.Key), action, frame.AoeDisabled, out var id)
        && Accepts(action, id);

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

        return (hits, includesBoss && hits >= 3);
    }
}
