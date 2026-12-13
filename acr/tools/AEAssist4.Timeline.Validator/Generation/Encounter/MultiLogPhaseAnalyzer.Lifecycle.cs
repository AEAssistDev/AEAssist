using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Timeline.Validator.Generation.Encounter;

// 独立保存每个演员实例的可选中边沿，避免以整场主目标代替当前阶段的目标。
public static partial class MultiLogPhaseAnalyzer
{
    private static List<EncounterTargetability> ExtractTargetability(FflogsCachedFightBundle fight)
    {
        var actors = fight.Actors.Where(a => a.Type is "NPC" or "Boss").ToDictionary(a => a.Id, a => a.GameId);
        var hp = new Dictionary<(long, long), (double Percent, long Time)>();
        var edges = new List<EncounterTargetability>();
        foreach (var e in fight.Events.OrderBy(e => e.Timestamp))
        {
            var at = e.Timestamp - fight.StartTime;
            if (at < 0 || at > fight.DurationMs)
                continue;
            Observe(e.SourceId, e.SourceInstance, e.ResolvedSourceHp, e.ResolvedSourceMaxHp, at);
            Observe(e.TargetId, e.TargetInstance, e.ResolvedTargetHp, e.ResolvedTargetMaxHp, at);
            if (e.Type != "targetabilityupdate" || e.Targetable is null || e.TargetId is not { } id || !actors.TryGetValue(id, out var game))
                continue;
            var instance = e.TargetInstance ?? 1;
            var known = hp.TryGetValue((id, instance), out var sample);
            edges.Add(new(game, id, instance, at, e.Targetable != 0, known ? sample.Percent : null, known ? at - sample.Time : null));
        }
        return edges;

        void Observe(long? id, long? instance, long? current, long? max, long at)
        {
            if (id.HasValue && current >= 0 && max > 0 && current <= max && actors.ContainsKey(id.Value))
                hp[(id.Value, instance ?? 1)] = (current.Value * 100.0 / max.Value, at);
        }
    }

    private static long ResolveRetirement(EncounterAnalysisFight fight, long gameId, long? before, long after)
    {
        // 同一实体可能在下一读条前已重新可选中（如 TOP 巨体欧米茄）。与回放判据一样，定位最后一次下降沿。
        var candidates = fight.Targetability?.Where(e => e.GameId == gameId && e.OffsetMs > after && e.OffsetMs < before).ToList();
        if (candidates?.LastOrDefault(e => !e.Targetable) is not { } edge)
            throw new InvalidOperationException($"Missing retirement of {gameId} in {fight.ReportCode}:{fight.FightId}; re-analyze the fight.");
        if (candidates.Any(e => e.ActorId != edge.ActorId || e.Instance != edge.Instance))
            throw new InvalidOperationException($"Ambiguous retirement of {gameId} in {fight.ReportCode}:{fight.FightId}.");
        return edge.OffsetMs;
    }

    private static IEnumerable<TimelineInterval> PhaseDowntime(EncounterAnalysisFight fight, EncounterPhaseSpecPhase phase, long start, long end)
    {
        if (phase.WindowGameIds is not { } ids)
            return phase.WindowGameId is { } single ? ActorDowntime(fight, single, start, end) : fight.DowntimeWindows;
        if (phase.WindowGameId.HasValue || ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Count)
            throw new InvalidOperationException($"Invalid window actors for '{phase.Id}'.");
        // 无可靠目标时不推断；多目标仅取所有指定演员都不可选中的交集。
        if (ids.Count == 0)
            return [];
        List<TimelineInterval> shared = [new(start, end)];
        foreach (var id in ids)
        {
            var down = ActorDowntime(fight, id, start, end);
            shared = (from a in shared from b in down
                      let left = Math.Max(a.StartMs, b.StartMs)
                      let right = Math.Min(a.EndMs, b.EndMs)
                      where left < right select new TimelineInterval(left, right)).ToList();
        }
        return shared;
    }

    private static IEnumerable<TimelineInterval> ActorDowntime(EncounterAnalysisFight fight, long gameId, long start, long end)
    {
        var edges = fight.Targetability?.Where(e => e.GameId == gameId).ToList();
        if (edges is not { Count: > 0 })
            throw new InvalidOperationException($"No targetability data for {gameId} in {fight.ReportCode}:{fight.FightId}.");
        if (edges.Where(e => e.OffsetMs < end).Select(e => (e.ActorId, e.Instance)).Distinct().Count() > 1)
            throw new InvalidOperationException($"Ambiguous targetability for {gameId} in {fight.ReportCode}:{fight.FightId}.");
        var intervals = new List<TimelineInterval>();
        // 首次边沿是可选中，说明之前尚未登场。转场内只在作者指定当前目标时推导停手。
        long? down = edges[0].Targetable ? 0 : null;
        foreach (var e in edges)
        {
            if (e.OffsetMs >= end)
                break;
            if (!e.Targetable)
                down ??= e.OffsetMs;
            else if (down.HasValue)
            {
                if (e.OffsetMs > start && e.OffsetMs > down.Value)
                    intervals.Add(new(down.Value, e.OffsetMs));
                down = null;
            }
        }
        if (down.HasValue && down < end)
            intervals.Add(new(down.Value, end));
        return intervals;
    }
}
