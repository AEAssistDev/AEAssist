using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using static AEAssist4.JobPack.Summoner.SummonerActions;
using static AEAssist4.JobPack.Summoner.SummonerJobFacts;

namespace AEAssist.ACR.SummonerAI;

/// <summary>响应宿主识别的团伤或点名，优先给可达目标施放昏乱，其次施放守护之光自保。</summary>
internal static class SummonerMitigation
{
    private const long MitigationApplicationMs = 650;

    public static MitigationAction? Select(ICombatFrame frame, ICallbackContext context, MitigationRequest request)
    {
        var remaining = request.ImpactAtMs - frame.Header.SampledAtMs;
        if (remaining <= MitigationApplicationMs
            || !RoutineGuard.TryActiveLevel(frame, JobId.Summoner, MinLevel, MaxLevel, out var level))
            return null;

        var self = frame.Player.ObjectId;
        if (RangedMitigationQuery.IsStatusCoveringImpact(frame, request.CasterObjectId, AddleStatus, remaining)
            || RangedMitigationQuery.IsStatusCoveringImpact(frame, self, RadiantAegisStatus, remaining))
            return null;

        if (level >= AddleLevel && CanAddle(frame, request.CasterObjectId))
            return new(Addle.Key, ActionTarget.ForObjectId(request.CasterObjectId));

        if (level >= RadiantAegisLevel
            && frame.JobGauge?.Summoner is { ReturnSummon: SummonerPet.Carbuncle, SummonRemainingMs: <= 0 }
            && FrameQuery.OwnedStatusRemaining(frame, self, RadiantAegisStatus) is not > 0
            && SummonerPolicy.Ready(frame, RadiantAegis))
        {
            return new(RadiantAegis.Key, ActionTarget.Self);
        }

        return null;
    }

    private static bool CanAddle(ICombatFrame frame, ulong caster) =>
        caster != 0
        && TargetSelection.Admit(frame, caster) == TargetAdmission.Admitted
        && TargetSelection.TryFindEntity(frame, caster, out var entity)
        && SummonerPolicy.Ready(frame, Addle, entity.IsHostile == true ? null : caster)
        && (frame.IsActionTargetReachable(Addle.Key, caster) ?? FrameQuery.HitboxDistanceYalms(frame.Player, entity) is <= AttackRange);
}
