using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Pictomancer.PictomancerActions;
using static AEAssist4.JobPack.Pictomancer.PictomancerJobFacts;

namespace AEAssist.ACR.PictomancerAI;

/// <summary>响应宿主识别的团伤，按昏乱、现成护盾与可用插槽选择减伤。</summary>
internal static class PictomancerMitigation
{
    private const long MinimumConversionLeadMs = 1_600;
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs || !RoutineGuard.TryActiveLevel(frame, JobId.Pictomancer, MinLevel, MaxLevel, out var level))
            return null;

        var self = frame.Player.ObjectId;
        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, AddleStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, TemperaGrassaStatus, remaining))
            return null;

        var coatActive = FrameQuery.OwnedStatusRemaining(frame, self, TemperaCoatStatus) > 0;
        var canShieldParty = level >= TemperaGrassaLevel && HasNearbyAlly(frame);
        if (coatActive && canShieldParty && PictomancerPolicy.Ready(frame, TemperaGrassa))
            return new(TemperaGrassa.Key, ActionTarget.Self);

        if (level >= AddleLevel && CanAddle(frame, request.CasterObjectId))
            return new(Addle.Key, ActionTarget.ForObjectId(request.CasterObjectId));

        if (coatActive || level < TemperaCoatLevel || !PictomancerPolicy.Ready(frame, TemperaCoat))
            return null;

        return new(TemperaCoat.Key, ActionTarget.Self)
        {
            IsPreparation = canShieldParty && CanConvertBeforeImpact(frame.ExecutionWindow, remaining)
        };
    }

    private static bool CanAddle(ICombatFrame frame, ulong caster) =>
        TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && PictomancerPolicy.Ready(frame, Addle, entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Addle.Key, caster) ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= AttackRange);

    private static bool HasNearbyAlly(ICombatFrame frame)
    {
        foreach (ref readonly var ally in frame.Party.Span)
            if (ally.ObjectId != 0 && ally.ObjectId != frame.Player.ObjectId && ally.IsDead != true
                && FrameQuery.HitboxDistanceYalms(frame.Player, ally) is <= TemperaGrassaRadius)
                return true;
        return false;
    }

    private static bool CanConvertBeforeImpact(in ExecutionWindow window, long remaining)
    {
        var nextSlot = (window.WeaveLockBudgetMs ?? 600) + (window.EstimatedLatencyMs ?? 0) + (window.SafetyMarginMs ?? 0);
        var earliest = window.RemainingWeaveCapacity >= 2 ? nextSlot : Math.Max(nextSlot, window.GcdRemainingMs ?? 0);
        return remaining >= Math.Max(MinimumConversionLeadMs, earliest + MitigationApplicationMs);
    }
}
