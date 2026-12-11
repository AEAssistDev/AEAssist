using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.RedMage.RedMageActions;
using static AEAssist4.JobPack.RedMage.RedMageJobFacts;

namespace AEAssist.ACR.RedMageAI;

/// <summary>响应宿主识别的团伤，在昏乱与抗死之间选择最合适的团队减伤。</summary>
internal static class RedMageMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs
            || !RoutineGuard.TryActiveLevel(frame, JobId.RedMage, MinLevel, MaxLevel, out var level))
            return null;

        var self = frame.Player.ObjectId;
        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, AddleStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, MagickBarrierStatus, remaining))
            return null;

        if (level >= AddleLevel && CanAddle(frame, request.CasterObjectId))
            return new(Addle.Key, ActionTarget.ForObjectId(request.CasterObjectId));

        if (level >= MagickBarrierLevel && RedMagePolicy.Ready(frame, MagickBarrier) && HasNearbyAllyOrSelf(frame))
            return new(MagickBarrier.Key, ActionTarget.Self);

        return null;
    }

    private static bool CanAddle(ICombatFrame frame, ulong caster) =>
        TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && RedMagePolicy.Ready(frame, Addle, entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Addle.Key, caster)
            ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= SpellRange);

    private static bool HasNearbyAllyOrSelf(ICombatFrame frame)
    {
        if (frame.Party.Length == 0)
            return true;

        foreach (ref readonly var ally in frame.Party.Span)
        {
            if (ally.ObjectId != 0 && ally.IsDead != true
                && FrameQuery.HitboxDistanceYalms(frame.Player, ally) is <= PartyBuffRadius)
                return true;
        }

        return true;
    }
}
