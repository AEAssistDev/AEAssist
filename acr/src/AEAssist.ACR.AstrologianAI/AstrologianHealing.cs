using System.Numerics;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.AstrologianAI.AstrologianPolicy;
using static AEAssist4.Jobs.Astrologian.AstrologianActions;
using static AEAssist4.Jobs.Astrologian.AstrologianJobFacts;

namespace AEAssist.ACR.AstrologianAI;

/// <summary>按血线、位置覆盖与减伤请求裁决占星术士治疗与减伤（零堆分配）。</summary>
internal static class AstrologianHealing
{
    private const int CriticalHp = 35;
    private const int EmergencyGcdHp = 35;
    private const int CriticalGroupHp = 45;
    private const int SingleGcdHp = 55;
    private const int GroupGcdHp = 65;
    private const int GroupAbilityHp = 80;
    private const int TankSupportHp = 85;
    private const int GroupSize = 3;
    private const long HoroscopeExpiringMs = 2_500;
    private const long MicrocosmosHoldMarginMs = 3_500;

    public static ResolverResult? Gcd(
        ICombatFrame frame,
        in AstrologianParty party,
        bool emergencyOnly,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0)
    {
        var lowest = party.Lowest;
        if (lowest is { Hp: <= EmergencyGcdHp } emergency)
            return Single(frame, emergency);
        if (emergencyOnly)
            return null;

        var self = frame.Player.ObjectId;
        var incomingParty = HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 6_000, out var impactInMs, out var kind, out var severity);

        // 高压多段/流血伤害即将命中前预铺大宇宙（GCD 技不走宿主 Ogcd Mitigation 管线）。
        if (incomingParty
            && (kind is TimelineEncounterEventKind.MultiHit or TimelineEncounterEventKind.Bleed || severity >= TimelineEventSeverity.High)
            && impactInMs <= 6_000
            && Ready(frame, Macrocosmos)
            && !HasStatus(frame, self, MacrocosmosStatus))
        {
            return IntentBuild.Gcd(Macrocosmos.Key, ActionTarget.Self);
        }

        var hurtCount = party.HurtNearPlayer(GroupHealRadius, GroupGcdHp);
        var hasStrongHot = HasStatus(frame, self, CelestialOppositionStatus)
            || HasStatus(frame, self, WheelOfFortuneStatus)
            || HasStatus(frame, self, GiantDominanceStatus);
        var heavyGroupHurt = party.HurtNearPlayer(GroupHealRadius, CriticalGroupHp) >= GroupSize || lowest is { Hp: <= SingleGcdHp };

        if (hurtCount >= GroupSize && (heavyGroupHurt || !hasStrongHot))
        {
            if (lowest is { Hp: <= SingleGcdHp } && Ready(frame, Macrocosmos)
                && !HasStatus(frame, self, MacrocosmosStatus))
            {
                return IntentBuild.Gcd(Macrocosmos.Key, ActionTarget.Self);
            }

            if (CanCast(frame, AspectedHelios)
                && (!HasStatus(frame, self, AspectedHeliosStatus, 2500) && !HasStatus(frame, self, HeliosConjunctionStatus, 2500)
                    || HasStatus(frame, self, HoroscopeStatus)))
            {
                return IntentBuild.Gcd(AspectedHelios.Key, ActionTarget.Self);
            }

            if (CanCast(frame, Helios))
                return IntentBuild.Gcd(Helios.Key, ActionTarget.Self);
        }

        // 已有未升级天宫图且时间轴团伤迫近时，借一次相位群奶将其升级为 30s 大天宫图。
        if (HasStatus(frame, self, HoroscopeStatus)
            && incomingParty
            && impactInMs <= 4_500
            && CanCast(frame, AspectedHelios))
        {
            return IntentBuild.Gcd(AspectedHelios.Key, ActionTarget.Self);
        }

        if (lowest is { Hp: <= SingleGcdHp } single)
            return Single(frame, single);

