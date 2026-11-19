using System.Globalization;
using AEAssist4.CombatRoutine.DataPipeline.Cache;
using AEAssist4.CombatRoutine.DataPipeline.Facts;

namespace AEAssist4.CombatRoutine.DataPipeline.Reference;

/// <summary>
/// `data ingest`：把已经下载好的 v2 缓存归一成 `<corpus>/<set>/reference-sequences.jsonl`。
///
/// <para>
/// 零网络、零凭据。下载器在 Trainer 的 `fflogs-v2-fetch`（它要 client id/secret、限流与重试）；
/// 这一步只做归一，"已有缓存重新归一"因此不需要带下载器的程序集，
/// 也不会出现两条各自限流的下载路径。
/// </para>
/// <para>
/// 定位方式：`--report=` 与 `--fight=` 选一场，或 `--set=` 读某一份参考集里的全部 parse 身份
/// 再逐份找缓存。两种都要求缓存目录里 `{meta,actors,events}` 三件齐全——缺一件就是坏数据，
/// 不跳过也不补空。
/// </para>
/// <para>
/// 退出码：0 = 写出了序列文件；1 = 没有可归一的 parse（语料为空或全被过滤）；2 = 参数 / 数据形状错误。
/// </para>
/// </summary>
public static class IngestCommand
{
    /// <summary>`--corpus` 的默认值：v2 缓存的数据根（与 `data facts` 同一个数）。</summary>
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
                // 诗人身份：参考集里的那一行说了算，缓存说的只是"下载那次挑的是谁"。
                // 批量重归一必须按参考集的身份走，否则"重新归一"会把同一场换成另一个诗人
                // （实测 `7wbB8qYNGMHTkWjx f30`：缓存 meta 写 9，参考集写 241，241 才是这份 parse 的诗人）。
                // 显式给了 `--actor` 就压过参考集；两边都没有才用缓存自己的。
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
    /// 选出要归一的缓存目录。`--report` 给了就只找它（可再配 `--fight`）；
    /// 没给就按 `--set` 里的序列身份逐份找。两种路径都按 `(report, fight)` 去重、相对路径排序后取胜者。
    ///
    /// <para>
    /// 返回的 <see cref="Target.ExpectedActor"/> 从参考集那一行取：批量重归一必须按参考集的身份
    /// 挑诗人，否则"重新归一"会悄悄换人（缓存里记的是下载那次挑的 actor，不一定就是榜上那份）。
    /// `--report` 路径没有参考行可依，此处为 null，由缓存自己的 `bardActorId` 决定。
    /// </para>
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
