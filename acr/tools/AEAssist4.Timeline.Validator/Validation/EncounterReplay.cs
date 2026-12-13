using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Validator.Generation.Encounter;

namespace AEAssist4.Timeline.Validator.Validation;

/// <summary>独立的击杀回放判据；只从日志取边界，绝不由待测轴补造事件。</summary>
public sealed record ReplayOracle(int EncounterId, string[] Fights, Dictionary<long, uint> DataIds, ReplayBoundary[] Boundaries,
    string[]? Holdout = null, string[]? Confirmation = null);

/// <summary>开场、指定读条，或该读条前某个演员最后一次不可选中。</summary>
public sealed record ReplayBoundary(string Phase, uint Cast = 0, long? Retirement = null, uint? Recovery = null);

/// <summary>首次进入时刻和当时的阶段时钟（恢复路径可以非零）。</summary>
public sealed record ReplayVisit(string Phase, long AtMs, long ElapsedMs);

/// <summary>同场日志中完整的期望/实际轨迹。</summary>
public sealed record ReplayResult(string Fight, ReplayVisit[] Expected, ReplayVisit[] Actual, bool Passed);

/// <summary>按原始时间戳将 NPC 读条边沿、HP 和可选中变化投影到真实阶段追踪器。</summary>
public static class EncounterReplay
{
    private const int ToleranceMs = 500;

