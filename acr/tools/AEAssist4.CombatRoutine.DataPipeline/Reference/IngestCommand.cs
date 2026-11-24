using System.Globalization;
using AEAssist4.CombatRoutine.DataPipeline.Cache;
using AEAssist4.CombatRoutine.DataPipeline.Facts;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// `data ingest`：把已下载好的 v2 缓存归一成 `<corpus>/<set>/reference-sequences.jsonl`；零网络、零凭据（下载器是 Trainer 的 `fflogs-v2-fetch`）。
/// 定位方式：`--report` 配 `--fight` 选一场，或 `--set` 读参考序列里的全部 parse 身份再逐份找缓存；
/// 两种都要求缓存目录里 `{meta,actors,events}` 三件齐全，缺一件就是坏数据。
/// 退出码：0 = 写出了序列文件；1 = 没有可归一的 parse；2 = 参数 / 数据形状错误。
/// </summary>
public static class IngestCommand
{
    /// <summary>`--corpus` 的默认值：v2 缓存的数据根。</summary>
    public const string DefaultCorpus = "artifacts/fflogs";

    /// <summary>`--facts` 的默认值：分类用的动作表。</summary>
    public const string DefaultFactsPath = FactsActionTable.DefaultPath;

    /// <summary>`Program.Main` 只剥掉 `data ingest` 两个词。</summary>
    public static int Run(string[] args)
    {
        var corpus = DefaultCorpus;
        var factsPath = DefaultFactsPath;
        var set = "reference";
        string? reportFilter = null;
        int? fightFilter = null;
        int? actorOverride = null;
        string? sequencePathOverride = null;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (DataCli.TryValue(argument, "--corpus", args, ref index, out var corpusValue))
            {
                corpus = corpusValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--facts", args, ref index, out var factsValue))
            {
                factsPath = factsValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--set", args, ref index, out var setValue))
            {
                set = setValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--report", args, ref index, out var reportValue))
            {
                reportFilter = reportValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--fight", args, ref index, out var fightValue))
            {
                if (!int.TryParse(fightValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fight)
                    || fight <= 0)
                {
                    return DataCli.Fail("--fight needs a positive fight id.");
                }

                fightFilter = fight;
                continue;
            }

            if (DataCli.TryValue(argument, "--actor", args, ref index, out var actorValue))
            {
                if (!int.TryParse(actorValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var actor)
                    || actor <= 0)
                {
                    return DataCli.Fail("--actor needs a positive actor id.");
                }

                actorOverride = actor;
                continue;
            }

            if (DataCli.TryValue(argument, "--out", args, ref index, out var outValue))
            {
                sequencePathOverride = outValue;
                continue;
            }

            return DataCli.Fail($"unknown 'data ingest' option '{argument}'.");
        }

        if (string.IsNullOrWhiteSpace(corpus))
            return DataCli.Fail("--corpus needs a directory.");
        if (string.IsNullOrWhiteSpace(set))
            return DataCli.Fail("--set needs a name.");
        if (reportFilter is { Length: 0 })
            return DataCli.Fail("--report needs a report code.");
        if (!Directory.Exists(corpus))
            return DataCli.Fail($"corpus directory not found: {corpus}");

        FactsActionTable table;
        try
        {
            table = FactsActionTable.Load(factsPath);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return DataCli.Fail($"could not read facts table: {exception.Message}");
        }

        IReadOnlyList<Target> targets;
        try
        {
            targets = ResolveTargets(corpus, set, reportFilter, fightFilter);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return DataCli.Fail(exception.Message);
        }

        if (targets.Count == 0)
        {
            Console.Error.WriteLine(
                $"no v2 cache under {corpus} matches the selection (report={reportFilter ?? "*"} "
                + $"fight={(fightFilter is { } fight ? fight.ToString(CultureInfo.InvariantCulture) : "*")}).");
            return 1;
        }

        var rows = new List<ReferenceSequenceRow>(targets.Count);
        foreach (var target in targets)
        {
            try
            {
                // 诗人身份以参考集那一行为准（缓存记的只是下载那次挑的谁）；`--actor` 压过参考集。
                var actor = actorOverride ?? target.ExpectedActor;
                rows.Add(ReferenceSequenceNormalizer.Normalize(target.Directory, table, actor));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException)
            {
                return DataCli.Fail($"could not normalize {Relative(corpus, target.Directory)}: {exception.Message}");
            }
        }

        var sequencePath = sequencePathOverride
            ?? Path.Combine(corpus, set, "reference-sequences.jsonl");
        try
        {
            ReferenceSequenceWriter.Write(sequencePath, rows);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return DataCli.Fail($"could not write {sequencePath}: {exception.Message}");
        }

        var actions = 0;
        var unmapped = 0;
        foreach (var row in rows)
        {
            actions += row.Actions.Count;
            foreach (var action in row.Actions)
            {
                if (!action.Mapped)
                    unmapped++;
            }
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"ingest: set={set} parses={rows.Count} actions={actions} unmapped={unmapped} "
            + $"facts={table.Count} factsHash={ShortHash(table.FactsHash)}"));
        Console.WriteLine($"sequences: {sequencePath}");
        return 0;
    }

    /// <summary>
    /// 选出要归一的缓存目录：给了 `--report` 就只找它（可配 `--fight`），否则按 `--set` 序列身份逐份找；
    /// 两种路径都按 `(report, fight)` 去重、按相对路径排序。返回的 <see cref="Target.ExpectedActor"/> 取自参考集那一行，`--report` 路径为 null。
    /// </summary>
    internal static IReadOnlyList<Target> ResolveTargets(
        string corpus,
        string set,
        string? reportFilter,
        int? fightFilter)
    {
        var index = ReferenceCorpusIndex.Build(corpus);
        var selected = new List<Target>();

        if (reportFilter is { Length: > 0 })
        {
            foreach (var key in index.Keys)
            {
                var (report, fight) = ReferenceCorpusIndex.Split(key);
                if (!string.Equals(report, reportFilter, StringComparison.Ordinal))
                    continue;
                if (fightFilter is { } filter && fight != filter)
                    continue;
                selected.Add(new Target(index[key][0], null));
            }

            return selected;
        }

        var sequencesPath = Path.Combine(corpus, set, "reference-sequences.jsonl");
        var sequences = FflogsReferenceSequences.Read(sequencesPath, sequencesPath);
        foreach (var sequence in sequences)
        {
            if (fightFilter is { } filter && sequence.FightId != filter)
                continue;
            var key = ReferenceCorpusIndex.Key(sequence.ReportCode, sequence.FightId);
            if (index.TryGetValue(key, out var candidates) && candidates.Count > 0)
                selected.Add(new Target(candidates[0], sequence.BardActorId));
        }

        return selected;
    }

    /// <summary>一份待归一的缓存目录，以及参考集里那一行声明的诗人（null = 参考集没说）。</summary>
    internal readonly record struct Target(string Directory, int? ExpectedActor);

    private static string ShortHash(string hash) =>
        hash.Length <= 12 ? hash : hash[..12];

    private static string Relative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace('\\', '/');
}
