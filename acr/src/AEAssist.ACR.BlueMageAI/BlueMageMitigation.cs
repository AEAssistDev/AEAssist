using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.BlueMage.BlueMageActions;
using static AEAssist4.JobPack.BlueMage.BlueMageJobFacts;

namespace AEAssist.ACR.BlueMageAI;

/// <summary>响应宿主识别的伤害机制：按昏乱、超硬化与哥布防御提供自动减伤。</summary>
internal static class BlueMageMitigation
{
    private const long MinimumCastMitigationLeadMs = 2_200;
    private const long MitigationApplicationMs = 650;
    private const long TankBusterLeadMs = 6_000;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs || !BlueMagePolicy.TryLevel(frame, out var level))
            return null;

        var self = frame.Player.ObjectId;
        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, AddleStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, DiamondbackStatus, remaining)
            || (request.MarkerKind != DamageMarkerKind.TankBuster
                && RangedMitigationQuery.IsStatusCoveringImpact(frame, self, GobskinStatus, remaining)))
        {
            return null;
        }

        if (level >= AddleLevel && CanAddle(frame, request.CasterObjectId))
            return new(Addle.Key, ActionTarget.ForObjectId(request.CasterObjectId));

        if (request.MarkerKind == DamageMarkerKind.TankBuster
            && remaining <= TankBusterLeadMs
            && remaining >= MinimumCastMitigationLeadMs
            && frame.Player.IsMoving != true
            && BlueMagePolicy.Ready(frame, Diamondback))
        {
            return new(Diamondback.Key, ActionTarget.Self);
        }

        if (remaining >= MinimumCastMitigationLeadMs
            && frame.Player.IsMoving != true
            && BlueMagePolicy.Ready(frame, Gobskin)
            && FrameQuery.OwnedStatusRemaining(frame, self, GobskinStatus) is not > 0)
        {
            return new(Gobskin.Key, ActionTarget.Self);
        }

        return null;
    }

    private static bool CanAddle(ICombatFrame frame, ulong caster) =>
        TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && BlueMagePolicy.Ready(frame, Addle, entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Addle.Key, caster) ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= AttackRange);
}
