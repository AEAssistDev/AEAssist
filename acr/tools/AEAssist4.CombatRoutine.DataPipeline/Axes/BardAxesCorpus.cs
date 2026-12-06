using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Cache;

namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// 参考集 → v2 缓存的连接器：`reference-sequences.jsonl` 给 `(reportId, fightId)` 与诗人 actor，缓存按 `meta.json` 的 `(reportCode, fightId)` 递归索引。
/// 同一场可能有多份缓存（`v2-*` 的不同下载参数），用动作序列身份校验（≥99%）挑一份，不假设目录名可信。
/// </summary>
public static class BardAxesCorpus
{
    private const double MinimumIdentityHitRate = 0.99d;

    /// <summary>递归索引 `<corpus>/**/&lt;report&gt;/f&lt;fight&gt;/{meta,actors,events}`，键是 `report/fight`。</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> BuildIndex(string corpus)
    {
        if (!Directory.Exists(corpus))
            throw new InvalidDataException($"corpus directory not found: {corpus}");

        var candidates = Directory
            .EnumerateFiles(corpus, "meta.json", SearchOption.AllDirectories)
            .OrderBy(path => Relative(corpus, path), StringComparer.Ordinal)
            .Where(static metaPath =>
            {
                var directory = Path.GetDirectoryName(metaPath)!;
                return File.Exists(Path.Combine(directory, "events.jsonl"))
                    && File.Exists(Path.Combine(directory, "actors.json"));
            })
            .ToArray();

        // 按下标并行解析 meta.json，主线程按有序结果合并，保证 100% 确定性。
        var parsed = new (string Key, string MetaPath, Exception? Error)[candidates.Length];
        if (candidates.Length > 1)
        {
            Parallel.For(
                0,
                candidates.Length,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, candidates.Length) },
                i =>
                {
                    var metaPath = candidates[i];
                    try
                    {
                        var meta = FflogsCacheReader.ReadMeta(metaPath, Relative(corpus, metaPath));
                        parsed[i] = (Key(meta.ReportCode, meta.FightId), metaPath, null);
                    }
                    catch (Exception exception)
                    {
                        parsed[i] = (string.Empty, metaPath, exception);
                    }
                });
        }
        else if (candidates.Length == 1)
        {
            var metaPath = candidates[0];
            var meta = FflogsCacheReader.ReadMeta(metaPath, Relative(corpus, metaPath));
            parsed[0] = (Key(meta.ReportCode, meta.FightId), metaPath, null);
        }

        var entries = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var i = 0; i < parsed.Length; i++)
        {
            if (parsed[i].Error is { } error)
                ExceptionDispatchInfo.Capture(error).Throw();

            var key = parsed[i].Key;
            if (!entries.TryGetValue(key, out var list))
            {
                list = [];
                entries[key] = list;
            }

            list.Add(parsed[i].MetaPath);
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

        var sequences = FflogsReferenceSequences.Read(sequencesPath, sequencesPath);
        if (sequences.Count == 0)
            throw new InvalidDataException($"{sequencesPath}: no parse rows.");

        // 预分配结果数组 + 按 parse 下标 Parallel.For 并行加载与单遍流式解码 + 主线程按序检查错误与合并。
        var loaded = new (BardAxesParseInput? Input, Exception? Error)[sequences.Count];
        if (sequences.Count == 1)
        {
            loaded[0] = (LoadSingleSequence(corpus, set, index, sequences[0]), null);
        }
        else
        {
            Parallel.For(
                0,
                sequences.Count,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, sequences.Count) },
                i =>
                {
                    try
                    {
                        loaded[i] = (LoadSingleSequence(corpus, set, index, sequences[i]), null);
                    }
                    catch (Exception exception)
                    {
                        loaded[i] = (null, exception);
                    }
                });
        }

        var inputs = new List<BardAxesParseInput>(sequences.Count);
        for (var i = 0; i < loaded.Length; i++)
        {
            if (loaded[i].Error is { } error)
                ExceptionDispatchInfo.Capture(error).Throw();
            inputs.Add(loaded[i].Input!);
        }

        return inputs
            .OrderBy(input => input.Rank)
            .ThenBy(input => input.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static BardAxesParseInput LoadSingleSequence(
        string corpus,
        string set,
        IReadOnlyDictionary<string, IReadOnlyList<string>> index,
        FflogsReferenceSequence sequence)
    {
        var key = Key(sequence.ReportCode, sequence.FightId);
        if (!index.TryGetValue(key, out var candidates) || candidates.Count == 0)
        {
            throw new InvalidDataException(
                $"{set}: no v2 cache under the data root for {key} (rank {sequence.Rank}).");
        }

        string directory;
        FflogsCacheMeta selectedMeta;
        double identityHitRate;
        IReadOnlyList<BardAxesEvent> events;

        if (candidates.Count == 1)
        {
            // 单候选（绝大多数情况）：meta.json 读一次，events.jsonl 单遍流式读取并同步计算身份命中率。
            var metaPath = candidates[0];
            selectedMeta = FflogsCacheReader.ReadMeta(metaPath, Relative(corpus, metaPath));
            directory = Path.GetDirectoryName(metaPath)!;
            var eventsPath = Path.Combine(directory, "events.jsonl");
            events = BardAxesEventReader.ReadFileWithIdentity(
                eventsPath,
                Relative(corpus, eventsPath),
                selectedMeta.StartTime,
                sequence.BardActorId,
                sequence.ActionKeys,
                out identityHitRate);
            if (identityHitRate < MinimumIdentityHitRate)
            {
                throw new InvalidDataException(FormattableString.Invariant(
                    $"{set} {key}: no cached v2 dataset matches the reference sequence (best identity hit rate {identityHitRate:0.####} from {Relative(corpus, directory)})."));
            }
        }
        else
        {
            var selected = SelectCandidate(corpus, candidates, sequence, set);
            selectedMeta = selected.Meta;
            identityHitRate = selected.IdentityHitRate;
            directory = Path.GetDirectoryName(selected.MetaPath)!;
            var eventsPath = Path.Combine(directory, "events.jsonl");
            events = BardAxesEventReader.Read(
                File.ReadLines(eventsPath),
                Relative(corpus, eventsPath));
        }

        if (events.Count == 0)
            throw new InvalidDataException($"{Relative(corpus, Path.Combine(directory, "events.jsonl"))}: no events.");

        var actorsPath = Path.Combine(directory, "actors.json");
        var actors = FflogsCacheReader.ReadActors(actorsPath, Relative(corpus, actorsPath));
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

        var duration = selectedMeta.DurationMs > 0
            ? selectedMeta.DurationMs
            : selectedMeta.EndTime - selectedMeta.StartTime;
        if (duration <= 0)
            throw new InvalidDataException($"{set} {key}: fight duration is not positive.");

        return new BardAxesParseInput(
            set,
            sequence.Rank,
            sequence.ReportCode,
            sequence.FightId,
            selectedMeta.StartTime,
            duration,
            sequence.BardActorId,
            bossActors,
            bossActorSource,
            events,
            Relative(corpus, directory),
            identityHitRate,
            actors.Select(actor => new BardAxesActor(actor.Id, actor.Name, actor.SubType)).ToArray());
    }

    private static Candidate SelectCandidate(
        string corpus,
        IReadOnlyList<string> candidates,
        FflogsReferenceSequence sequence,
        string set)
    {
        Candidate? best = null;
        foreach (var metaPath in candidates)
        {
            var meta = FflogsCacheReader.ReadMeta(metaPath, Relative(corpus, metaPath));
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

                        var key = (FflogsCacheJson.FloorDiv100(timestamp - startTime), ability);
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

    private static string Key(string reportCode, int fightId) =>
        reportCode + "/f" + fightId.ToString(CultureInfo.InvariantCulture);

    private static string Relative(string corpus, string path) =>
        Path.GetRelativePath(corpus, path).Replace('\\', '/');

    private readonly record struct Candidate(
        string MetaPath,
        FflogsCacheMeta Meta,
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
