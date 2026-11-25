using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine;

// 从敌方读条各选出最早的全队伤害和自身死刑，跟踪减伤提交与重试。
internal sealed class EnemyCastMitigation(Func<IReadOnlySet<uint>?>? aoeActions, Func<IReadOnlySet<uint>?>? tankBusterActions)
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

        var knownAoeActions = allowAoe ? aoeActions?.Invoke() : null;
        var knownTankBusters = allowTankBuster && frame.Player is { Role: JobRole.Tank, ObjectId: > 0 }
            ? tankBusterActions?.Invoke() : null;
        if (knownAoeActions is null && knownTankBusters is null)
            return default;

        MitigationRequest? earliestTankBuster = null;
        MitigationRequest? earliestAoe = null;
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            if (enemy is not { ObjectId: > 0, Category: CombatEntityCategory.Hostile, IsHostile: true, IsDead: false,
                    IsCasting: true, CastActionId: > 0 and { } actionId,
                    CastRemainingMs: > ApplicationMarginMs and <= LeadMs and { } remaining })
                continue;
            var isAoe = knownAoeActions?.Contains(actionId) == true;
            var isTankBuster = enemy.CastTargetObjectId == frame.Player.ObjectId
                && knownTankBusters?.Contains(actionId) == true;
            if (!isAoe && !isTankBuster)
                continue;
            var request = new MitigationRequest(enemy.ObjectId, actionId, now + remaining);
            if (isTankBuster && IsEarlier(request, earliestTankBuster) && !AlreadyRequested(request, tankBuster: true))
                earliestTankBuster = request;
            if (isAoe && IsEarlier(request, earliestAoe) && !AlreadyRequested(request, tankBuster: false))
                earliestAoe = request;
        }
        return (earliestTankBuster, earliestAoe);
    }

    private static bool IsEarlier(MitigationRequest request, MitigationRequest? selected)
        => selected is not { } best || request.ImpactAtMs < best.ImpactAtMs
            || request.ImpactAtMs == best.ImpactAtMs && request.CasterObjectId < best.CasterObjectId;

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
                && reaction.Request.CasterObjectId == request.CasterObjectId
                && reaction.Request.EnemyActionId == request.EnemyActionId
                && Math.Abs(reaction.Request.ImpactAtMs - request.ImpactAtMs) <= ImpactToleranceMs)
                return true;
        return false;
    }

    // 用预计结束时间区分同一敌人连续读同一个技能；容忍采样时钟与读条读数的误差。
    private readonly record struct Reaction(MitigationRequest Request, bool TankBuster, AttemptId? Attempt, long RetryAtMs);
}
