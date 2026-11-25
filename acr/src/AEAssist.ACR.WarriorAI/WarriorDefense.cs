using AEAssist4.CombatRoutine.Contracts;
using static AEAssist.ACR.WarriorAI.WarriorPolicy;
using static AEAssist4.JobPack.Warrior.WarriorActions;
using static AEAssist4.JobPack.Warrior.WarriorJobFacts;

namespace AEAssist.ACR.WarriorAI;

/// <summary>按血量使用自保，并为宿主识别的团队伤害与坦克死刑选择减伤。</summary>
internal static class WarriorDefense
{
    public static ResolverResult? Personal(ICombatFrame frame)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp)
            return null;
        if (hp <= 12 && !HasStatus(frame, HolmgangStatus) && Ready(frame, Holmgang))
            return SelfOgcd(Holmgang);

        if (hp <= 45 && Ready(frame, Equilibrium))
            return SelfOgcd(Equilibrium);
        if (hp <= 70 && !HasStatus(frame, RawIntuitionStatus) && !HasStatus(frame, BloodwhettingStatus)
            && Ready(frame, Intuition) && HasEnemyInReach(frame))
            return SelfOgcd(Intuition);
        if (hp <= 40 && !HasStatus(frame, ThrillStatus) && Ready(frame, Thrill))
            return SelfOgcd(Thrill);

        if (HasStatus(frame, HolmgangStatus) || HasStatus(frame, RampartStatus)
            || HasStatus(frame, VengeanceStatus) || HasStatus(frame, DamnationStatus))
            return null;
        if (hp <= 30 && Ready(frame, Vengeance))
            return SelfOgcd(Vengeance);
        if (hp <= 50 && Ready(frame, Rampart))
            return SelfOgcd(Rampart);
        return null;
    }

    public static MitigationAction? Mitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out _))
            return null;

        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= 0
            || CoversImpact(FrameQuery.Status(frame, frame.Player.ObjectId, ShakeStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, request.CasterObjectId, ReprisalStatus), remaining))
            return null;

        if (Ready(frame, Reprisal) && TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster)
            && frame.Player.PositionYalms is { } position && new AoeCircle(position, CircleRadius).Contains(caster))
            return new(Reprisal.Key, ActionTarget.Self);

        // 摆脱会解除这些个人减伤，先保留正在承伤的短窗或长减伤。
        if (Ready(frame, Shake) && !HasStatus(frame, RawIntuitionStatus) && !HasStatus(frame, BloodwhettingStatus)
            && !HasStatus(frame, VengeanceStatus) && !HasStatus(frame, DamnationStatus) && !HasStatus(frame, ThrillStatus))
            return new(Shake.Key, ActionTarget.Self);
        return null;
    }

    public static MitigationAction? TankBusterMitigation(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!TryLevel(frame, out _))
            return null;

        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        var player = frame.Player.ObjectId;
        if (remaining <= 0
            || CoversImpact(FrameQuery.Status(frame, player, RawIntuitionStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, BloodwhettingStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, RampartStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, VengeanceStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, DamnationStatus), remaining)
            || CoversImpact(FrameQuery.Status(frame, player, HolmgangStatus), remaining))
            return null;

        if (Ready(frame, Intuition))
            return new(Intuition.Key, ActionTarget.Self);
        if (Ready(frame, Rampart))
            return new(Rampart.Key, ActionTarget.Self);
        return Ready(frame, Vengeance) ? new(Vengeance.Key, ActionTarget.Self) : null;
    }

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
