using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.ScholarAI.ScholarPolicy;
using static AEAssist4.Jobs.Scholar.ScholarActions;
using static AEAssist4.Jobs.Scholar.ScholarJobFacts;

namespace AEAssist.ACR.ScholarAI;

/// <summary>学者分层治疗（oGCD 妖精/以太超流 + 在途 HoT 阻尼 + 死刑前瞻 + GCD 盾奶）与团伤减伤回调。</summary>
internal static class ScholarHealing
{
    private const int EmergencyGcdHp = 35;
    private const int CriticalGroupHp = 45;
    private const int LustrateEmergencyHp = 45;
    private const int SingleGcdHp = 55;
    private const int TankSustainHp = 65;
    private const int GroupGcdHp = 68;
    private const int GroupAbilityHp = 82;
    private const int GroupSize = 3;

    public static ResolverResult? Gcd(
        ICombatFrame frame,
        in ScholarParty party,
        ScholarGauge? gauge,
        bool emergencyOnly,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0)
    {
        if (FindWalkingDead(frame) is { } walkingDead)
            return Single(frame, walkingDead);

        var lowest = FindLowestHealable(frame);
        if (lowest is { Hp: <= EmergencyGcdHp } emergency)
            return Single(frame, emergency);
        if (emergencyOnly)
            return null;

        var self = frame.Player.ObjectId;
        var incomingParty = HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 4_500, out var partyImpactMs, out var partyKind, out var partySeverity);
        if (incomingParty
            && (partyKind is TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed || partySeverity >= TimelineEventSeverity.High)
            && CanCast(frame, Succor)
            && !HealerStatusQuery.HasShieldBarrier(frame, self, Math.Max(2_500, partyImpactMs)))
        {
            return IntentBuild.Gcd(Succor.Key, ActionTarget.Self);
        }

        var hurt = party.HurtNearPlayer(GroupHealRadius, GroupGcdHp);
        var heavyGroupHurt = party.HurtNearPlayer(GroupHealRadius, CriticalGroupHp) >= GroupSize || lowest is { Hp: <= SingleGcdHp };
        var hasActiveHot = HasStatus(frame, self, WhisperingDawnStatus)
            || HasSacredSoil(frame, self)
            || HasStatus(frame, self, SeraphismStatus);

        if (hurt >= GroupSize && (heavyGroupHurt || !hasActiveHot) && CanCast(frame, Succor)
            && (!HealerStatusQuery.HasShieldBarrier(frame, self, 2_500)
                || HasStatus(frame, self, EmergencyTacticsStatus)))
        {
            return IntentBuild.Gcd(Succor.Key, ActionTarget.Self);
        }

        if (lowest is { Hp: <= SingleGcdHp } single)
            return Single(frame, single);

