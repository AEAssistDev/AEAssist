using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Data.Axes;

/// <summary>
/// 参考集 → v2 缓存的连接器。`reference-sequences.jsonl` 给 `(reportId, fightId)` 与诗人 actor；
/// 缓存按 `meta.json` 的 `(reportCode, fightId)` 递归索引。同一场可能有多份缓存（`v2-*` 的不同下载参数），
/// 用动作序列身份校验（≥99%）挑一份，不假设目录名可信。
/// </summary>
public static class BardAxesCorpus
{
    private const double MinimumIdentityHitRate = 0.99d;

    /// <summary>递归索引 `<corpus>/**/&lt;report&gt;/f&lt;fight&gt;/{meta,actors,events}`，键是 `report/fight`。</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> BuildIndex(string corpus)
    {
        if (!Directory.Exists(corpus))
            throw new InvalidDataException($"corpus directory not found: {corpus}");

        var entries = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var candidates = Directory
            .EnumerateFiles(corpus, "meta.json", SearchOption.AllDirectories)
            .OrderBy(path => Relative(corpus, path), StringComparer.Ordinal);
        foreach (var metaPath in candidates)
        {
            var directory = Path.GetDirectoryName(metaPath)!;
            if (!File.Exists(Path.Combine(directory, "events.jsonl"))
                || !File.Exists(Path.Combine(directory, "actors.json")))
            {
                continue;
            }

            var meta = ReadMeta(metaPath, Relative(corpus, metaPath));
            var key = Key(meta.ReportCode, meta.FightId);
            if (!entries.TryGetValue(key, out var list))
            {
                list = [];
                entries[key] = list;
            }

            list.Add(metaPath);
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var pair in entries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var sorted = pair.Value
                .OrderBy(path => Relative(corpus, path), StringComparer.Ordinal)
                .ToArray();
            result[pair.Key] = sorted;
        }

        return result;
    }

