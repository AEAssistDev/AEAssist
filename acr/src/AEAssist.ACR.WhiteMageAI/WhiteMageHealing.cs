using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.WhiteMageAI.WhiteMagePolicy;
using static AEAssist4.Jobs.WhiteMage.WhiteMageActions;
using static AEAssist4.Jobs.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>由血线、在途持续治疗、时间轴前瞻与覆盖决定治疗优先级，团伤减伤走宿主的伤害机制回调。</summary>
internal static class WhiteMageHealing
{
    private const int CriticalHp = 25;
    private const int EmergencyGcdHp = 35;
    private const int CriticalGroupHp = 45;
    private const int SingleGcdHp = 55;
    private const int GroupGcdHp = 65;
    private const int GroupAbilityHp = 80;
    private const int GroupSize = 3;
    private const long BellExpiringMs = 2_500;

    public static ResolverResult? Gcd(
        ICombatFrame frame,
        in WhiteMageParty party,
        WhiteMageGauge? gauge,
        bool emergencyOnly,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0)
    {
        var lowest = party.Lowest;
        var hasLily = gauge is { Lily: > 0 };
        var bloodFull = gauge is { BloodLily: >= LilyCap };

        if (lowest is { Hp: <= EmergencyGcdHp } emergency)
            return Single(frame, emergency, hasLily);
        if (emergencyOnly)
            return null;

        var self = frame.Player.ObjectId;
        var hasActiveHot = HasStatus(frame, self, AsylumStatus)
            || HasStatus(frame, self, MedicaIIStatus)
            || HasStatus(frame, self, MedicaIIIStatus)
            || HasStatus(frame, self, BellStatus);
        var heavyGroupHurt = party.HurtNearPlayer(GroupHealRadius, CriticalGroupHp) >= GroupSize || lowest is { Hp: <= SingleGcdHp };

        if (party.HurtNearPlayer(GroupHealRadius, GroupGcdHp) >= GroupSize)
        {
            if (hasLily && !bloodFull && CanCast(frame, Rapture))
                return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
            if (CanCast(frame, MedicaII) && !HasStatus(frame, self, MedicaIIStatus, 2500)
                && !HasStatus(frame, self, MedicaIIIStatus, 2500))
                return IntentBuild.Gcd(MedicaII.Key, ActionTarget.Self);
        }

        if (heavyGroupHurt || !hasActiveHot)
        {
            if (CanCast(frame, CureIII) && party.BestCenter(CureIIIRadius, GroupGcdHp, GroupSize) is { } cluster)
                return IntentBuild.Gcd(CureIII.Key, cluster.Target(frame));
            if (party.HurtNearPlayer(GroupHealRadius, GroupGcdHp) >= GroupSize)
            {
                if (hasLily && CanCast(frame, Rapture))
                    return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
                if (CanCast(frame, Medica))
                    return IntentBuild.Gcd(Medica.Key, ActionTarget.Self);
            }
        }

        if (lowest is { Hp: <= SingleGcdHp } single)
            return Single(frame, single, hasLily && !bloodFull) ?? Single(frame, single, hasLily);

        return null;
    }

    public static ResolverResult? Ogcd(
        ICombatFrame frame,
        in WhiteMageParty party,
        bool heal,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0)
    {
        var mitigate = frame.AutoMitigationEnabled;
        if (!heal && !mitigate)
            return null;

        var self = frame.Player.ObjectId;
        var incomingParty = HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 6_000, out var partyImpactMs, out var partyKind, out var partySeverity);

        if (heal)
        {
            if (party.Lowest is { Hp: <= CriticalHp } critical && Ready(frame, Benediction))
                return IntentBuild.Ogcd(Benediction.Key, target: critical.Target(frame));
            if (party.Lowest is { Hp: <= SingleGcdHp } injured && Ready(frame, Tetra))
                return IntentBuild.Ogcd(Tetra.Key, target: injured.Target(frame));
        }

        var hurt = party.HurtNearPlayer(AssizeRadius, GroupAbilityHp);
        if (heal && hurt >= GroupSize && Ready(frame, Assize))
            return IntentBuild.Ogcd(Assize.Key, target: ActionTarget.Self);
        if (mitigate && hurt >= GroupSize && HasStatus(frame, self, DivineGraceStatus) && Ready(frame, Caress))
            return IntentBuild.Ogcd(Caress.Key, target: ActionTarget.Self);

        if (heal)
        {
            // 多段/流血伤害即将命中前预放礼仪之铃；临近到期且仍需抬血时手动引爆剩余层数。
            if (incomingParty
                && (partyKind is TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed || partySeverity >= TimelineEventSeverity.High)
                && partyImpactMs <= 5_000
                && CanPlaceBell(frame))
            {
                var bellTarget = party.BestCenter(BellRadius, 100, 1)?.Position ?? frame.Player.PositionYalms;
                if (bellTarget is { } bellPos && Geometry.IsFinite(bellPos))
                    return IntentBuild.Ogcd(Bell.Key, target: ActionTarget.ForLocation(bellPos));
            }

            if (TryDetonateBell(frame, party, incomingParty, partyImpactMs) is { } detonateBell)
                return detonateBell;

            var heavyHurt = party.HurtNearPlayer(GroupHealRadius, GroupGcdHp);
            var hasActiveHot = HasStatus(frame, self, AsylumStatus)
                || HasStatus(frame, self, MedicaIIStatus)
                || HasStatus(frame, self, MedicaIIIStatus)
                || HasStatus(frame, self, BellStatus);

            if (hurt >= GroupSize && (heavyHurt >= GroupSize || !hasActiveHot)
                && Ready(frame, Asylum) && party.BestCenter(AsylumRadius, GroupAbilityHp, GroupSize) is { Position: { } asylum }
                && Geometry.IsFinite(asylum) && !HasStatus(frame, self, AsylumStatus))
            {
                return IntentBuild.Ogcd(Asylum.Key, target: ActionTarget.ForLocation(asylum));
            }

            if (CanPlaceBell(frame)
                && party.BestCenter(BellRadius, EmergencyGcdHp, GroupSize) is { Position: { } bell } && Geometry.IsFinite(bell))
            {
                return IntentBuild.Ogcd(Bell.Key, target: ActionTarget.ForLocation(bell));
            }
        }

