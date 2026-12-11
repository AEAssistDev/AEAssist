using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Samurai.SamuraiActions;
using static AEAssist4.JobPack.Samurai.SamuraiJobFacts;

namespace AEAssist.ACR.SamuraiAI;

/// <summary>响应宿主识别的团队伤害，在牵制未覆盖且施法者可达时优先牵制，否则开启心眼/天眼通自保。</summary>
internal static class SamuraiMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs || !SamuraiPolicy.TryLevel(frame, out var level))
            return null;

        if (level >= FeintLevel
            && !RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, FeintStatus, remaining)
            && CanFeint(frame, request.CasterObjectId))
        {
            return new(Feint.Key, ActionTarget.ForObjectId(request.CasterObjectId));
        }

        var self = frame.Player.ObjectId;
        if (level >= ThirdEyeLevel
            && remaining <= ThirdEyeDurationMs
            && !RangedMitigationQuery.IsStatusCoveringImpact(frame, self, ThirdEyeStatus, remaining)
            && !RangedMitigationQuery.IsStatusCoveringImpact(frame, self, TengentsuStatus, remaining)
            && SamuraiPolicy.Ready(frame, ThirdEye))
        {
            return new(ThirdEye.Key, ActionTarget.Self);
        }

        return null;
    }

    private static bool CanFeint(ICombatFrame frame, ulong caster) =>
        TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && ActionReadyQuery.TryReadyResolved(FrameQuery.Action(frame, Feint.Key), Feint, frame.AoeDisabled, out var resolved)
        && Accepts(Feint, resolved)
        && ActionReadyQuery.AcceptsNativeTarget(FrameQuery.Action(frame, Feint.Key), entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Feint.Key, caster)
            ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= FeintRange);
}
