using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;

namespace AEAssist4.CombatRoutine;

// 从当前敌方读条选择最早的AoE，并跟踪该读条是否已经提交过减伤。
internal sealed class EnemyAoeMitigation(CombatRoutineSettings settings, Func<IReadOnlySet<uint>?> aoeActions)
{
    private const long LeadMs = 3_000;
    private const long ApplicationMarginMs = 650;
    private const long ImpactToleranceMs = 400;
    private const long RetryDelayMs = 250;
    private readonly List<Reaction> _reactions = [];

    public MitigationRequest? Find(in CombatFrame frame)
    {
        if (frame.Encounter.InCombat != true)
        {
            Reset();
            return null;
        }
        if (!settings.AutoMitigation || frame.Encounter is not { DutyState: DutyState.InProgress, IsPvp: false }
            || frame.Player.IsDead == true)
            return null;

        var now = frame.Header.SampledAtMs;
        for (var i = _reactions.Count - 1; i >= 0; i--)
        {
            var reaction = _reactions[i];
            if (now > reaction.Request.ImpactAtMs + ImpactToleranceMs || now >= reaction.RetryAtMs)
                _reactions.RemoveAt(i);
        }

        // 一帧只借一份在线名单快照。没有有效名单时没有可触发自动减伤的读条。
        if (aoeActions() is not { } knownAoeActions)
            return null;
        MitigationRequest? earliest = null;
        foreach (ref readonly var enemy in frame.Entities.Span)
        {
            if (enemy is not { ObjectId: > 0, Category: CombatEntityCategory.Hostile, IsHostile: true, IsDead: false,
                    IsCasting: true, CastActionId: > 0 and { } actionId,
                    CastRemainingMs: > ApplicationMarginMs and <= LeadMs and { } remaining })
                continue;
            var request = new MitigationRequest(enemy.ObjectId, actionId, now + remaining);
            if (earliest is { } best && (request.ImpactAtMs > best.ImpactAtMs
                || request.ImpactAtMs == best.ImpactAtMs && request.CasterObjectId >= best.CasterObjectId))
                continue;
            if (knownAoeActions.Contains(actionId) && !AlreadyRequested(request))
                earliest = request;
        }
        return earliest;
    }

    public static long Deadline(MitigationRequest request) => request.ImpactAtMs - ApplicationMarginMs;

    public void Record(MitigationRequest request, AttemptId? attempt, long now) =>
        _reactions.Add(new(request, attempt, attempt is null ? now + RetryDelayMs : long.MaxValue));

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

    private bool AlreadyRequested(MitigationRequest request)
    {
        foreach (var reaction in _reactions)
            if (reaction.Request.CasterObjectId == request.CasterObjectId
                && reaction.Request.EnemyActionId == request.EnemyActionId
                && Math.Abs(reaction.Request.ImpactAtMs - request.ImpactAtMs) <= ImpactToleranceMs)
                return true;
        return false;
    }

    // 用预计结束时间区分同一敌人连续读同一个技能；容忍采样时钟与读条读数的误差。
    private readonly record struct Reaction(MitigationRequest Request, AttemptId? Attempt, long RetryAtMs);
}
