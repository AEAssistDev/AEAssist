using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Dragoon.DragoonActions;
using static AEAssist4.JobPack.Dragoon.DragoonJobFacts;

namespace AEAssist.ACR.DragoonAI;

/// <summary>响应宿主识别的敌方读条团伤，按牵制冷却、覆盖检查与 10 米射程自动施放牵制。</summary>
internal static class DragoonMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        if (!RangedMitigationQuery.TryTimeToImpactMs(frame, request, out var remaining)
            || remaining <= MitigationApplicationMs
            || !DragoonPolicy.TryState(frame, out var level, out _)
            || level < FeintLevel)
            return null;

        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, FeintStatus, remaining))
            return null;

        if (TargetSelection.Admit(frame, request.CasterObjectId) != TargetAdmission.Admitted
            || !TargetSelection.TryFindEntity(frame, request.CasterObjectId, out var entity)
            || !DragoonPolicy.Ready(frame, Feint, entity.IsHostile == true ? null : request.CasterObjectId))
            return null;

        var reachable = frame.IsActionTargetReachable(Feint.Key, request.CasterObjectId)
            ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= FeintRange;
        return reachable ? new MitigationAction(Feint.Key, ActionTarget.ForObjectId(request.CasterObjectId)) : null;
    }
}