        return null;
    }

    public static ResolverResult? Ogcd(
        ICombatFrame frame,
        in AstrologianParty party,
        bool heal,
        AcrTimelineView? timeline = null,
        long timelineNowMs = 0)
    {
        var mitigate = frame.AutoMitigationEnabled;
        if (!heal && !mitigate)
            return null;

        var self = frame.Player.ObjectId;
        var lowest = party.Lowest;
        var incomingParty = HealerThreatQuery.HasIncomingPartyDamage(frame, timeline, timelineNowMs, 12_000, out var partyImpactMs, out var partyKind, out var partySeverity);
        var imminentParty = incomingParty && partyImpactMs <= 4_500;
        var hurt = party.HurtNearPlayer(GroupHealRadius, GroupAbilityHp);
        var heavyHurt = party.HurtNearPlayer(GroupHealRadius, GroupGcdHp);
        var emergencyGroup = party.HurtNearPlayer(GroupHealRadius, CriticalGroupHp) >= GroupSize || lowest is { Hp: <= CriticalHp };

        if (heal)
        {
            if (lowest is { Hp: <= CriticalHp } critical && Ready(frame, EssentialDignity))
                return IntentBuild.Ogcd(EssentialDignity.Key, target: critical.Target(frame));

            // 临近到期的大宇宙优先引爆，避免浪费蓄积治疗量。
            if (HasStatus(frame, self, MacrocosmosStatus) && Ready(frame, Microcosmos))
            {
                var macroRemaining = FrameQuery.OwnedStatusRemaining(frame, self, MacrocosmosStatus) ?? long.MaxValue;
                if (macroRemaining <= HoroscopeExpiringMs)
                    return IntentBuild.Ogcd(Microcosmos.Key, target: ActionTarget.Self);
            }
        }

        if (heal && hurt >= GroupSize)
        {
            if (IsLadyOfCrownsReady(frame))
                return IntentBuild.Ogcd(MinorArcana.Key, target: ActionTarget.Self);
            if (Ready(frame, CelestialOpposition))
                return IntentBuild.Ogcd(CelestialOpposition.Key, target: ActionTarget.Self);
            // 地星未成熟（前 10s）仅在危急血线急救，常规群抬绝不秒炸小地星。
            if (TryDetonateEarthlyStar(frame, allowImmatureEmergency: emergencyGroup) is { } detonate)
                return detonate;
            if (TryDetonateHoroscope(frame, hurt, heavyHurt > 0 || emergencyGroup) is { } detonateHoroscope)
                return detonateHoroscope;
            if (HasStatus(frame, self, MacrocosmosStatus) && Ready(frame, Microcosmos))
            {
                var criticalNeed = lowest is { Hp: <= CriticalHp } || party.HurtNearPlayer(MacrocosmosRadius, CriticalGroupHp) >= GroupSize;
                var safeGroupPop = (party.HurtNearPlayer(MacrocosmosRadius, GroupGcdHp) >= GroupSize || lowest is { Hp: <= SingleGcdHp })
                    && (!incomingParty || partyImpactMs > MicrocosmosHoldMarginMs);
                if (criticalNeed || safeGroupPop)
                    return IntentBuild.Ogcd(Microcosmos.Key, target: ActionTarget.Self);
            }

            var hasActiveGroupHot = HasStatus(frame, self, CelestialOppositionStatus)
                || HasStatus(frame, self, WheelOfFortuneStatus)
                || HasStatus(frame, self, AspectedHeliosStatus)
                || HasStatus(frame, self, HeliosConjunctionStatus)
                || HasStatus(frame, self, MacrocosmosStatus)
                || HasStarStatus(frame);
            if (heavyHurt >= GroupSize || emergencyGroup || !hasActiveGroupHot)
            {
                if (CanActivateHoroscope(frame))
                    return IntentBuild.Ogcd(Horoscope.Key, target: ActionTarget.Self);
                if (CanPlaceEarthlyStar(frame)
                    && party.BestCenter(EarthlyStarRadius, GroupAbilityHp, GroupSize) is { Position: { } starPos }
                    && Geometry.IsFinite(starPos))
                {
                    return IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.ForLocation(starPos));
                }
            }
        }

        if (heal && lowest is { Hp: <= SingleGcdHp } injured)
        {
            if (HasStatus(frame, self, MacrocosmosStatus) && Ready(frame, Microcosmos)
                && (!incomingParty || partyImpactMs > MicrocosmosHoldMarginMs))
            {
                return IntentBuild.Ogcd(Microcosmos.Key, target: ActionTarget.Self);
            }
            if (Ready(frame, EssentialDignity))
                return IntentBuild.Ogcd(EssentialDignity.Key, target: injured.Target(frame));
            if (Ready(frame, CelestialIntersection) && !HasStatus(frame, injured.Id, CelestialIntersectionStatus))
                return IntentBuild.Ogcd(CelestialIntersection.Key, target: injured.Target(frame));
        }

        // 即使全队满血，若时间轴显示 12 秒内有团伤且地星尚未放置，提前预放地星蓄力成巨星。
        if (heal && incomingParty && partyImpactMs is >= 3_500 and <= 12_000 && CanPlaceEarthlyStar(frame))
        {
            var starTarget = party.BestCenter(EarthlyStarRadius, 100, 1)?.Position ?? frame.Player.PositionYalms;
            if (starTarget is { } starPos && Geometry.IsFinite(starPos))
                return IntentBuild.Ogcd(EarthlyStar.Key, target: ActionTarget.ForLocation(starPos));
        }

        // 死刑前瞻单保：敌方读条或时间轴死刑在 4.5s 内落地时，先给目标坦克挂擢升/交错。
        if (mitigate
            && HealerThreatQuery.TryFindIncomingTankBuster(frame, timeline, timelineNowMs, 4_500, HealRange, out var tbTankId, out _, out _))
        {
            var tbTarget = tbTankId == self ? ActionTarget.Self : ActionTarget.ForObjectId(tbTankId);
            if (Ready(frame, Exaltation) && !HasStatus(frame, tbTankId, ExaltationStatus))
                return IntentBuild.Ogcd(Exaltation.Key, target: tbTarget);
            if (Ready(frame, CelestialIntersection) && !HasStatus(frame, tbTankId, CelestialIntersectionStatus))
                return IntentBuild.Ogcd(CelestialIntersection.Key, target: tbTarget);
        }

        if (mitigate && (hurt >= GroupSize || (imminentParty && partySeverity >= TimelineEventSeverity.Medium)))
        {
            if (HasStatus(frame, self, SuntouchedStatus) && Ready(frame, SunSign) && !HasStatus(frame, self, SunSignStatus))
                return IntentBuild.Ogcd(SunSign.Key, target: ActionTarget.Self);
            if ((lowest is { Hp: <= GroupGcdHp } || (imminentParty && partySeverity >= TimelineEventSeverity.High))
                && Ready(frame, CollectiveUnconscious)
                && !HasStatus(frame, self, CollectiveUnconsciousMitStatus))
            {
                return IntentBuild.Ogcd(CollectiveUnconscious.Key, target: ActionTarget.Self);
            }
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
        if (HasStatus(frame, self, CollectiveUnconsciousMitStatus, impact)
            || HasStatus(frame, self, SunSignStatus, impact))
        {
            return null;
        }

        var isMultiHit = request.IsMultiHit || request.MarkerKind == DamageMarkerKind.MultiHitStack;
        var isHeavy = isMultiHit || request.Severity is TimelineEventSeverity.High or TimelineEventSeverity.Lethal;

        // 宿主 Mitigation 管线只接受 oGCD 技能；GCD 预铺（大宇宙/阳星相位）在 Gcd 车道按时间轴前瞻处理。
        if (isMultiHit)
        {
            if (impact < 15_000 && HasStatus(frame, self, SuntouchedStatus) && Ready(frame, SunSign))
                return new(SunSign.Key, ActionTarget.Self);
            if (impact < 10_000 && Ready(frame, CollectiveUnconscious))
                return new(CollectiveUnconscious.Key, ActionTarget.Self);
            if (impact < 20_000 && Ready(frame, NeutralSect))
                return new(NeutralSect.Key, ActionTarget.Self);
        }

        if (impact < 15_000 && HasStatus(frame, self, SuntouchedStatus) && Ready(frame, SunSign))
            return new(SunSign.Key, ActionTarget.Self);
        if (impact < 10_000 && Ready(frame, CollectiveUnconscious))
            return new(CollectiveUnconscious.Key, ActionTarget.Self);
        if (isHeavy && impact < 20_000 && Ready(frame, NeutralSect))
            return new(NeutralSect.Key, ActionTarget.Self);
        if (impact < 10_000 && Ready(frame, CelestialOpposition))
            return new(CelestialOpposition.Key, ActionTarget.Self);
        if (request.Severity != TimelineEventSeverity.Low && impact < 20_000 && Ready(frame, NeutralSect))
            return new(NeutralSect.Key, ActionTarget.Self);

        return null;
    }

    internal static bool HasStarStatus(ICombatFrame frame)
    {
        var self = frame.Player.ObjectId;
        return HasStatus(frame, self, EarthlyDominanceStatus) || HasStatus(frame, self, GiantDominanceStatus);
    }

    internal static bool IsGiantStarMature(ICombatFrame frame)
    {
        var self = frame.Player.ObjectId;
        if (HasStatus(frame, self, GiantDominanceStatus))
            return true;

        var earthlyRemaining = FrameQuery.OwnedStatusRemaining(frame, self, EarthlyDominanceStatus);
        return earthlyRemaining is <= GiantDominanceDurationMs;
    }

    internal static bool CanPlaceEarthlyStar(ICombatFrame frame) =>
        Ready(frame, EarthlyStar)
        && !HasStarStatus(frame)
        && FrameQuery.Action(frame, EarthlyStar.Key)?.ResolvedId == EarthlyStar.CanonicalId;

    internal static ResolverResult? TryDetonateEarthlyStar(ICombatFrame frame, bool allowImmatureEmergency = true)
    {
        var self = frame.Player.ObjectId;
        if (!HasStatus(frame, self, EarthlyDominanceStatus) && !HasStatus(frame, self, GiantDominanceStatus))
            return null;

        if (!allowImmatureEmergency && !IsGiantStarMature(frame))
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

    private static bool CanActivateHoroscope(ICombatFrame frame)
    {
        var self = frame.Player.ObjectId;
        return Ready(frame, Horoscope)
            && !HasStatus(frame, self, HoroscopeStatus)
            && !HasStatus(frame, self, HoroscopeHeliosStatus)
            && FrameQuery.Action(frame, Horoscope.Key)?.ResolvedId == Horoscope.CanonicalId;
    }

    private static ResolverResult? TryDetonateHoroscope(ICombatFrame frame, int hurtCount, bool urgent)
    {
        var self = frame.Player.ObjectId;
        var heliosRemaining = FrameQuery.OwnedStatusRemaining(frame, self, HoroscopeHeliosStatus);
        var baseRemaining = FrameQuery.OwnedStatusRemaining(frame, self, HoroscopeStatus);
        if (heliosRemaining is null && baseRemaining is null)
            return null;

        var shouldDetonate = heliosRemaining is not null
            ? hurtCount >= GroupSize || heliosRemaining <= HoroscopeExpiringMs
            : urgent && (baseRemaining <= HoroscopeExpiringMs || hurtCount >= GroupSize);
        if (!shouldDetonate)
            return null;

        if (ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, Horoscope.Key), Horoscope, frame.AoeDisabled, out var resolved)
            && resolved != Horoscope.CanonicalId)
        {
            return IntentBuild.Ogcd(Horoscope.Key, target: ActionTarget.Self);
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