        // 死刑前瞻单保：读条或时间轴死刑在 4.5s 内落地时预挂神祝祷/神赐之息。
        if (mitigate
            && HealerThreatQuery.TryFindIncomingTankBuster(frame, timeline, timelineNowMs, 4_500, HealRange, out var tbTankId, out _, out _))
        {
            var tbTarget = tbTankId == self ? ActionTarget.Self : ActionTarget.ForObjectId(tbTankId);
            if (Ready(frame, Aquaveil) && !HasStatus(frame, tbTankId, AquaveilStatus))
                return IntentBuild.Ogcd(Aquaveil.Key, target: tbTarget);
            if (Ready(frame, Benison) && !HasStatus(frame, tbTankId, BenisonStatus))
                return IntentBuild.Ogcd(Benison.Key, target: tbTarget);
        }

        if (mitigate && party.Lowest is { Role: JobRole.Tank, Hp: <= SingleGcdHp } tank)
        {
            if (Ready(frame, Aquaveil) && !HasStatus(frame, tank.Id, AquaveilStatus))
                return IntentBuild.Ogcd(Aquaveil.Key, target: tank.Target(frame));
            if (Ready(frame, Benison) && !HasStatus(frame, tank.Id, BenisonStatus))
                return IntentBuild.Ogcd(Benison.Key, target: tank.Target(frame));
        }
        return null;
    }

    public static MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out _))
            return null;
        var impact = request.ImpactAtMs - frame.Header.SampledAtMs;
        var self = frame.Player.ObjectId;
        if (impact <= 0)
            return null;

        // 连续分摊/多段机制前预放礼仪之铃。已有团减时，铃仍可在白魔连续受伤时提供恢复。
        if ((request.MarkerKind == DamageMarkerKind.MultiHitStack || request.IsMultiHit)
            && context.ReadBool(WhiteMageSettings.Heal)
            && CanPlaceBell(frame) && BellCenter(frame, request.MarkerTargetObjectId) is { } center)
            return new(Bell.Key, ActionTarget.ForLocation(center));

        if (HasStatus(frame, self, ConfessionStatus, impact)
            || HasStatus(frame, self, TemperanceStatus, impact) || HasStatus(frame, self, TemperancePartyStatus, impact))
            return null;

        // 全大赦 60s（-10%/10s），节制 120s（-10%/20s）；低威胁或近落点优先用短 CD 全大赦，留节制给重伤害或长窗。
        if (impact < 10_000 && Ready(frame, Plenary))
            return new(Plenary.Key, ActionTarget.Self);
        if (request.Severity != TimelineEventSeverity.Low && impact < 20_000 && Ready(frame, Temperance))
            return new(Temperance.Key, ActionTarget.Self);
        return null;
    }

    private static ResolverResult? TryDetonateBell(ICombatFrame frame, in WhiteMageParty party, bool incomingParty, long partyImpactMs)
    {
        var self = frame.Player.ObjectId;
        var bellRemaining = FrameQuery.OwnedStatusRemaining(frame, self, BellStatus);
        if (bellRemaining is null or > BellExpiringMs)
            return null;

        if (incomingParty && partyImpactMs <= bellRemaining.Value)
            return null;

        if (party.HurtNearPlayer(BellRadius, GroupAbilityHp) < GroupSize && party.Lowest is not { Hp: <= SingleGcdHp })
            return null;

        if (ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, Bell.Key), Bell, frame.AoeDisabled, out var resolved)
            && resolved != Bell.CanonicalId)
        {
            return IntentBuild.Ogcd(Bell.Key, target: ActionTarget.Self);
        }

        return null;
    }

    private static bool CanPlaceBell(ICombatFrame frame) => Ready(frame, Bell) && !HasStatus(frame, frame.Player.ObjectId, BellStatus)
        && FrameQuery.Action(frame, Bell.Key)?.ResolvedId == Bell.CanonicalId;

    private static Vector3? BellCenter(ICombatFrame frame, ulong markedTarget)
    {
        foreach (ref readonly var member in frame.Party.Span)
            if (member.ObjectId == markedTarget && WhiteMageParty.InReach(frame, member)
                && member.PositionYalms is { } markedPosition && Geometry.IsFinite(markedPosition))
                return markedPosition;
        return frame.Player.PositionYalms is { } self && Geometry.IsFinite(self) ? self : null;
    }

    private static ResolverResult? Single(ICombatFrame frame, WhiteMageParty.Ally ally, bool useLily)
    {
        var target = ally.Target(frame);
        if (useLily && CanCast(frame, Solace))
            return IntentBuild.Gcd(Solace.Key, target);
        if (CanCast(frame, CureII))
            return IntentBuild.Gcd(CureII.Key, target);
        if (CanCast(frame, Cure))
            return IntentBuild.Gcd(Cure.Key, target);
        if (CanCast(frame, Regen) && !HasStatus(frame, ally.Id, RegenStatus, 2500))
            return IntentBuild.Gcd(Regen.Key, target);
        return null;
    }
}
