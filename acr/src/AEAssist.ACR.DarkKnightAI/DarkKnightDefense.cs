using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.DarkKnightAI.DarkKnightPolicy;
using static AEAssist4.JobPack.DarkKnight.DarkKnightActions;
using static AEAssist4.JobPack.DarkKnight.DarkKnightJobFacts;

namespace AEAssist.ACR.DarkKnightAI;

/// <summary>按血量使用自保，并为宿主识别的团队伤害与坦克死刑选择减伤。</summary>
internal static class DarkKnightDefense
{
    private const int AllyEmergencyHp = 50;

    public static ResolverResult? Personal(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp)
            return null;

        if (hp <= 12 && !HasInvuln(frame) && Ready(frame, LivingDead))
            return SelfOgcd(LivingDead);

        if (hp <= 75 && !HasStatus(frame, TheBlackestNightStatus)
            && Ready(frame, TheBlackestNight) && HasEnemyInReach(frame))
            return IntentBuild.Ogcd(TheBlackestNight.Key, target: ActionTarget.ForObjectId(frame.Player.ObjectId));

        if (hp <= 55 && !HasStatus(frame, OblationStatus)
            && Ready(frame, Oblation))
            return IntentBuild.Ogcd(Oblation.Key, target: ActionTarget.ForObjectId(frame.Player.ObjectId));

        if (HasInvuln(frame) || HasStatus(frame, RampartStatus)
            || HasStatus(frame, ShadowWallStatus) || HasStatus(frame, ShadowedVigilStatus)
            || HasStatus(frame, DarkMindStatus))
            return null;

        if (hp <= 30 && Ready(frame, ShadowWall))
            return SelfOgcd(ShadowWall);
        if (hp <= 45 && Ready(frame, DarkMind))
            return SelfOgcd(DarkMind);
        if (hp <= 55 && Ready(frame, Rampart))
            return SelfOgcd(Rampart);

        return null;
    }

    public static ResolverResult? AllyEmergency(ICombatFrame frame, byte level)
    {
        if (!frame.AutoMitigationEnabled)
            return null;

        var canTbn = level >= TheBlackestNightLevel
            && FrameQuery.ActionReadyForExplicitTarget(frame, TheBlackestNight.Key)
            && FrameQuery.HpPercent(frame.Player) is null or > 65;
        var canOblation = level >= OblationLevel
            && FrameQuery.ActionReadyForExplicitTarget(frame, Oblation.Key);
        if (!canTbn && !canOblation)
            return null;

        PartyMemberSnapshot? target = null;
        var lowestHp = AllyEmergencyHp;
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.CurrentHp is not > 0 || FrameQuery.HpPercent(member) is not { } hp || hp > lowestHp
                || (hp == lowestHp && target is { } best && member.Slot >= best.Slot)
                || !PartyQuery.IsAllyReachable(frame, member, SupportRange)
                || IsAllyInvuln(frame, member.ObjectId))
                continue;

            var eligible = (canTbn && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, TheBlackestNightStatus), 0))
                || (canOblation && !CoversImpact(FrameQuery.Status(frame, member.ObjectId, OblationStatus), 0));
            if (!eligible)
                continue;

            target = member;
            lowestHp = hp;
        }

        if (target is not { } ally)
            return null;

        if (canTbn && !CoversImpact(FrameQuery.Status(frame, ally.ObjectId, TheBlackestNightStatus), 0))
            return IntentBuild.Ogcd(TheBlackestNight.Key, target: ActionTarget.ForObjectId(ally.ObjectId));

        return canOblation && !CoversImpact(FrameQuery.Status(frame, ally.ObjectId, OblationStatus), 0)
            ? IntentBuild.Ogcd(Oblation.Key, target: ActionTarget.ForObjectId(ally.ObjectId))
            : null;
    }

    public static MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out _))
            return null;

        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= 0
            || CoversImpact(FrameQuery.Status(frame, frame.Player.ObjectId, DarkMissionaryStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, request.CasterObjectId, ReprisalStatus), remaining))
            return null;

        if (Ready(frame, Reprisal) && TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster)
            && frame.Player.PositionYalms is { } position && new AoeCircle(position, CircleRadius).Contains(caster))
            return new(Reprisal.Key, ActionTarget.Self);

        if (Ready(frame, DarkMissionary))
            return new(DarkMissionary.Key, ActionTarget.Self);

        return null;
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
            foreach (ref readonly var member in frame.Party.Span)
            {
                if (member.ObjectId != target || !PartyQuery.IsAllyReachable(frame, member, SupportRange)
                    || IsAllyInvuln(frame, target))
                    continue;

                if (level >= TheBlackestNightLevel
                    && FrameQuery.ActionReadyForExplicitTarget(frame, TheBlackestNight.Key)
                    && !CoversImpact(FrameQuery.Status(frame, target, TheBlackestNightStatus), remaining))
                    return new(TheBlackestNight.Key, ActionTarget.ForObjectId(target));

                if (level >= OblationLevel
                    && FrameQuery.ActionReadyForExplicitTarget(frame, Oblation.Key)
                    && !CoversImpact(FrameQuery.Status(frame, target, OblationStatus), remaining))
                    return new(Oblation.Key, ActionTarget.ForObjectId(target));
            }
            return null;
        }

        if (CoversImpact(FrameQuery.Status(frame, player, TheBlackestNightStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, ShadowedVigilStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, ShadowWallStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, RampartStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, DarkMindStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, OblationStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, LivingDeadStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, WalkingDeadStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, UndeadRebirthStatus), remaining))
            return null;

        if (Ready(frame, TheBlackestNight))
            return new(TheBlackestNight.Key, ActionTarget.ForObjectId(player));
        if (Ready(frame, Rampart))
            return new(Rampart.Key, ActionTarget.Self);
        if (Ready(frame, ShadowWall))
            return new(ShadowWall.Key, ActionTarget.Self);
        if (Ready(frame, DarkMind))
            return new(DarkMind.Key, ActionTarget.Self);
        return Ready(frame, Oblation) ? new(Oblation.Key, ActionTarget.ForObjectId(player)) : null;
    }

    private static bool HasInvuln(ICombatFrame frame) =>
        HasStatus(frame, LivingDeadStatus) || HasStatus(frame, WalkingDeadStatus) || HasStatus(frame, UndeadRebirthStatus);

    private static bool IsAllyInvuln(ICombatFrame frame, ulong objectId) =>
        FrameQuery.Status(frame, objectId, LivingDeadStatus) is { RemainingMs: null or > 0 }
        || FrameQuery.Status(frame, objectId, WalkingDeadStatus) is { RemainingMs: null or > 0 }
        || FrameQuery.Status(frame, objectId, UndeadRebirthStatus) is { RemainingMs: null or > 0 };

    private static bool CoversImpact(StatusSnapshot? status, long untilImpact) =>
        status is { } active && (active.RemainingMs is null || active.RemainingMs > untilImpact);

    private static bool HasEnemyInReach(ICombatFrame frame)
    {
        if (frame.Player.PositionYalms is not { } position)
            return false;
        var circle = new AoeCircle(position, CircleRadius);
        return FrameQuery.CountHostileHits(frame, circle) > 0;
    }
}
