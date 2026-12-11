using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.BlackMage.BlackMageActions;
using static AEAssist4.JobPack.BlackMage.BlackMageJobFacts;

namespace AEAssist.ACR.BlackMageAI;

/// <summary>响应宿主识别的伤害事件，优先对施法源上昏乱，不可达或冷却时开魔罩。</summary>
internal static class BlackMageMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs || !BlackMagePolicy.TryState(frame, out var level, out _))
            return null;

        var self = frame.Player.ObjectId;
        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, AddleStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, ManawardStatus, remaining))
            return null;

        if (level >= AddleLevel && CanAddle(frame, request.CasterObjectId))
            return new(Addle.Key, ActionTarget.ForObjectId(request.CasterObjectId));

        if (level >= ManawardLevel && BlackMagePolicy.Ready(frame, Manaward))
            return new(Manaward.Key, ActionTarget.Self);

        return null;
    }

    private static bool CanAddle(ICombatFrame frame, ulong caster) =>
        TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && BlackMagePolicy.Ready(frame, Addle, entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Addle.Key, caster) ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= AttackRange);
}
