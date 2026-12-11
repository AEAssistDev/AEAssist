using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.GunbreakerAI.GunbreakerPolicy;
using static AEAssist4.JobPack.Gunbreaker.GunbreakerActions;
using static AEAssist4.JobPack.Gunbreaker.GunbreakerJobFacts;

namespace AEAssist.ACR.GunbreakerAI;

/// <summary>按血量使用绝枪战士自保与队友急救，并为宿主识别的团队伤害与坦克死刑选择减伤。</summary>
internal static class GunbreakerDefense
{
    private const int AllyEmergencyHp = 50;

    public static ResolverResult? Personal(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp)
            return null;

        if (hp <= 15 && !HasStatus(frame, SuperbolideStatus) && Ready(frame, Superbolide))
            return SelfOgcd(Superbolide);

        if (hp <= 70 && !HasStatus(frame, AuroraStatus) && Ready(frame, Aurora))
            return SelfOgcd(Aurora);

        if (hp <= 75 && !HasStatus(frame, HeartOfStoneStatus) && !HasStatus(frame, HeartOfCorundumStatus)
            && Ready(frame, HeartOfStone))
            return SelfOgcd(HeartOfStone);

        if (HasStatus(frame, SuperbolideStatus) || HasStatus(frame, RampartStatus)
            || HasStatus(frame, NebulaStatus) || HasStatus(frame, GreatNebulaStatus)
            || HasStatus(frame, CamouflageStatus))
            return null;

        if (hp <= 35 && Ready(frame, Nebula))
            return SelfOgcd(Nebula);
        if (hp <= 50 && Ready(frame, Rampart))
            return SelfOgcd(Rampart);
        if (hp <= 60 && Ready(frame, Camouflage))
            return SelfOgcd(Camouflage);
        return null;
    }

    public static ResolverResult? AllyEmergency(ICombatFrame frame, byte level)
    {
        if (!frame.AutoMitigationEnabled)
            return null;

        var canCorundum = CanUseHeartOfStone(frame, level);
        var canAurora = level >= AuroraLevel && FrameQuery.ActionReadyForExplicitTarget(frame, Aurora.Key);
        if (!canCorundum && !canAurora)
            return null;

        PartyMemberSnapshot? target = null;
        var lowestHp = AllyEmergencyHp;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId == frame.Player.ObjectId
                || member.CurrentHp is not > 0
                || FrameQuery.HpPercent(member) is not { } hp
                || hp > lowestHp
                || (hp == lowestHp && target is { } best && member.Slot >= best.Slot)
                || !PartyQuery.IsAllyReachable(frame, member, FriendlyRange))
                continue;

            var eligibleCorundum = canCorundum && CanProtectAllyWithCorundum(frame, member, 0);
            var eligibleAurora = canAurora && FrameQuery.Status(frame, member.ObjectId, AuroraStatus) is null;
            if (!eligibleCorundum && !eligibleAurora)
                continue;

            target = member;
            lowestHp = hp;
        }

        if (target is not { } ally)
            return null;

        if (canCorundum && CanProtectAllyWithCorundum(frame, ally, 0))
            return IntentBuild.Ogcd(HeartOfStone.Key, target: ActionTarget.ForObjectId(ally.ObjectId));

        return canAurora && FrameQuery.Status(frame, ally.ObjectId, AuroraStatus) is null
            ? IntentBuild.Ogcd(Aurora.Key, target: ActionTarget.ForObjectId(ally.ObjectId))
            : null;
    }

    public static MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out _))
            return null;

        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= 0
            || CoversImpact(FrameQuery.Status(frame, frame.Player.ObjectId, HeartOfLightStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, request.CasterObjectId, ReprisalStatus), remaining))
            return null;

        if (Ready(frame, Reprisal) && TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster)
            && frame.Player.PositionYalms is { } position && new AoeCircle(position, CircleRadius).Contains(caster))
            return new(Reprisal.Key, ActionTarget.Self);

        return Ready(frame, HeartOfLight) ? new(HeartOfLight.Key, ActionTarget.Self) : null;
    }

    public static MitigationAction? TankBusterMitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out var level))
            return null;

        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= 0)
            return null;

        var player = frame.Player.ObjectId;
        if (request.TargetObjectId is > 0 and var target && target != player)
        {
            if (!CanUseHeartOfStone(frame, level))
                return null;

            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId == target
                    && PartyQuery.IsAllyReachable(frame, member, FriendlyRange)
                    && CanProtectAllyWithCorundum(frame, member, remaining))
                {
                    return new(HeartOfStone.Key, ActionTarget.ForObjectId(target));
                }
            }

            return null;
        }

        if (CoversImpact(FrameQuery.Status(frame, player, HeartOfStoneStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, HeartOfCorundumStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, ClarityOfCorundumStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, RampartStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, NebulaStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, GreatNebulaStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, CamouflageStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, SuperbolideStatus), remaining))
            return null;

        if (Ready(frame, HeartOfStone))
            return new(HeartOfStone.Key, ActionTarget.Self);
        if (Ready(frame, Rampart))
            return new(Rampart.Key, ActionTarget.Self);
        if (Ready(frame, Nebula))
            return new(Nebula.Key, ActionTarget.Self);
        return Ready(frame, Camouflage) ? new(Camouflage.Key, ActionTarget.Self) : null;
    }

    private static bool CoversImpact(StatusSnapshot? status, long untilImpact) =>
        status is { } active && (active.RemainingMs is null || active.RemainingMs > untilImpact);

    private static bool CanUseHeartOfStone(ICombatFrame frame, byte level) =>
        level >= HeartOfStoneLevel && FrameQuery.ActionReadyForExplicitTarget(frame, HeartOfStone.Key);

    private static bool CanProtectAllyWithCorundum(ICombatFrame frame, in PartyMemberSnapshot member, long untilImpact) =>
        !CoversImpact(FrameQuery.Status(frame, member.ObjectId, HeartOfStoneStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, HeartOfCorundumStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, ClarityOfCorundumStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, SuperbolideStatus), untilImpact);
}