    /// <summary>读一个参考集，返回按 rank 排序的 20 份（或序列里实际条数）parse 输入。</summary>
    public static IReadOnlyList<BardAxesParseInput> LoadSet(
        string corpus,
        string set,
        IReadOnlyDictionary<string, IReadOnlyList<string>> index)
    {
        ArgumentNullException.ThrowIfNull(corpus);
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(index);

        var sequencesPath = Path.Combine(corpus, set, "reference-sequences.jsonl");
        if (!File.Exists(sequencesPath))
            throw new InvalidDataException($"reference sequences not found: {sequencesPath}");

        var sequences = ReadSequences(sequencesPath);
        if (sequences.Count == 0)
            throw new InvalidDataException($"{sequencesPath}: no parse rows.");

        var inputs = new List<BardAxesParseInput>(sequences.Count);
        foreach (var sequence in sequences)
        {
            var key = Key(sequence.ReportCode, sequence.FightId);
            if (!index.TryGetValue(key, out var candidates) || candidates.Count == 0)
            {
                throw new InvalidDataException(
                    $"{set}: no v2 cache under the data root for {key} (rank {sequence.Rank}).");
            }

            var selected = SelectCandidate(corpus, candidates, sequence, set);
            var directory = Path.GetDirectoryName(selected.MetaPath)!;
            var eventsPath = Path.Combine(directory, "events.jsonl");
            var events = BardAxesEventReader.Read(
                File.ReadAllLines(eventsPath),
                Relative(corpus, eventsPath));
            if (events.Count == 0)
                throw new InvalidDataException($"{Relative(corpus, eventsPath)}: no events.");

            var actorsPath = Path.Combine(directory, "actors.json");
            var actors = ReadActors(actorsPath, Relative(corpus, actorsPath));
            var seen = new HashSet<long>();
            foreach (var item in events)
            {
                if (item.SourceId is { } source && source > 0)
                    seen.Add(source);
                if (item.TargetId is { } target && target > 0)
                    seen.Add(target);
            }

            var declared = actors
                .Where(actor => string.Equals(actor.SubType, "Boss", StringComparison.Ordinal) && actor.Id > 0)
                .Select(actor => actor.Id)
                .Distinct()
                .Where(seen.Contains)
                .Order()
                .ToArray();
            var bossActors = declared;
            var bossActorSource = "actors.json";
            if (bossActors.Length == 0)
            {
                bossActors = events
                    .Where(item => string.Equals(item.Type, BardAxesEventType.Damage, StringComparison.Ordinal)
                        && item.SourceId == sequence.BardActorId
                        && item.TargetId is { } target
                        && target > 0
                        && target != sequence.BardActorId)
                    .Select(item => item.TargetId!.Value)
                    .Distinct()
                    .Order()
                    .ToArray();
                bossActorSource = "damage-targets";
            }

            if (bossActors.Length == 0)
            {
                throw new InvalidDataException(
                    $"{set} {key}: no Boss actor in actors.json and no hostile bard damage target.");
            }

            var hasCast = events.Any(item =>
                string.Equals(item.Type, BardAxesEventType.Cast, StringComparison.Ordinal)
                && item.SourceId == sequence.BardActorId);
            if (!hasCast)
                throw new InvalidDataException($"{set} {key}: bardActorId={sequence.BardActorId} has no cast event.");

            var duration = selected.Meta.DurationMs > 0
                ? selected.Meta.DurationMs
                : selected.Meta.EndTime - selected.Meta.StartTime;
            if (duration <= 0)
                throw new InvalidDataException($"{set} {key}: fight duration is not positive.");

            inputs.Add(new BardAxesParseInput(
                set,
                sequence.Rank,
                sequence.ReportCode,
                sequence.FightId,
                selected.Meta.StartTime,
                duration,
                sequence.BardActorId,
                bossActors,
                bossActorSource,
                events,
                Relative(corpus, directory),
                selected.IdentityHitRate,
                actors.Select(actor => new BardAxesActor(actor.Id, actor.Name, actor.SubType)).ToArray()));
        }

        return inputs
            .OrderBy(input => input.Rank)
            .ThenBy(input => input.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static Candidate SelectCandidate(
        string corpus,
        IReadOnlyList<string> candidates,
        SequenceRow sequence,
        string set)
    {
        Candidate? best = null;
        foreach (var metaPath in candidates)
        {
            var meta = ReadMeta(metaPath, Relative(corpus, metaPath));
            var startTime = meta.StartTime;
            var sequenceKeys = sequence.ActionKeys;
            var matched = new HashSet<(long Bucket, uint Ability)>();
            using (var reader = new StreamReader(Path.Combine(Path.GetDirectoryName(metaPath)!, "events.jsonl")))
            {
                while (reader.ReadLine() is { } line)
                {
                    if (line.Length == 0 || line.IndexOf("cast", StringComparison.Ordinal) < 0)
                        continue;
                    try
                    {
                        using var document = JsonDocument.Parse(line);
                        var root = document.RootElement;
                        if (!root.TryGetProperty("type", out var typeElement)
                            || typeElement.ValueKind != JsonValueKind.String
                            || !string.Equals(typeElement.GetString(), BardAxesEventType.Cast, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (!root.TryGetProperty("sourceID", out var sourceElement)
                            || sourceElement.ValueKind != JsonValueKind.Number
                            || !sourceElement.TryGetInt64(out var source)
                            || source != sequence.BardActorId)
                        {
                            continue;
                        }

                        if (!root.TryGetProperty("timestamp", out var timestampElement)
                            || timestampElement.ValueKind != JsonValueKind.Number
                            || !timestampElement.TryGetInt64(out var timestamp))
                        {
                            continue;
                        }

                        var ability = 0u;
                        if (root.TryGetProperty("ability", out var abilityElement)
                            && abilityElement.ValueKind == JsonValueKind.Object
                            && abilityElement.TryGetProperty("guid", out var guidElement)
                            && guidElement.ValueKind == JsonValueKind.Number
                            && guidElement.TryGetUInt32(out var guid))
                        {
                            ability = guid;
                        }

                        var key = (FloorDiv100(timestamp - startTime), ability);
                        if (sequenceKeys.Contains(key))
                            matched.Add(key);
                    }
                    catch (JsonException)
                    {
                        // 身份校验只读 cast 行；坏行由正式解码器在后面带行号报错。
                    }
                }
            }

            var hitRate = sequenceKeys.Count == 0 ? 0d : (double)matched.Count / sequenceKeys.Count;
            var candidate = new Candidate(
                metaPath,
                meta,
                hitRate,
                meta.BardActorId == sequence.BardActorId,
                Relative(corpus, Path.GetDirectoryName(metaPath)!));
            if (best is null || candidate.CompareTo(best.Value) < 0)
                best = candidate;
        }

        if (best is null)
            throw new InvalidDataException($"{set}: no candidate cache for {Key(sequence.ReportCode, sequence.FightId)}.");
        if (best.Value.IdentityHitRate < MinimumIdentityHitRate)
        {
            throw new InvalidDataException(FormattableString.Invariant(
                $"{set} {Key(sequence.ReportCode, sequence.FightId)}: no cached v2 dataset matches the reference sequence (best identity hit rate {best.Value.IdentityHitRate:0.####} from {best.Value.RelativePath})."));
        }

        return best.Value;
    }

    private static List<SequenceRow> ReadSequences(string path)
    {
        var rows = new List<SequenceRow>();
        var lines = File.ReadAllLines(path);
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"{path} line {index + 1}: row must be an object.");

                var reportCode = ReadString(root, "reportId")
                    ?? throw new InvalidDataException($"{path} line {index + 1}: missing reportId.");
                var fightId = ReadInt(root, "fightId")
                    ?? throw new InvalidDataException($"{path} line {index + 1}: missing fightId.");
                var bardActorId = ReadInt(root, "bardActorId")
                    ?? throw new InvalidDataException($"{path} line {index + 1}: missing bardActorId.");
                var rank = ReadInt(root, "rank") ?? 0;
                var keys = new HashSet<(long Bucket, uint Ability)>();
                if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
                {
                    foreach (var action in actions.EnumerateArray())
                    {
                        if (action.ValueKind != JsonValueKind.Object)
                            continue;
                        var kind = ReadString(action, "kind");
                        if (kind is not ("gcd" or "ogcd"))
                            continue;
                        if (!action.TryGetProperty("mapped", out var mapped)
                            || mapped.ValueKind != JsonValueKind.True)
                        {
                            continue;
                        }

                        var time = ReadLong(action, "t");
                        var ability = ReadUInt(action, "id");
                        if (time is { } at && ability is { } id)
                            keys.Add((FloorDiv100(at), id));
                    }
                }

                rows.Add(new SequenceRow(reportCode, fightId, bardActorId, rank, keys));
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{path} line {index + 1} is not valid JSON.", exception);
            }
        }

        return rows;
    }

    private static MetaRow ReadMeta(string path, string origin)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            var reportCode = ReadString(root, "reportCode")
                ?? throw new InvalidDataException($"{origin}: missing reportCode.");
            var fightId = ReadInt(root, "fightId")
                ?? throw new InvalidDataException($"{origin}: missing fightId.");
            var startTime = ReadLong(root, "startTime")
                ?? throw new InvalidDataException($"{origin}: missing startTime.");
            var endTime = ReadLong(root, "endTime") ?? 0;
            var duration = ReadLong(root, "durationMs") ?? 0;
            var bardActorId = ReadInt(root, "bardActorId") ?? 0;
            return new MetaRow(reportCode, fightId, startTime, endTime, duration, bardActorId);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{origin}: not valid JSON.", exception);
        }
    }

    private static List<ActorRow> ReadActors(string path, string origin)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"{origin}: root must be an array.");
            var actors = new List<ActorRow>();
            foreach (var actor in document.RootElement.EnumerateArray())
            {
                if (actor.ValueKind != JsonValueKind.Object)
                    continue;
                var id = ReadLong(actor, "id") ?? 0;
                var name = ReadString(actor, "name") ?? string.Empty;
                var subType = ReadString(actor, "subType") ?? string.Empty;
                actors.Add(new ActorRow(id, name, subType));
            }

            return actors;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{origin}: not valid JSON.", exception);
        }
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element)
            && element.ValueKind == JsonValueKind.String
                ? element.GetString()
                : null;

    private static int? ReadInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
            return null;
        return element.TryGetInt32(out var value) ? value : null;
    }

    private static long? ReadLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
            return null;
        return element.TryGetInt64(out var value) ? value : null;
    }

    private static uint? ReadUInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.Number)
            return null;
        return element.TryGetUInt32(out var value) ? value : null;
    }

    private static long FloorDiv100(long value) =>
        value >= 0 ? value / 100 : -((-value + 99) / 100);

    private static string Key(string reportCode, int fightId) =>
        reportCode + "/f" + fightId.ToString(CultureInfo.InvariantCulture);

    private static string Relative(string corpus, string path) =>
        Path.GetRelativePath(corpus, path).Replace('\\', '/');

    private sealed record SequenceRow(
        string ReportCode,
        int FightId,
        int BardActorId,
        int Rank,
        IReadOnlySet<(long Bucket, uint Ability)> ActionKeys);

    private sealed record MetaRow(
        string ReportCode,
        int FightId,
        long StartTime,
        long EndTime,
        long DurationMs,
        int BardActorId);

    private sealed record ActorRow(long Id, string Name, string SubType);

    private readonly record struct Candidate(
        string MetaPath,
        MetaRow Meta,
        double IdentityHitRate,
        bool MetaActorMatches,
        string RelativePath) : IComparable<Candidate>
    {
        public int CompareTo(Candidate other)
        {
            var rate = other.IdentityHitRate.CompareTo(IdentityHitRate);
            if (rate != 0)
                return rate;
            var meta = other.MetaActorMatches.CompareTo(MetaActorMatches);
            if (meta != 0)
                return meta;
            return string.CompareOrdinal(RelativePath, other.RelativePath);
        }
    }
}
