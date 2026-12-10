using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Automation;

namespace AEAssist4.CombatRoutine;

// 调试 RPC 报告候选的触发依据；职业回调仍使用原有请求契约。
internal enum MitigationHintSource : byte { EnemyCast, DamageMarker, BossModRaidwide, BossModTankBuster }

// 候选保留已核验的目标、施法者以及用于去重的命中时间。
internal readonly record struct IncomingMitigation(MitigationRequest Request, MitigationHintSource Source);

// 从在线名单的读条和特效标记中选择团减及死刑候选，并跟踪提交与重试。
internal sealed class IncomingDamageMitigation(Func<IReadOnlySet<uint>?>? aoeActions, Func<IReadOnlySet<uint>?>? tankBusterActions,
    DamageMarkerTracker? damageMarkers)
{
    internal const long LeadMs = 3_000;
    internal const long PhantomLeadMs = 4_000;
    private const long ApplicationMarginMs = 650;
    private const long ImpactToleranceMs = 400;
    private const long RetryDelayMs = 250;
    private readonly List<Reaction> _reactions = [];

    public (IncomingMitigation? TankBuster, IncomingMitigation? Aoe, IncomingMitigation? AllyTankBuster) Find(
        in CombatFrame frame, bool allowAoe, bool allowTankBuster, bool includePartyTargets, long leadMs = LeadMs,
        long? raidwideAtMs = null, long? tankBusterAtMs = null)
    {
        if (frame.Encounter.InCombat != true)
        {
            Reset();
            return default;
        }
        if (!CanObserve(frame) || frame.Player.IsDead == true)
            return default;

        var now = frame.Header.SampledAtMs;
        for (var i = _reactions.Count - 1; i >= 0; i--)
        {
            var reaction = _reactions[i];
            if (now > reaction.Request.ImpactAtMs + ImpactToleranceMs || now >= reaction.RetryAtMs)
                _reactions.RemoveAt(i);
        }

        var canMitigateTankBuster = allowTankBuster && frame.Player.ObjectId > 0;
        var knownAoeActions = allowAoe ? aoeActions?.Invoke() : null;
        var knownTankBusters = canMitigateTankBuster ? tankBusterActions?.Invoke() : null;
        var partyMarker = allowAoe ? damageMarkers?.Party : null;
        var tankMarkers = canMitigateTankBuster && damageMarkers is not null ? damageMarkers.TankBusters : [];
        Span<bool> matchedTankMarkers = stackalloc bool[tankMarkers.Length];
        matchedTankMarkers.Clear();

        IncomingMitigation? earliestTankBuster = null;
        IncomingMitigation? earliestAllyTankBuster = null;
        IncomingMitigation? earliestAoe = null;
        var matchBmrBuster = canMitigateTankBuster && tankBusterAtMs is { } bmrImpact
            && bmrImpact - now > ApplicationMarginMs && bmrImpact - now <= leadMs;
        EntitySnapshot? matchingCast = null;
        var ambiguous = false;
        if (knownAoeActions is not null || knownTankBusters is not null || matchBmrBuster)
        {
            foreach (ref readonly var enemy in frame.Entities.Span)
            {
                if (enemy is not { ObjectId: > 0, Category: CombatEntityCategory.Hostile, IsHostile: true, IsDead: false,
                        IsCasting: true, CastActionId: > 0 and { } actionId,
                        CastRemainingMs: > ApplicationMarginMs and { } remaining } || remaining > leadMs)
                    continue;
                var request = new MitigationRequest(enemy.ObjectId, actionId, now + remaining);
                if (matchBmrBuster && SameImpact(request.ImpactAtMs, tankBusterAtMs!.Value))
                {
                    ambiguous |= matchingCast.HasValue;
                    matchingCast = enemy;
                }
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
                    Consider(buster, ref earliest, now);
                }
                if (knownAoeActions?.Contains(actionId) == true)
                    Consider(WithMatchingMarker(request, enemy.CastTargetObjectId, ref partyMarker), ref earliestAoe, now);
            }
        }
        for (var i = 0; i < tankMarkers.Length; i++)
        {
            if (matchedTankMarkers[i])
                continue;
            var marker = tankMarkers[i];
            if (marker.TargetObjectId == frame.Player.ObjectId)
                Consider(marker, ref earliestTankBuster, now);
            else if (includePartyTargets)
                Consider(marker, ref earliestAllyTankBuster, now);
        }
        if (partyMarker is { } party)
            Consider(party, ref earliestAoe, now);
        // 倒计时没有目标，也不能用仇恨目标代替。只接收同一时间唯一的敌方读条及其实际受击目标。
        if (!ambiguous && matchingCast is { CastTargetObjectId: > 0 and var bmrTarget,
                CastActionId: { } bmrAction, CastRemainingMs: { } bmrRemaining } caster
            && bmrTarget != caster.ObjectId && knownTankBusters?.Contains(bmrAction) != true
            && aoeActions?.Invoke()?.Contains(bmrAction) != true
            && (bmrTarget == frame.Player.ObjectId || includePartyTargets && DamageMarkerTracker.IsPartyRecipient(frame, bmrTarget)))
        {
            var buster = new MitigationRequest(caster.ObjectId, bmrAction, now + bmrRemaining) { TargetObjectId = bmrTarget };
            ref var earliest = ref (bmrTarget == frame.Player.ObjectId ? ref earliestTankBuster : ref earliestAllyTankBuster);
            if (earliest is not { } localBuster || localBuster.Request.TargetObjectId != bmrTarget
                || !SameImpact(buster.ImpactAtMs, localBuster.Request.ImpactAtMs))
                Consider(buster, ref earliest, now, MitigationHintSource.BossModTankBuster);
        }
        // BMR 只给出命中时间。相近的本地读条或标记保留其来源信息，供职业选择定向减伤。
        if (allowAoe && raidwideAtMs is { } impact && impact - now <= leadMs
            && (earliestAoe is not { } local || !SameImpact(impact, local.Request.ImpactAtMs)))
            Consider(new MitigationRequest(0, 0, impact), ref earliestAoe, now, MitigationHintSource.BossModRaidwide);
        return (earliestTankBuster, earliestAoe, earliestAllyTankBuster);
    }

    internal static bool CanObserve(in CombatFrame frame) =>
        frame.Encounter is { InCombat: true, IsPvp: false }
        && (frame.Encounter.DutyState == DutyState.InProgress
            || frame.Encounter.DutyState != DutyState.Complete && OccultCrescentActionRules.InOccultCrescent(frame.Header.TerritoryId));

    private void Consider(MitigationRequest candidate, ref IncomingMitigation? earliest, long now, MitigationHintSource? source = null)
    {
        if (Deadline(candidate) > now && IsEarlier(candidate, earliest?.Request) && !AlreadyRequested(candidate))
            earliest = new(candidate, source ?? (candidate.MarkerKind != DamageMarkerKind.None
                ? MitigationHintSource.DamageMarker : MitigationHintSource.EnemyCast));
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
        castTarget == marker.MarkerTargetObjectId && SameImpact(cast.ImpactAtMs, marker.ImpactAtMs);

    private static bool SameImpact(long first, long second) => Math.Abs(first - second) <= ImpactToleranceMs;

    private static MitigationRequest WithMarker(MitigationRequest cast, MitigationRequest marker) =>
        cast with { MarkerKind = marker.MarkerKind, MarkerTargetObjectId = marker.MarkerTargetObjectId };

    private static bool IsEarlier(MitigationRequest request, MitigationRequest? selected)
        => selected is not { } best || request.ImpactAtMs < best.ImpactAtMs
            || request.ImpactAtMs == best.ImpactAtMs && request.CasterObjectId != 0
                && (best.CasterObjectId == 0 || request.CasterObjectId < best.CasterObjectId);

    public static long Deadline(MitigationRequest request) => request.ImpactAtMs - ApplicationMarginMs;

    public void Record(MitigationRequest request, AttemptId? attempt, long now, bool isPreparation = false) =>
        _reactions.Add(new(request, attempt, attempt is null ? now + RetryDelayMs : long.MaxValue, isPreparation));

    public void Confirm(AttemptId attempt, long now)
    {
        for (var i = 0; i < _reactions.Count; i++)
        {
            var reaction = _reactions[i];
            // 客户端确认动作后，给状态下发留出短窗口，再允许作者判断下一步。
            if (reaction.IsPreparation && reaction.Attempt == attempt)
                _reactions[i] = reaction with { Attempt = null, RetryAtMs = now + RetryDelayMs };
        }
    }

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
            if (reaction.Request.TargetObjectId == request.TargetObjectId
                && SameImpact(reaction.Request.ImpactAtMs, request.ImpactAtMs)
                && (request.CasterObjectId != 0 && reaction.Request.CasterObjectId == request.CasterObjectId
                    && reaction.Request.EnemyActionId == request.EnemyActionId
                    || request.MarkerKind != DamageMarkerKind.None && reaction.Request.MarkerKind != DamageMarkerKind.None
                    || IsRaidwidePrediction(request) || IsRaidwidePrediction(reaction.Request)))
                return true;
        return false;
    }

    private static bool IsRaidwidePrediction(MitigationRequest request) =>
        request is { TargetObjectId: 0, CasterObjectId: 0, EnemyActionId: 0, MarkerKind: DamageMarkerKind.None };

    // 用预计结束时间区分同一敌人连续读同一个技能；容忍采样时钟与读条读数的误差。
    private readonly record struct Reaction(MitigationRequest Request, AttemptId? Attempt, long RetryAtMs, bool IsPreparation);
}