        return null;
    }

    public static ResolverResult? Ogcd(
        ICombatFrame frame,
        in ScholarParty party,
        ScholarGauge? gauge,
        bool heal,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0,
        MotionStateTracker? motion = null)
    {
        var mitigate = frame.AutoMitigationEnabled;
        if (!heal && !mitigate)
            return null;

        var self = frame.Player.ObjectId;
        var seraphActive = gauge is { SeraphRemainingMs: > 0 };
        var incomingParty = HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 6_000, out var partyImpactMs, out _, out var partySeverity);

        if (heal && FindWalkingDead(frame) is { } walkingDead)
        {
            var wdTarget = walkingDead.Target(frame);
            if (!HasStatus(frame, walkingDead.Id, ExcogitationStatus))
            {
                if (Ready(frame, Excogitation))
                    return IntentBuild.Ogcd(Excogitation.Key, target: wdTarget);
                if (CanPairRecitation(frame, self, Excogitation))
                    return IntentBuild.Ogcd(Recitation.Key, target: ActionTarget.Self);
            }
            if (Ready(frame, Lustrate))
                return IntentBuild.Ogcd(Lustrate.Key, target: wdTarget);
            if (mitigate && Ready(frame, Protraction) && !HasStatus(frame, walkingDead.Id, ProtractionStatus))
                return IntentBuild.Ogcd(Protraction.Key, target: wdTarget);
            if (!seraphActive && gauge is { FairyGauge: >= 20 } && Ready(frame, Aetherpact)
                && !HasStatus(frame, walkingDead.Id, FeyUnionTargetStatus))
                return IntentBuild.Ogcd(Aetherpact.Key, target: wdTarget);
        }

        var lowest = FindLowestHealable(frame);
        if (heal && lowest is { Hp: <= EmergencyGcdHp } emergency)
        {
            if (!HasStatus(frame, emergency.Id, ExcogitationStatus))
            {
                if (Ready(frame, Excogitation))
                    return IntentBuild.Ogcd(Excogitation.Key, target: emergency.Target(frame));
                if (CanPairRecitation(frame, self, Excogitation))
                    return IntentBuild.Ogcd(Recitation.Key, target: ActionTarget.Self);
            }
            if (Ready(frame, Lustrate))
                return IntentBuild.Ogcd(Lustrate.Key, target: emergency.Target(frame));
        }

        // 高压团伤前瞻：即将命中前预下野战治疗阵（-10% 减伤 + HoT；四人本小怪需停稳）。
        if (mitigate && incomingParty && partyImpactMs <= 5_000 && partySeverity >= TimelineEventSeverity.Medium
            && Ready(frame, SacredSoil)
            && !HasSacredSoil(frame, self)
            && IsSoilSettled(frame, motion))
        {
            var soilTarget = party.BestCenter(SacredSoilRadius, 100, 1)?.Position ?? frame.Player.PositionYalms;
            if (soilTarget is { } soilPos && Geometry.IsFinite(soilPos))
                return IntentBuild.Ogcd(SacredSoil.Key, target: ActionTarget.ForLocation(soilPos));
        }

        var hurt = party.HurtNearPlayer(FairyHealRadius, GroupAbilityHp);
        var heavyGroupHurt = party.HurtNearPlayer(GroupHealRadius, GroupGcdHp);
        var hasActiveHot = HasStatus(frame, self, WhisperingDawnStatus)
            || HasSacredSoil(frame, self)
            || HasStatus(frame, self, SeraphismStatus);

        if (heal && hurt >= GroupSize)
        {
            if (Ready(frame, WhisperingDawn) && !HasStatus(frame, self, WhisperingDawnStatus))
                return IntentBuild.Ogcd(WhisperingDawn.Key, target: ActionTarget.Self);
            if (heavyGroupHurt >= GroupSize || !hasActiveHot)
            {
                if (seraphActive && Ready(frame, Consolation) && !HasStatus(frame, self, SeraphicVeilStatus))
                    return IntentBuild.Ogcd(Consolation.Key, target: ActionTarget.Self);
                if (Ready(frame, FeyBlessing))
                    return IntentBuild.Ogcd(FeyBlessing.Key, target: ActionTarget.Self);
            }

            if (heavyGroupHurt >= GroupSize)
            {
                if (CanPairRecitation(frame, self, Indomitability))
                    return IntentBuild.Ogcd(Recitation.Key, target: ActionTarget.Self);
                if (Ready(frame, Indomitability))
                    return IntentBuild.Ogcd(Indomitability.Key, target: ActionTarget.Self);
            }
        }

        if (mitigate && (heavyGroupHurt >= GroupSize || (hurt >= GroupSize && !hasActiveHot))
            && Ready(frame, SacredSoil)
            && !HasSacredSoil(frame, self)
            && IsSoilSettled(frame, motion)
            && party.BestCenter(SacredSoilRadius, GroupAbilityHp, GroupSize) is { Position: { } groupSoilPos }
            && Geometry.IsFinite(groupSoilPos))
        {
            return IntentBuild.Ogcd(SacredSoil.Key, target: ActionTarget.ForLocation(groupSoilPos));
        }

        // 死刑前瞻单保：读条或时间轴死刑在 5s 内落地时预挂深谋远虑/生命回生法（行尸走肉期间不抢奶）。
        if ((heal || mitigate)
            && HealerThreatQuery.TryFindIncomingTankBuster(frame, timeline, timelineNowMs, 5_000, HealRange, out var tbTankId, out _, out _)
            && !HealerStatusQuery.HasLivingDead(frame, tbTankId))
        {
            var tbTarget = tbTankId == self ? ActionTarget.Self : ActionTarget.ForObjectId(tbTankId);
            if (heal && !HasStatus(frame, tbTankId, ExcogitationStatus))
            {
                if (Ready(frame, Excogitation))
                    return IntentBuild.Ogcd(Excogitation.Key, target: tbTarget);
                if (CanPairRecitation(frame, self, Excogitation))
                    return IntentBuild.Ogcd(Recitation.Key, target: ActionTarget.Self);
            }
            if (mitigate && Ready(frame, Protraction) && !HasStatus(frame, tbTankId, ProtractionStatus))
                return IntentBuild.Ogcd(Protraction.Key, target: tbTarget);
        }

        if (FindLowestHealableTank(frame) is { Hp: <= TankSustainHp } tank)
        {
            if (heal && !HasStatus(frame, tank.Id, ExcogitationStatus))
            {
                if (Ready(frame, Excogitation))
                    return IntentBuild.Ogcd(Excogitation.Key, target: tank.Target(frame));
                if (CanPairRecitation(frame, self, Excogitation))
                    return IntentBuild.Ogcd(Recitation.Key, target: ActionTarget.Self);
            }
            if (mitigate && tank.Hp <= SingleGcdHp && Ready(frame, Protraction) && !HasStatus(frame, tank.Id, ProtractionStatus))
                return IntentBuild.Ogcd(Protraction.Key, target: tank.Target(frame));
            if (heal && !seraphActive && gauge is { FairyGauge: >= 20 } && Ready(frame, Aetherpact)
                && !HasStatus(frame, tank.Id, FeyUnionTargetStatus))
                return IntentBuild.Ogcd(Aetherpact.Key, target: tank.Target(frame));
        }

        if (heal && lowest is { Hp: <= LustrateEmergencyHp } injured && Ready(frame, Lustrate))
            return IntentBuild.Ogcd(Lustrate.Key, target: injured.Target(frame));

        return null;
    }

    public static MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out _))
            return null;

        var impact = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (impact <= 0)
            return null;

        var self = frame.Player.ObjectId;
        var gauge = frame.JobGauge?.Scholar;
        var seraphActive = gauge is { SeraphRemainingMs: > 0 };
        var isMultiHit = request.IsMultiHit || request.MarkerKind == DamageMarkerKind.MultiHitStack;
        var allowFeyIllum = request.DamageType != TimelineDamageType.Physical;
        var holdBurstForDyingTrash = SettingQuery.ReadBoolOrDefault(context, ScholarSettings.DungeonSaveBurst, true)
            && TargetQuery.TryAttackTarget(frame, out var trashTarget, out _)
            && DungeonTrashQuery.Measure(frame, in trashTarget).IsDyingPack();

        if (isMultiHit)
        {
            if (!holdBurstForDyingTrash && impact < 18_000 && !seraphActive && Ready(frame, SummonSeraph))
                return PrepareSeraph(frame, impact);
            if (impact < 15_000 && seraphActive && Ready(frame, Consolation) && !HasStatus(frame, self, SeraphicVeilStatus, impact))
                return new(Consolation.Key, ActionTarget.Self);
            if (impact < 14_000 && Ready(frame, SacredSoil) && !HasSacredSoil(frame, self, impact)
                && MitigationCenter(frame, request.MarkerTargetObjectId) is { } multiSoilPos)
                return new(SacredSoil.Key, ActionTarget.ForLocation(multiSoilPos));
            if (impact < 18_000 && Ready(frame, Expedient) && !HasStatus(frame, self, DesperateMeasuresStatus, impact))
                return new(Expedient.Key, ActionTarget.Self);
            if (allowFeyIllum && impact < 18_000 && Ready(frame, FeyIllumination) && !HasStatus(frame, self, FeyIlluminationStatus, impact))
                return new(FeyIllumination.Key, ActionTarget.Self);
            if (!holdBurstForDyingTrash && impact < 18_000 && Ready(frame, Seraphism) && !HasStatus(frame, self, SeraphismStatus, impact))
                return new(Seraphism.Key, ActionTarget.Self);
        }

        if (HasSacredSoil(frame, self, impact)
            || HasStatus(frame, self, DesperateMeasuresStatus, impact)
            || HasStatus(frame, self, FeyIlluminationStatus, impact)
            || HasStatus(frame, self, SeraphicIlluminationStatus, impact))
        {
            return null;
        }

        if (impact < 14_000 && Ready(frame, SacredSoil) && MitigationCenter(frame, request.MarkerTargetObjectId) is { } soilPos)
            return new(SacredSoil.Key, ActionTarget.ForLocation(soilPos));
        if (request.Severity != TimelineEventSeverity.Low && allowFeyIllum && impact < 18_000 && Ready(frame, FeyIllumination))
            return new(FeyIllumination.Key, ActionTarget.Self);
        if (request.Severity != TimelineEventSeverity.Low && impact < 18_000 && Ready(frame, Expedient))
            return new(Expedient.Key, ActionTarget.Self);
        if (!holdBurstForDyingTrash && impact < 18_000 && !seraphActive && Ready(frame, SummonSeraph))
            return PrepareSeraph(frame, impact);
        if (impact < 15_000 && seraphActive && Ready(frame, Consolation) && !HasStatus(frame, self, SeraphicVeilStatus, impact))
            return new(Consolation.Key, ActionTarget.Self);

        return null;
    }

    private static MitigationAction PrepareSeraph(ICombatFrame frame, long impact) =>
        new(SummonSeraph.Key, ActionTarget.Self)
        {
            IsPreparation = MitigationTiming.CanFollowUp(frame.ExecutionWindow, impact)
        };

    private static Vector3? MitigationCenter(ICombatFrame frame, ulong markedTarget)
    {
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId == markedTarget && ScholarParty.InReach(frame, member)
                && member.PositionYalms is { } markedPosition && Geometry.IsFinite(markedPosition))
            {
                return markedPosition;
            }
        }

        return frame.Player.PositionYalms is { } self && Geometry.IsFinite(self) ? self : null;
    }

    private static ResolverResult? Single(ICombatFrame frame, ScholarParty.Ally ally)
    {
        var self = frame.Player.ObjectId;
        var target = ally.Target(frame);
        var allowOverrideShield = HasStatus(frame, self, EmergencyTacticsStatus);
        if (CanCast(frame, Adloquium) && (allowOverrideShield || !HealerStatusQuery.HasShieldBarrier(frame, ally.Id, 2_500)))
            return IntentBuild.Gcd(Adloquium.Key, target);
        if (CanCast(frame, Physick))
            return IntentBuild.Gcd(Physick.Key, target);
        return null;
    }

    internal static bool HasAnyWalkingDead(ICombatFrame frame) => FindWalkingDead(frame) is not null;

    private static ScholarParty.Ally? FindWalkingDead(ICombatFrame frame)
    {
        ScholarParty.Ally? best = null;
        var bestRemaining = long.MaxValue;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!ScholarParty.TryRead(frame, member, out var ally)
                || !HealerStatusQuery.HasWalkingDead(frame, ally.Id, out var remainingMs))
            {
                continue;
            }

            if (best is not { } current
                || remainingMs < bestRemaining
                || (remainingMs == bestRemaining && ally.Hp < current.Hp))
            {
                best = ally;
                bestRemaining = remainingMs;
            }
        }

        return best;
    }

    private static ScholarParty.Ally? FindLowestHealable(ICombatFrame frame)
    {
        var lowest = ScholarParty.ReadSelf(frame);
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!ScholarParty.TryRead(frame, member, out var ally)
                || HealerStatusQuery.HasLivingDead(frame, ally.Id))
            {
                continue;
            }

            if (lowest is not { } previous || ally.Hp < previous.Hp)
                lowest = ally;
        }

        return lowest;
    }

    private static ScholarParty.Ally? FindLowestHealableTank(ICombatFrame frame)
    {
        ScholarParty.Ally? lowestTank = null;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (!ScholarParty.TryRead(frame, member, out var ally)
                || ally.Role != JobRole.Tank
                || HealerStatusQuery.HasLivingDead(frame, ally.Id))
            {
                continue;
            }

            if (lowestTank is not { } previous || ally.Hp < previous.Hp)
                lowestTank = ally;
        }

        return lowestTank;
    }

    private static bool IsSoilSettled(ICombatFrame frame, MotionStateTracker? motion)
    {
        if (frame.Encounter.IsDungeon != true || frame.Encounter.InBossBattle == true)
            return true;

        if (TargetQuery.TryAttackTarget(frame, out var target, out _)
            && (target.IsBoss == true || target.IsDummy == true))
        {
            return true;
        }

        return motion is not null
            ? motion.IsSettled(frame, 1_000)
            : frame.Player.IsMoving != true;
    }

    private static bool HasSacredSoil(ICombatFrame frame, ulong target, long afterMs = 0) =>
        HasStatus(frame, target, SacredSoilStatus, afterMs)
        || HasStatus(frame, target, SacredSoilAuraStatus, afterMs);

    private static bool CanPairRecitation(ICombatFrame frame, ulong self, ActionCatalogEntry followUp) =>
        Ready(frame, Recitation)
        && !HasStatus(frame, self, RecitationStatus)
        && (FrameQuery.Action(frame, followUp.Key) is
            {
                Availability: Availability.Available,
                IsUnlocked: true,
                IsOffCooldown: true
            }
            || Ready(frame, followUp));
}
