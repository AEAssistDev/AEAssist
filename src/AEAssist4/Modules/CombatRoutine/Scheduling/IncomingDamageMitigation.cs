using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 从在线名单的读条和特效标记中选择团减及自身死刑候选，并跟踪提交与重试。
internal sealed class IncomingDamageMitigation(Func<IReadOnlySet<uint>?>? aoeActions, Func<IReadOnlySet<uint>?>? tankBusterActions,
    DamageMarkerTracker? damageMarkers)
{
    private const long LeadMs = 3_000;
    private const long ApplicationMarginMs = 650;
    private const long ImpactToleranceMs = 400;
    private const long RetryDelayMs = 250;
    private readonly List<Reaction> _reactions = [];

    public (MitigationRequest? TankBuster, MitigationRequest? Aoe) Find(
        in CombatFrame frame, bool allowAoe, bool allowTankBuster)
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

        var canMitigatePersonal = allowTankBuster && frame.Player is { Role: JobRole.Tank, ObjectId: > 0 };
        var knownAoeActions = allowAoe ? aoeActions?.Invoke() : null;
        var knownTankBusters = canMitigatePersonal ? tankBusterActions?.Invoke() : null;
        var partyMarker = allowAoe ? damageMarkers?.Party : null;
        var personalMarker = canMitigatePersonal ? damageMarkers?.Personal : null;

        MitigationRequest? earliestTankBuster = null;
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
                if (enemy.CastTargetObjectId == frame.Player.ObjectId && knownTankBusters?.Contains(actionId) == true)
                    Consider(WithMatchingMarker(request, enemy.CastTargetObjectId, ref personalMarker), ref earliestTankBuster, true, now);
                if (knownAoeActions?.Contains(actionId) == true)
                    Consider(WithMatchingMarker(request, enemy.CastTargetObjectId, ref partyMarker), ref earliestAoe, false, now);
            }
        }
        if (personalMarker is { } tank)
            Consider(tank, ref earliestTankBuster, true, now);
        if (partyMarker is { } party)
            Consider(party, ref earliestAoe, false, now);
        return (earliestTankBuster, earliestAoe);
    }

    private void Consider(MitigationRequest candidate, ref MitigationRequest? earliest, bool tankBuster, long now)
    {
        if (Deadline(candidate) > now && IsEarlier(candidate, earliest) && !AlreadyRequested(candidate, tankBuster))
            earliest = candidate;
    }

    // 有相同目标和接近的命中时刻时才合并。标记本身没有可信的敌方动作或施法者 ID。
    private static MitigationRequest WithMatchingMarker(MitigationRequest cast, ulong? castTarget, ref MitigationRequest? marker)
    {
        if (marker is not { } observed || castTarget != observed.MarkerTargetObjectId
            || Math.Abs(cast.ImpactAtMs - observed.ImpactAtMs) > ImpactToleranceMs)
            return cast;
        marker = null;
        return cast with { MarkerKind = observed.MarkerKind, MarkerTargetObjectId = observed.MarkerTargetObjectId };
    }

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