    public static int Run(string encounterPath, string oraclePath, string cache, string? output, uint drop, string sampleSet)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(encounterPath));
        var schedule = TimelineScheduleReader.Read(document.RootElement.GetProperty("schedule"), encounterPath);
        var graph = schedule.PhaseGraph ?? throw new FormatException("Missing phase graph.");
        var oracle = EncounterAuthoringJson.Deserialize<ReplayOracle>(File.ReadAllText(oraclePath));
        var samples = sampleSet switch
        {
            "training" => oracle.Fights,
            "holdout" => oracle.Holdout,
            "confirmation" => oracle.Confirmation,
            _ => throw new FormatException("Expected --set training, holdout or confirmation."),
        };
        if (samples is not { Length: > 0 } || oracle.Fights is null
            || oracle.Fights.Concat(oracle.Holdout ?? []).Concat(oracle.Confirmation ?? []).GroupBy(k => k, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() != 1))
            throw new FormatException("Expected distinct replay samples.");
        var results = new List<ReplayResult>();
        foreach (var key in samples)
        {
            if (string.IsNullOrEmpty(key) || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                throw new FormatException("Invalid fight key.");
            using var stream = File.OpenRead(Path.Combine(cache, key + ".json"));
            var fight = JsonSerializer.Deserialize<FflogsCachedFightBundle>(stream) ?? throw new FormatException(key);
            if (key != $"{fight.ReportCode}_{fight.FightId}")
                throw new FormatException($"Mismatched cache: {key}");
            var result = Replay(graph, oracle, fight, drop);
            results.Add(result);
            Console.WriteLine($"{(result.Passed ? "PASS" : "FAIL")} {key}: {string.Join(" ", result.Actual.Select(v => $"{v.Phase}@{v.AtMs}"))}");
        }
        if (output is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, EncounterAuthoringJson.Serialize(results));
        }
        Console.WriteLine($"Passed {results.Count(r => r.Passed)}/{results.Count} fights ({sampleSet}), tolerance={ToleranceMs}ms");
        return results.All(r => r.Passed) ? 0 : 1;
    }

    public static ReplayResult Replay(TimelinePhaseGraph graph, ReplayOracle oracle, FflogsCachedFightBundle fight, uint drop = 0)
    {
        if (fight.EncounterId != oracle.EncounterId || !fight.Kill || fight.DurationMs <= 0
            || oracle.Boundaries is not { Length: > 1 } || oracle.Boundaries[0].Cast != 0 || oracle.DataIds is null)
            throw new FormatException("Invalid replay oracle or kill.");
        var actors = fight.Actors.Where(a => a.Type is "NPC" or "Boss" && a.Id > 0).ToDictionary(a => a.Id, a => a.GameId);
        var events = fight.Events.Where(e => e.Timestamp >= fight.StartTime && e.Timestamp <= fight.EndTime)
            .OrderBy(e => e.Timestamp).ToArray();
        var casts = events.Where(e => e.Type == "begincast" && actors.ContainsKey(e.SourceId ?? 0)).ToArray();
        var suppressed = drop == 0 ? null : casts.First(e => e.ResolvedAbilityId == drop);
        var expected = new List<ReplayVisit>();
        long previous = -1;
        foreach (var b in oracle.Boundaries)
        {
            var anchor = b.Cast == 0 ? null : casts.First(e => e.ResolvedAbilityId == b.Cast && e.Timestamp - fight.StartTime > previous);
            var t = anchor?.Timestamp ?? fight.StartTime;
            long elapsed = 0;
            if (b.Retirement is { } id)
                t = events.Last(e => e.Timestamp < t && e.Type == "targetabilityupdate" && e.Targetable == 0
                    && actors.GetValueOrDefault(e.TargetId ?? 0) == id).Timestamp;
            else if (anchor is not null && ReferenceEquals(anchor, suppressed) && b.Recovery is { } backup)
            {
                t = casts.First(e => e.Timestamp > anchor.Timestamp && e.ResolvedAbilityId == backup).Timestamp;
                elapsed = t - anchor.Timestamp;
            }
            if (t - fight.StartTime <= previous)
                throw new FormatException($"Out of order oracle boundary: {b.Phase}");
            previous = t - fight.StartTime;
            expected.Add(new(b.Phase, previous, elapsed));
        }

        var tracker = new EncounterPhaseTracker();
        tracker.SetGraph(graph);
        var actual = new List<ReplayVisit>();
        var entities = new Dictionary<(long Id, long Instance), EntitySnapshot>();
        Tick(0);
        long lastMs = 0;
        foreach (var group in events.GroupBy(e => e.Timestamp))
        {
            // 即便日志静默，宿主时钟仍在走。不要等到下一次施法才评估固定转场。
            var at = group.Key - fight.StartTime;
            while (at - lastMs > 100)
                Tick(lastMs += 100);
            var changed = false;
            foreach (var e in group)
            {
                var cast = e.Type == "begincast" && !ReferenceEquals(e, suppressed) ? e.ResolvedAbilityId : 0;
                changed |= Update(e.SourceId, e.SourceInstance, e.ResolvedSourceHp, e.ResolvedSourceMaxHp, null, cast);
                changed |= Update(e.TargetId, e.TargetInstance, e.ResolvedTargetHp, e.ResolvedTargetMaxHp,
                    e.Type == "targetabilityupdate" && e.Targetable.HasValue ? e.Targetable == 1 : null, 0);
            }
            if (changed)
                Tick(lastMs = at);
        }
        while (fight.DurationMs - lastMs > 100)
            Tick(lastMs += 100);
        Tick(fight.DurationMs);
        var passed = actual.Count == expected.Count && actual.Zip(expected).All(pair =>
            pair.First.Phase == pair.Second.Phase && Math.Abs(pair.First.AtMs - pair.Second.AtMs) <= ToleranceMs
            && Math.Abs(pair.First.ElapsedMs - pair.Second.ElapsedMs) <= ToleranceMs);
        return new($"{fight.ReportCode}:{fight.FightId}", [.. expected], [.. actual], passed);

        bool Update(long? id, long? instance, long? hp, long? max, bool? targetable, uint cast)
        {
            if (id is not { } actor || !actors.TryGetValue(actor, out var game))
                return false;
            var key = (actor, instance ?? 1);
            if (!entities.TryGetValue(key, out var s))
            {
                s = default(EntitySnapshot) with
                {
                    ObjectId = (ulong)entities.Count + 1, DataId = oracle.DataIds.GetValueOrDefault(game),
                    Category = CombatEntityCategory.Hostile, IsHostile = true, IsCasting = false,
                    IsBoss = oracle.DataIds.ContainsKey(game), IsDead = false, InCombat = true,
                };
            }
            if (hp is >= 0 && max is > 0 && hp <= max)
                s = s with { CurrentHp = checked((uint)hp), MaxHp = checked((uint)max) };
            if (targetable.HasValue)
                s = s with { IsTargetable = targetable };
            else if (s.IsTargetable is null && hp > 0)
                s = s with { IsTargetable = true };
            if (cast != 0)
                s = s with { IsCasting = true, CastActionId = cast };
            entities[key] = s;
            return true;
        }

        void Tick(long ms)
        {
            var frame = default(CombatFrame) with
            {
                Header = new CombatFrameHeader(ms + 1000, 1, 1),
                Encounter = new EncounterSnapshot(true, ms, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100),
                Entities = entities.Values.ToArray(),
            };
            var state = tracker.Tick(in frame);
            if (state.PhaseId is { } phase && (actual.Count == 0 || actual[^1].Phase != phase || state.TransitionCount >= actual.Count))
                actual.Add(new(phase, ms, state.PhaseElapsedMs));
            // 日志只能证明读条开始，不能把结算伪造成开始，也不能无限持有上次读条。
            foreach (var (key, s) in entities)
                if (s.IsCasting == true)
                    entities[key] = s with { IsCasting = false, CastActionId = null };
        }
    }
}
