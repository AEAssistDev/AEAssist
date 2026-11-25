using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 从在线名单的读条和特效标记中选择团减及死刑候选，并跟踪提交与重试。
internal sealed class IncomingDamageMitigation(Func<IReadOnlySet<uint>?>? aoeActions, Func<IReadOnlySet<uint>?>? tankBusterActions,
    DamageMarkerTracker? damageMarkers)
{
    private const long LeadMs = 3_000;
    private const long ApplicationMarginMs = 650;
    private const long ImpactToleranceMs = 400;
    private const long RetryDelayMs = 250;
    private readonly List<Reaction> _reactions = [];

    public (MitigationRequest? TankBuster, MitigationRequest? Aoe, MitigationRequest? AllyTankBuster) Find(
        in CombatFrame frame, bool allowAoe, bool allowTankBuster, bool includePartyTargets)
    {
        if (frame.Encounter.InCombat != true)
        {
            Reset();
            return default;
        }
        if (frame.Encounter is not { DutyState: DutyState.InProgress, IsPvp: false }
            || frame.Player.IsDead == true)
            return default;

        var now = frame.Header.SampledAtMs;
        for (var i = _reactions.Count - 1; i >= 0; i--)
        {
            var reaction = _reactions[i];
            if (now > reaction.Request.ImpactAtMs + ImpactToleranceMs || now >= reaction.RetryAtMs)
                _reactions.RemoveAt(i);
        }

        var canMitigateTankBuster = allowTankBuster && frame.Player is { Role: JobRole.Tank, ObjectId: > 0 };
        var knownAoeActions = allowAoe ? aoeActions?.Invoke() : null;
        var knownTankBusters = canMitigateTankBuster ? tankBusterActions?.Invoke() : null;
        var partyMarker = allowAoe ? damageMarkers?.Party : null;
        var tankMarkers = canMitigateTankBuster && damageMarkers is not null ? damageMarkers.TankBusters : [];
        Span<bool> matchedTankMarkers = stackalloc bool[tankMarkers.Length];
        matchedTankMarkers.Clear();

        MitigationRequest? earliestTankBuster = null;
        MitigationRequest? earliestAllyTankBuster = null;
        MitigationRequest? earliestAoe = null;
        if (knownAoeActions is not null || knownTankBusters is not null)
        {
            foreach (ref readonly var enemy in frame.Entities.Span)
            {
                if (enemy is not { ObjectId: > 0, Category: CombatEntityCategory.Hostile, IsHostile: true, IsDead: false,
                        IsCasting: true, CastActionId: > 0 and { } actionId,
                        CastRemainingMs: > ApplicationMarginMs and <= LeadMs and { } remaining })
                    continue;
                var request = new MitigationRequest(enemy.ObjectId, actionId, now + remaining);
                if (knownTankBusters?.Contains(actionId) == true && enemy.CastTargetObjectId is > 0 and { } target
                    && (target == frame.Player.ObjectId || includePartyTargets && DamageMarkerTracker.IsPartyRecipient(frame, target)))
                {
                    var buster = request with { TargetObjectId = target };
                    for (var i = 0; i < tankMarkers.Length; i++)
                    {
                        if (!MatchesMarker(buster, target, tankMarkers[i]))
                            continue;
                        matchedTankMarkers[i] = true;
                        buster = WithMarker(buster, tankMarkers[i]);
                        break;
                    }
                    ref var earliest = ref (target == frame.Player.ObjectId ? ref earliestTankBuster : ref earliestAllyTankBuster);
                    Consider(buster, ref earliest, true, now);
                }
                if (knownAoeActions?.Contains(actionId) == true)
                    Consider(WithMatchingMarker(request, enemy.CastTargetObjectId, ref partyMarker), ref earliestAoe, false, now);
            }
        }
        for (var i = 0; i < tankMarkers.Length; i++)
        {
            if (matchedTankMarkers[i])
                continue;
            var marker = tankMarkers[i];
            if (marker.TargetObjectId == frame.Player.ObjectId)
                Consider(marker, ref earliestTankBuster, true, now);
            else if (includePartyTargets)
                Consider(marker, ref earliestAllyTankBuster, true, now);
        }
        if (partyMarker is { } party)
            Consider(party, ref earliestAoe, false, now);
        return (earliestTankBuster, earliestAoe, earliestAllyTankBuster);
    }

    private void Consider(MitigationRequest candidate, ref MitigationRequest? earliest, bool tankBuster, long now)
    {
        if (Deadline(candidate) > now && IsEarlier(candidate, earliest) && !AlreadyRequested(candidate, tankBuster))
            earliest = candidate;
    }

    // 有相同目标和接近的命中时刻时才合并。标记本身没有可信的敌方动作或施法者 ID。
    private static MitigationRequest WithMatchingMarker(MitigationRequest cast, ulong? castTarget, ref MitigationRequest? marker)
    {
        if (marker is not { } observed || !MatchesMarker(cast, castTarget, observed))
            return cast;
        marker = null;
        return WithMarker(cast, observed);
    }

    private static bool MatchesMarker(MitigationRequest cast, ulong? castTarget, MitigationRequest marker) =>
        castTarget == marker.MarkerTargetObjectId && Math.Abs(cast.ImpactAtMs - marker.ImpactAtMs) <= ImpactToleranceMs;

    private static MitigationRequest WithMarker(MitigationRequest cast, MitigationRequest marker) =>
        cast with { MarkerKind = marker.MarkerKind, MarkerTargetObjectId = marker.MarkerTargetObjectId };

    private static bool IsEarlier(MitigationRequest request, MitigationRequest? selected)
        => selected is not { } best || request.ImpactAtMs < best.ImpactAtMs
            || request.ImpactAtMs == best.ImpactAtMs && request.CasterObjectId != 0
                && (best.CasterObjectId == 0 || request.CasterObjectId < best.CasterObjectId);

    public static long Deadline(MitigationRequest request) => request.ImpactAtMs - ApplicationMarginMs;

    public void Record(MitigationRequest request, bool tankBuster, AttemptId? attempt, long now) =>
        _reactions.Add(new(request, tankBuster, attempt, attempt is null ? now + RetryDelayMs : long.MaxValue));

    public void Reject(AttemptId attempt, long now)
    {
        for (var i = 0; i < _reactions.Count; i++)
        {
            var reaction = _reactions[i];
            if (reaction.Attempt == attempt)
                _reactions[i] = reaction with { Attempt = null, RetryAtMs = now + RetryDelayMs };
        }
    }

    public void Reset() => _reactions.Clear();

    private bool AlreadyRequested(MitigationRequest request, bool tankBuster)
    {
        foreach (var reaction in _reactions)
            if (reaction.TankBuster == tankBuster
                && reaction.Request.TargetObjectId == request.TargetObjectId
                && Math.Abs(reaction.Request.ImpactAtMs - request.ImpactAtMs) <= ImpactToleranceMs
                && (request.CasterObjectId != 0 && reaction.Request.CasterObjectId == request.CasterObjectId
                    && reaction.Request.EnemyActionId == request.EnemyActionId
                    || request.MarkerKind != DamageMarkerKind.None && reaction.Request.MarkerKind != DamageMarkerKind.None))
                return true;
        return false;
    }

    // 用预计结束时间区分同一敌人连续读同一个技能；容忍采样时钟与读条读数的误差。
    private readonly record struct Reaction(MitigationRequest Request, bool TankBuster, AttemptId? Attempt, long RetryAtMs);
}
