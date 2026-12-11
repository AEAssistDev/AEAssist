using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Reaper.ReaperActions;
using static AEAssist4.JobPack.Reaper.ReaperJobFacts;

namespace AEAssist.ACR.ReaperAI;

/// <summary>响应宿主识别的团伤：优先对施法者施加牵制，不可用或已覆盖时补充神秘纹。</summary>
internal static class ReaperMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remaining)
            || remaining <= MitigationApplicationMs
            || !RoutineGuard.TryActiveLevel(frame, JobId.Reaper, MinLevel, MaxLevel, out var level))
        {
            return null;
        }

        var self = frame.Player.ObjectId;
        if (level >= FeintLevel
            && !RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, FeintStatus, remaining)
            && CanFeint(frame, request.CasterObjectId))
        {
            return new(Feint.Key, ActionTarget.ForObjectId(request.CasterObjectId));
        }

        if (level >= ArcaneCrestLevel
            && remaining <= ArcaneCrestDurationMs
            && !RangedMitigationQuery.IsStatusCoveringImpact(frame, self, CrestOfTimeBorrowedStatus, remaining)
            && !RangedMitigationQuery.IsStatusCoveringImpact(frame, self, CrestOfTimeBorrowedAltStatus, remaining)
            && ReaperPolicy.Ready(frame, ArcaneCrest))
        {
            return new(ArcaneCrest.Key, ActionTarget.Self);
        }

        return null;
    }

    private static bool CanFeint(ICombatFrame frame, ulong caster) =>
        TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && ReaperPolicy.Ready(frame, Feint, entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Feint.Key, caster) ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= FeintRange);
}
