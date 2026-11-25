using System.Runtime.InteropServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatRoutine;

// 把有界的原生特效观察变成当前副本可用的减伤事实。
internal sealed class DamageMarkerTracker(IMemApiDamageVfx source, Func<string, DamageMarkerKind> classify)
{
    // 名单只提供路径前缀。给没有读条的标记短暂反应时间，并让调度器在第一个可用窗口尝试减伤。
    internal const long EstimatedLeadMs = 3_000;
    private const long SameWaveToleranceMs = 400;
    private readonly List<MitigationRequest> _tankBusters = new(8);
    private (ulong Runtime, uint Territory, ulong Player, JobId? Job)? _scope;
    public MitigationRequest? Party { get; private set; }
    public ReadOnlySpan<MitigationRequest> TankBusters => CollectionsMarshal.AsSpan(_tankBusters);

    public void Observe(in CombatFrame frame, bool active)
    {
        if (!active || frame.Encounter is not { InCombat: true, DutyState: DutyState.InProgress, IsPvp: false }
            || frame.Player is not { ObjectId: > 0, IsDead: false })
        {
            Reset();
            return;
        }

        var scope = (frame.Header.RuntimeSessionId, frame.Header.TerritoryId, frame.Player.ObjectId, frame.Player.JobId);
        if (_scope != scope)
        {
            Reset();
            _scope = scope;
            source.SetCaptureActive(true);
        }

        var now = frame.Header.SampledAtMs;
        if (Party is { } party && (party.ImpactAtMs <= now || !IsPartyRecipient(frame, party.MarkerTargetObjectId)
                && !IsHostileRecipient(frame, party.MarkerTargetObjectId)))
            Party = null;
        for (var i = _tankBusters.Count - 1; i >= 0; i--)
        {
            var marker = _tankBusters[i];
            if (marker.ImpactAtMs <= now || !IsPartyRecipient(frame, marker.TargetObjectId))
                _tankBusters.RemoveAt(i);
        }

        while (source.TryRead(out var observation))
        {
            if (observation.ObservedAtMs > now || now - observation.ObservedAtMs >= EstimatedLeadMs)
                continue;
            var kind = classify(observation.Path);
            if (kind == DamageMarkerKind.None)
                continue;

            var target = observation.TargetObjectId;
            var request = new MitigationRequest(0, 0, observation.ObservedAtMs + EstimatedLeadMs)
            {
                MarkerKind = kind,
                MarkerTargetObjectId = target
            };
            if (kind == DamageMarkerKind.TankBuster)
            {
                if (frame.Player.Role == JobRole.Tank && IsPartyRecipient(frame, target))
                    ObserveTankBuster(request with { TargetObjectId = target });
            }
            else if (IsPartyRecipient(frame, target) || IsHostileRecipient(frame, target))
            {
                Party = MergeWave(Party, request);
            }
        }
    }

    public void Reset()
    {
        if (_scope.HasValue)
            source.SetCaptureActive(false);
        _scope = null;
        Party = null;
        _tankBusters.Clear();
    }

    private void ObserveTankBuster(MitigationRequest request)
    {
        for (var i = 0; i < _tankBusters.Count; i++)
        {
            if (_tankBusters[i].TargetObjectId != request.TargetObjectId)
                continue;
            _tankBusters[i] = MergeWave(_tankBusters[i], request);
            return;
        }
        _tankBusters.Add(request);
    }

    private static MitigationRequest MergeWave(MitigationRequest? current, MitigationRequest next)
    {
        if (current is not { } previous || next.ImpactAtMs - previous.ImpactAtMs > SameWaveToleranceMs)
            return next;
        // 同一波分散可能给多个队友挂标记。连续分摊比同批的普通标记更具体。
        return next.MarkerKind == DamageMarkerKind.MultiHitStack && previous.MarkerKind != DamageMarkerKind.MultiHitStack
            ? next with { ImpactAtMs = previous.ImpactAtMs }
            : previous;
    }

    internal static bool IsPartyRecipient(in CombatFrame frame, ulong target)
    {
        if (target == 0)
            return false;
        if (target == frame.Player.ObjectId)
            return true;
        foreach (ref readonly var member in frame.Party.Span)
            if (member.ObjectId == target && member.IsDead == false)
                return true;
        return false;
    }

    private static bool IsHostileRecipient(in CombatFrame frame, ulong target) =>
        TargetSelection.TryFindEntity(frame, target, out var entity)
        && entity is { Category: CombatEntityCategory.Hostile, IsHostile: true, IsDead: false };
}
