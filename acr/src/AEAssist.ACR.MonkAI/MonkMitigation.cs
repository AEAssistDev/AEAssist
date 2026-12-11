using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Monk.MonkActions;
using static AEAssist4.JobPack.Monk.MonkJobFacts;

namespace AEAssist.ACR.MonkAI;

/// <summary>响应宿主识别的团伤：按牵制、金刚极意与真言优先级选择减伤。</summary>
internal static class MonkMitigation
{
    private const long MitigationApplicationMs = 650;
    private const long MantraLeadMs = 3_000;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remaining)
            || remaining <= MitigationApplicationMs
            || !RoutineGuard.TryActiveLevel(frame, JobId.Monk, MinLevel, MaxLevel, out var level))
        {
            return null;
        }

        var self = frame.Player.ObjectId;
        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, FeintStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, RiddleOfEarthStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, MantraStatus, remaining))
        {
            return null;
        }

        if (level >= FeintLevel && CanFeint(frame, request.CasterObjectId))
            return new(Feint.Key, ActionTarget.ForObjectId(request.CasterObjectId));

        if (level >= RiddleOfEarthLevel && ActionReadyQuery.IsReady(frame, RiddleOfEarth))
            return new(RiddleOfEarth.Key, ActionTarget.Self);

        if (level >= MantraLevel
            && remaining <= MantraLeadMs
            && ActionReadyQuery.IsReady(frame, Mantra)
            && HasNearbyAlly(frame))
        {
            return new(Mantra.Key, ActionTarget.Self);
        }

        return null;
    }

    private static bool CanFeint(ICombatFrame frame, ulong caster)
    {
        if (caster == 0 || TargetSelection.Admit(frame, caster) != TargetAdmission.Admitted)
            return false;
        if (!TargetSelection.TryFindEntity(frame, caster, out var entity))
            return false;

        var native = entity.IsHostile == true ? (ulong?)null : caster;
        var state = FrameQuery.Action(frame, Feint.Key);
        if (!ActionReadyQuery.TryReadyResolved(state, Feint, frame.AoeDisabled, out var resolved)
            || !Accepts(Feint, resolved)
            || !ActionReadyQuery.AcceptsNativeTarget(state, native))
        {
            return false;
        }

        return frame.IsActionTargetReachable(Feint.Key, caster)
            ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= FeintRange;
    }

    private static bool HasNearbyAlly(ICombatFrame frame)
    {
        foreach (ref readonly var member in frame.Party.Span)
        {
            if (member.ObjectId != 0
                && member.ObjectId != frame.Player.ObjectId
                && member.IsDead != true
                && FrameQuery.HitboxDistanceYalms(frame.Player, member) is <= MantraRadius)
            {
                return true;
            }
        }

        return false;
    }
}
