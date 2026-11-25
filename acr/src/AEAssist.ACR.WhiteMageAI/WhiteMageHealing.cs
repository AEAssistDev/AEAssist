using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.WhiteMageAI.WhiteMagePolicy;
using static AEAssist4.JobPack.WhiteMage.WhiteMageActions;
using static AEAssist4.JobPack.WhiteMage.WhiteMageJobFacts;

namespace AEAssist.ACR.WhiteMageAI;

/// <summary>由血线和覆盖决定治疗优先级，团伤减伤走宿主的伤害机制回调。</summary>
internal static class WhiteMageHealing
{
    private const int CriticalHp = 25;
    private const int EmergencyGcdHp = 35;
    private const int SingleGcdHp = 55;
    private const int GroupGcdHp = 65;
    private const int GroupAbilityHp = 80;
    private const int GroupSize = 3;

    public static ResolverResult? Gcd(ICombatFrame frame, in WhiteMageParty party, WhiteMageGauge? gauge, bool emergencyOnly)
    {
        var lowest = party.Lowest;
        var hasLily = gauge is { Lily: > 0 };
        var bloodFull = gauge is { BloodLily: >= LilyCap };

        if (lowest is { Hp: <= EmergencyGcdHp } emergency)
            return Single(frame, emergency, hasLily);
        if (emergencyOnly)
            return null;

        if (party.HurtNearPlayer(GroupHealRadius, GroupGcdHp) >= GroupSize)
        {
            if (hasLily && !bloodFull && CanCast(frame, Rapture))
                return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
            if (CanCast(frame, MedicaII) && !HasStatus(frame, frame.Player.ObjectId, MedicaIIStatus, 2500)
                && !HasStatus(frame, frame.Player.ObjectId, MedicaIIIStatus, 2500))
                return IntentBuild.Gcd(MedicaII.Key, ActionTarget.Self);
        }

        if (CanCast(frame, CureIII) && party.BestCenter(CureIIIRadius, GroupGcdHp, GroupSize) is { } cluster)
            return IntentBuild.Gcd(CureIII.Key, cluster.Target(frame));
        if (party.HurtNearPlayer(GroupHealRadius, GroupGcdHp) >= GroupSize)
        {
            if (hasLily && CanCast(frame, Rapture))
                return IntentBuild.Gcd(Rapture.Key, ActionTarget.Self);
            if (CanCast(frame, Medica))
                return IntentBuild.Gcd(Medica.Key, ActionTarget.Self);
        }

        if (lowest is { Hp: <= SingleGcdHp } single)
            return Single(frame, single, hasLily && !bloodFull) ?? Single(frame, single, hasLily);

        return null;
    }

    public static ResolverResult? Ogcd(ICombatFrame frame, in WhiteMageParty party, bool heal)
    {
        var mitigate = frame.AutoMitigationEnabled;
        if (!heal && !mitigate)
            return null;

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
        if (mitigate && hurt >= GroupSize && HasStatus(frame, frame.Player.ObjectId, DivineGraceStatus) && Ready(frame, Caress))
            return IntentBuild.Ogcd(Caress.Key, target: ActionTarget.Self);
        if (heal)
        {
            if (Ready(frame, Asylum) && party.BestCenter(AsylumRadius, GroupAbilityHp, GroupSize) is { Position: { } asylum }
                && Geometry.IsFinite(asylum) && !HasStatus(frame, frame.Player.ObjectId, AsylumStatus))
                return IntentBuild.Ogcd(Asylum.Key, target: ActionTarget.ForLocation(asylum));
            if (CanPlaceBell(frame)
                && party.BestCenter(BellRadius, EmergencyGcdHp, GroupSize) is { Position: { } bell } && Geometry.IsFinite(bell))
                return IntentBuild.Ogcd(Bell.Key, target: ActionTarget.ForLocation(bell));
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

        // 连续分摊前预放礼仪之铃。已有团减时，铃仍可在白魔连续受伤时提供恢复。
        if (request.MarkerKind == DamageMarkerKind.MultiHitStack && context.ReadBool(WhiteMageSettings.Heal)
            && CanPlaceBell(frame) && BellCenter(frame, request.MarkerTargetObjectId) is { } center)
            return new(Bell.Key, ActionTarget.ForLocation(center));

        if (HasStatus(frame, self, ConfessionStatus, impact)
            || HasStatus(frame, self, TemperanceStatus, impact) || HasStatus(frame, self, TemperancePartyStatus, impact))
            return null;

        // 全大赦在当前 PvE 数据有团减；远一点的读条优先由节制覆盖。
        if (impact < 10_000 && Ready(frame, Plenary))
            return new(Plenary.Key, ActionTarget.Self);
        if (impact < 20_000 && Ready(frame, Temperance))
            return new(Temperance.Key, ActionTarget.Self);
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
