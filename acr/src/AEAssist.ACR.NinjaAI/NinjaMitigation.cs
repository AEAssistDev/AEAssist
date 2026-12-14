using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.Jobs.Ninja.NinjaActions;
using static AEAssist4.Jobs.Ninja.NinjaJobFacts;

namespace AEAssist.ACR.NinjaAI;

/// <summary>响应宿主识别的团队伤害事件并按血量提供忍者自身减伤与回血。</summary>
internal static class NinjaMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!NinjaPolicy.TryLevel(frame, out var level)
            || NinjaPolicy.HasStatus(frame, MudraStatus) || NinjaPolicy.HasStatus(frame, TenChiJinStatus))
            return null;

        if (!RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remaining)
            || remaining <= MitigationApplicationMs
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, FeintStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, frame.Player.ObjectId, ShadeShiftStatus, remaining))
            return null;

        if (level >= FeintLevel
            && request.CasterObjectId != 0
            && TargetSelection.Admit(frame, request.CasterObjectId) == TargetAdmission.Admitted
            && TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var caster))
        {
            var native = caster.IsHostile == true ? (ulong?)null : request.CasterObjectId;
            var state = FrameQuery.Action(frame, Feint.Key);
            var reachable = frame.IsActionTargetReachable(Feint.Key, request.CasterObjectId)
                ?? (FrameQuery.HitboxDistanceYalms(frame.Player, caster) is <= FeintRange);
            if (reachable
                && NinjaPolicy.Ready(frame, Feint)
                && ActionReadyQuery.AcceptsNativeTarget(state, native))
            {
                return new(Feint.Key, ActionTarget.ForObjectId(request.CasterObjectId));
            }
        }

        if (level >= ShadeShiftLevel && NinjaPolicy.Ready(frame, ShadeShift))
        {
            return new(ShadeShift.Key, ActionTarget.Self);
        }

        return null;
    }

    public static ResolverResult? Personal(ICombatFrame frame, bool withinMeleeRange)
    {
        if (!frame.AutoMitigationEnabled || FrameQuery.HpPercent(frame.Player) is not { } hp)
            return null;

        if (hp <= 65 && !NinjaPolicy.HasStatus(frame, ShadeShiftStatus) && NinjaPolicy.Ready(frame, ShadeShift))
            return NinjaPolicy.SelfOgcd(ShadeShift);

        if (hp <= 55 && withinMeleeRange && !NinjaPolicy.HasStatus(frame, BloodbathStatus) && NinjaPolicy.Ready(frame, Bloodbath))
            return NinjaPolicy.SelfOgcd(Bloodbath);

        return null;
    }
}
