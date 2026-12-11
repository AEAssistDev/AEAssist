using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.AstrologianAI.AstrologianPolicy;
using static AEAssist4.JobPack.Astrologian.AstrologianActions;
using static AEAssist4.JobPack.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>按血线、位置覆盖与减伤请求裁决占星术士治疗与减伤（零堆分配）。</summary>
internal static class AstrologianHealing
{
    private const int CriticalHp = 35;
    private const int EmergencyGcdHp = 35;
    private const int SingleGcdHp = 55;
    private const int GroupGcdHp = 65;
    private const int GroupAbilityHp = 80;
    private const int TankSupportHp = 85;
    private const int GroupSize = 3;

    public static ResolverResult? Gcd(ICombatFrame frame, in AstrologianParty party, bool emergencyOnly)
    {
        var lowest = party.Lowest;
        if (lowest is { Hp: <= EmergencyGcdHp } emergency)
            return Single(frame, emergency);
        if (emergencyOnly)
            return null;

        var self = frame.Player.ObjectId;
        var hurtCount = party.HurtNearPlayer(GroupHealRadius, GroupGcdHp);
        if (hurtCount >= GroupSize)
        {
            if (lowest is { Hp: <= SingleGcdHp } && Ready(frame, Macrocosmos)
                && !HasStatus(frame, self, MacrocosmosStatus))
            {
                return IntentBuild.Gcd(Macrocosmos.Key, ActionTarget.Self);
            }

            if (CanCast(frame, AspectedHelios)
                && !HasStatus(frame, self, AspectedHeliosStatus, 2500)
                && !HasStatus(frame, self, HeliosConjunctionStatus, 2500))
            {
                return IntentBuild.Gcd(AspectedHelios.Key, ActionTarget.Self);
            }

            if (CanCast(frame, Helios))
                return IntentBuild.Gcd(Helios.Key, ActionTarget.Self);
        }

        if (lowest is { Hp: <= SingleGcdHp } single)
            return Single(frame, single);

        return null;
    }

    public static ResolverResult? Ogcd(ICombatFrame frame, in AstrologianParty party, bool heal)
    {
        var mitigate = frame.AutoMitigationEnabled;
        if (!heal && !mitigate)
            return null;

        var self = frame.Player.ObjectId;
        var lowest = party.Lowest;

        if (heal)
        {
            if (lowest is { Hp: <= CriticalHp } critical && Ready(frame, EssentialDignity))
                return IntentBuild.Ogcd(EssentialDignity.Key, target: critical.Target(frame));

            if (HasStatus(frame, self, MacrocosmosStatus)
                && (party.HurtNearPlayer(MacrocosmosRadius, GroupGcdHp) >= GroupSize || lowest is { Hp: <= SingleGcdHp })
                && Ready(frame, Microcosmos))
            {
                return IntentBuild.Ogcd(Microcosmos.Key, target: ActionTarget.Self);
            }

            if (lowest is { Hp: <= SingleGcdHp } injured)
            {
                if (Ready(frame, EssentialDignity))
                    return IntentBuild.Ogcd(EssentialDignity.Key, target: injured.Target(frame));
                if (Ready(frame, CelestialIntersection) && !HasStatus(frame, injured.Id, CelestialIntersectionStatus))
                    return IntentBuild.Ogcd(CelestialIntersection.Key, target: injured.Target(frame));
            }
        }

        var hurt = party.HurtNearPlayer(GroupHealRadius, GroupAbilityHp);
        if (heal && hurt >= GroupSize)
        {
            if (IsLadyOfCrownsReady(frame))
                return IntentBuild.Ogcd(MinorArcana.Key, target: ActionTarget.Self);
            if (Ready(frame, CelestialOpposition))
                return IntentBuild.Ogcd(CelestialOpposition.Key, target: ActionTarget.Self);
            if (TryDetonateEarthlyStar(frame) is { } detonate)
                return detonate;
            if (Ready(frame, Horoscope))
                return IntentBuild.Ogcd(Horoscope.Key, target: ActionTarget.Self);
            if (CanPlaceEarthlyStar(frame)
                && party.BestCenter(EarthlyStarRadius, GroupAbilityHp, GroupSize) is { Position: { } starPos }
                && Geometry.IsFinite(starPos))
            {
                return IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.ForLocation(starPos));
            }
        }

        if (mitigate && hurt >= GroupSize)
        {
            if (HasStatus(frame, self, SuntouchedStatus) && Ready(frame, SunSign))
                return IntentBuild.Ogcd(SunSign.Key, target: ActionTarget.Self);
            if (lowest is { Hp: <= GroupGcdHp } && Ready(frame, CollectiveUnconscious))
                return IntentBuild.Ogcd(CollectiveUnconscious.Key, target: ActionTarget.Self);
        }

