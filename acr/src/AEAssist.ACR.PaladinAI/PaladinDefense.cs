using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.PaladinAI.PaladinPolicy;
using static AEAssist4.JobPack.Paladin.PaladinActions;
using static AEAssist4.JobPack.Paladin.PaladinJobFacts;

namespace AEAssist.ACR.PaladinAI;

/// <summary>按血量使用自保，并为宿主识别的团队伤害与坦克死刑选择减伤。</summary>
internal static class PaladinDefense
{
    private const int AllyEmergencyHp = 50;

    public static ResolverResult? Personal(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp)
            return null;

        if (hp <= 12 && !HasStatus(frame, HallowedGroundStatus) && Ready(frame, HallowedGround))
            return SelfOgcd(HallowedGround);

        var oath = frame.JobGauge?.Paladin?.Oath ?? 0;
        var sheltronActive = HasStatus(frame, SheltronStatus) || HasStatus(frame, HolySheltronStatus);
        if ((hp <= 70 || oath >= 95) && !sheltronActive && !HasStatus(frame, HallowedGroundStatus)
            && Ready(frame, Sheltron) && HasEnemyInReach(frame))
            return SelfOgcd(Sheltron);

        if (hp <= 55 && !HasStatus(frame, HallowedGroundStatus) && !HasStatus(frame, BulwarkStatus) && Ready(frame, Bulwark))
            return SelfOgcd(Bulwark);

        if (HasStatus(frame, HallowedGroundStatus) || HasStatus(frame, RampartStatus)
            || HasStatus(frame, SentinelStatus) || HasStatus(frame, GuardianStatus))
            return null;

        if (hp <= 30 && Ready(frame, Sentinel))
            return SelfOgcd(Sentinel);
        if (hp <= 50 && Ready(frame, Rampart))
            return SelfOgcd(Rampart);
        return null;
    }

    public static ResolverResult? AllyEmergency(ICombatFrame frame, byte level)
    {
        if (!frame.AutoMitigationEnabled || !CanUseIntervention(frame, level))
            return null;

        PartyMemberSnapshot? target = null;
        var lowestHp = AllyEmergencyHp;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.CurrentHp is not > 0 || FrameQuery.HpPercent(member) is not { } hp || hp > lowestHp
                || (hp == lowestHp && target is { } best && member.Slot >= best.Slot)
                || !CanProtectAlly(frame, member, 0))
                continue;
            target = member;
            lowestHp = hp;
        }

        return target is { } ally ? IntentBuild.Ogcd(Intervention.Key, target: ActionTarget.ForObjectId(ally.ObjectId)) : null;
    }

    public static MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out _))
            return null;

        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= 0
            || CoversImpact(FrameQuery.Status(frame, frame.Player.ObjectId, DivineVeilStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, frame.Player.ObjectId, PassageOfArmsStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, request.CasterObjectId, ReprisalStatus), remaining))
            return null;

        if (Ready(frame, Reprisal) && TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster)
            && frame.Player.PositionYalms is { } position && new AoeCircle(position, CircleRadius).Contains(caster))
            return new(Reprisal.Key, ActionTarget.Self);

        return Ready(frame, DivineVeil) ? new(DivineVeil.Key, ActionTarget.Self) : null;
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
            if (!CanUseIntervention(frame, level))
                return null;
            foreach (ref readonly var member in frame.Party.Span)
                if (member.ObjectId == target && CanProtectAlly(frame, member, remaining))
                    return new(Intervention.Key, ActionTarget.ForObjectId(target));
            return null;
        }

        if (CoversImpact(FrameQuery.Status(frame, player, SheltronStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, HolySheltronStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, RampartStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, SentinelStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, GuardianStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, BulwarkStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, HallowedGroundStatus), remaining))
            return null;

        if (Ready(frame, Sheltron))
            return new(Sheltron.Key, ActionTarget.Self);
        if (Ready(frame, Rampart))
            return new(Rampart.Key, ActionTarget.Self);
        if (Ready(frame, Sentinel))
            return new(Sentinel.Key, ActionTarget.Self);
        return Ready(frame, Bulwark) ? new(Bulwark.Key, ActionTarget.Self) : null;
    }

    private static bool CoversImpact(StatusSnapshot? status, long untilImpact) =>
        status is { } active && (active.RemainingMs is null || active.RemainingMs > untilImpact);

    private static bool CanUseIntervention(ICombatFrame frame, byte level) => level >= InterventionLevel
        && FrameQuery.ActionReadyForExplicitTarget(frame, Intervention.Key);

    private static bool CanProtectAlly(ICombatFrame frame, in PartyMemberSnapshot member, long untilImpact) =>
        PartyQuery.IsAllyReachable(frame, member, InterventionRange)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, InterventionStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, KnightsResolveStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, CoveredStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, HallowedGroundStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, SentinelStatus), untilImpact)
        && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, GuardianStatus), untilImpact);

    private static bool HasEnemyInReach(ICombatFrame frame)
    {
        if (frame.Player.PositionYalms is not { } position)
            return false;
        var circle = new AoeCircle(position, CircleRadius);
        return FrameQuery.CountHostileHits(frame, circle) > 0;
    }
}