        if (mitigate && party.LowestTank is { Hp: <= TankSupportHp } tank)
        {
            if (tank.Hp <= SingleGcdHp && Ready(frame, Exaltation) && !HasStatus(frame, tank.Id, ExaltationStatus))
                return IntentBuild.Ogcd(Exaltation.Key, target: tank.Target(frame));
            if (tank.Hp <= SingleGcdHp && Ready(frame, CelestialIntersection) && !HasStatus(frame, tank.Id, CelestialIntersectionStatus))
                return IntentBuild.Ogcd(CelestialIntersection.Key, target: tank.Target(frame));
            if (TryPlaySupportCard(frame, tank) is { } tankCard)
                return tankCard;
        }
        else if (heal && lowest is { Hp: <= SingleGcdHp } hurtAlly && TryPlaySupportCard(frame, hurtAlly) is { } allyCard)
        {
            return allyCard;
        }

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
        if (request.MarkerKind == DamageMarkerKind.MultiHitStack)
        {
            if (impact < 15_000 && !HasStatus(frame, self, MacrocosmosStatus) && Ready(frame, Macrocosmos))
                return new(Macrocosmos.Key, ActionTarget.Self);
            if (impact < 10_000 && Ready(frame, CollectiveUnconscious))
                return new(CollectiveUnconscious.Key, ActionTarget.Self);
            if (impact < 15_000 && HasStatus(frame, self, SuntouchedStatus) && Ready(frame, SunSign))
                return new(SunSign.Key, ActionTarget.Self);
            if (impact < 20_000 && Ready(frame, NeutralSect))
                return new(NeutralSect.Key, ActionTarget.Self);
        }

        if (HasStatus(frame, self, CollectiveUnconsciousMitStatus, impact)
            || HasStatus(frame, self, SunSignStatus, impact))
        {
            return null;
        }

        if (impact < 15_000 && HasStatus(frame, self, SuntouchedStatus) && Ready(frame, SunSign))
            return new(SunSign.Key, ActionTarget.Self);
        if (impact < 10_000 && Ready(frame, CollectiveUnconscious))
            return new(CollectiveUnconscious.Key, ActionTarget.Self);
        if (impact < 20_000 && Ready(frame, NeutralSect))
            return new(NeutralSect.Key, ActionTarget.Self);
        if (impact < 15_000 && Ready(frame, CelestialOpposition))
            return new(CelestialOpposition.Key, ActionTarget.Self);
        if (impact < 15_000 && CanCast(frame, AspectedHelios)
            && !HasStatus(frame, self, AspectedHeliosStatus, impact)
            && !HasStatus(frame, self, HeliosConjunctionStatus, impact))
        {
            return new(AspectedHelios.Key, ActionTarget.Self);
        }

        return null;
    }

    internal static bool CanPlaceEarthlyStar(ICombatFrame frame) =>
        Ready(frame, EarthlyStar)
        && !HasStatus(frame, frame.Player.ObjectId, EarthlyDominanceStatus)
        && !HasStatus(frame, frame.Player.ObjectId, GiantDominanceStatus)
        && FrameQuery.Action(frame, EarthlyStar.Key)?.ResolvedId == EarthlyStar.CanonicalId;

    internal static ResolverResult? TryDetonateEarthlyStar(ICombatFrame frame)
    {
        var self = frame.Player.ObjectId;
        if (!HasStatus(frame, self, EarthlyDominanceStatus) && !HasStatus(frame, self, GiantDominanceStatus))
            return null;

        if (Ready(frame, StellarDetonation))
            return IntentBuild.Ogcd(StellarDetonation.Key, target: ActionTarget.Self);

        if (ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, EarthlyStar.Key), EarthlyStar, frame.AoeDisabled, out var resolved)
            && resolved == StellarDetonationId)
        {
            return IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.Self);
        }

        return null;
    }

    private static bool IsLadyOfCrownsReady(ICombatFrame frame)
    {
        if (!Ready(frame, MinorArcana))
            return false;

        var resolvedId = FrameQuery.Action(frame, MinorArcana.Key)?.ResolvedId ?? 0u;
        if (resolvedId == LadyOfCrownsId)
            return true;

        return resolvedId != LordOfCrownsId && frame.JobGauge?.Astrologian?.CrownCard == AstrologianCard.Lady;
    }

    private static ResolverResult? TryPlaySupportCard(ICombatFrame frame, in AstrologianParty.Ally ally)
    {
        if (Ready(frame, PlayII))
        {
            var status = frame.JobGauge?.Astrologian?.Card2 == AstrologianCard.Bole ? BoleStatus : ArrowStatus;
            if (!HasStatus(frame, ally.Id, status))
                return IntentBuild.Ogcd(PlayII.Key, target: ally.Target(frame));
        }

        if (Ready(frame, PlayIII))
        {
            var status = frame.JobGauge?.Astrologian?.Card3 == AstrologianCard.Ewer ? EwerStatus : SpireStatus;
            if (!HasStatus(frame, ally.Id, status))
                return IntentBuild.Ogcd(PlayIII.Key, target: ally.Target(frame));
        }

        return null;
    }

    private static ResolverResult? Single(ICombatFrame frame, AstrologianParty.Ally ally)
    {
        var target = ally.Target(frame);
        if (frame.Player.IsMoving == true
            && !HasStatus(frame, frame.Player.ObjectId, LightspeedStatus)
            && !HasStatus(frame, frame.Player.ObjectId, SwiftcastStatus))
        {
            if (CanCast(frame, AspectedBenefic) && !HasStatus(frame, ally.Id, AspectedBeneficStatus, 2500))
                return IntentBuild.Gcd(AspectedBenefic.Key, target);
            return null;
        }

        if (CanCast(frame, BeneficII))
            return IntentBuild.Gcd(BeneficII.Key, target);
        if (CanCast(frame, Benefic))
            return IntentBuild.Gcd(Benefic.Key, target);
        if (CanCast(frame, AspectedBenefic) && !HasStatus(frame, ally.Id, AspectedBeneficStatus, 2500))
            return IntentBuild.Gcd(AspectedBenefic.Key, target);
        return null;
    }
}
