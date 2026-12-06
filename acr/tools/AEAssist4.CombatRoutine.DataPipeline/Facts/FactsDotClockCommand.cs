using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Facts;

/// <summary>`data facts`：扫描 v2 缓存，核对 DoT 是否共用一条全局 3 秒跳伤钟，写机读报告；只读缓存，不建世界、不引用 Simulation / BardAI。</summary>
public static class FactsDotClockCommand
{
    private const string DefaultCorpus = "artifacts/fflogs";
    private const string DefaultReport = "artifacts/reports/data/facts-dot-clock.json";

    /// <summary>参数在 `facts` 之后（`Program.Main` 只剥掉 `data facts` 两个词）。</summary>
    public static int Run(string[] args)
    {
        var corpus = DefaultCorpus;
        var reportPath = DefaultReport;
        int? fightFilter = null;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (DataCli.TryValue(argument, "--corpus", args, ref index, out var corpusValue))
            {
                corpus = corpusValue;
                continue;
            }

            if (DataCli.TryValue(argument, "--report", args, ref index, out var reportValue))
            {
                reportPath = reportValue;
                continue;
            }

            if (argument.StartsWith("--fight=", StringComparison.Ordinal))
            {
                if (!int.TryParse(argument["--fight=".Length..], out var fight) || fight <= 0)
                {
                    Console.Error.WriteLine("--fight needs a positive fight id.");
                    return 2;
                }

                fightFilter = fight;
                continue;
            }

            Console.Error.WriteLine($"unknown 'data facts' option '{argument}'.");
            return 2;
        }

        if (!Directory.Exists(corpus))
        {
            Console.Error.WriteLine($"corpus directory not found: {corpus}");
            return 2;
        }

        IReadOnlyList<MetaEntry> metaEntries;
        try
        {
            metaEntries = DiscoverMetaEntries(corpus, fightFilter);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (metaEntries.Count == 0)
        {
            Console.Error.WriteLine($"no usable v2 cache found under {corpus}.");
            return 1;
        }

        // 单遍 meta.json 已收集全部窗口与 actor 信息；events.jsonl 交由分析器按 parse 并行流式读取（无 ReadAllLines LOH 分配）。
        var parses = new List<FactsParseInput>(metaEntries.Count);
        foreach (var entry in metaEntries)
        {
            parses.Add(new FactsParseInput(
                entry.ReportCode,
                entry.FightId,
                entry.StartTime,
                entry.EndTime,
                entry.BardActorId,
                [])
            {
                EventsPath = Path.Combine(entry.Directory, "events.jsonl"),
            });
        }

        FactsDotClockReport report;
        try
        {
            report = FactsDotClockAnalyzer.Analyze(parses, corpus);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException)
        {
            Console.Error.WriteLine($"could not read events: {exception.Message}");
            return 2;
        }
        try
        {
            WriteReport(reportPath, report);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"could not write report {reportPath}: {exception.Message}");
            return 2;
        }

        Console.WriteLine(
            $"facts dot-clock: parses={report.Parses} applications={report.Applications} "
            + $"shared-ticks={report.SharedTickTimestamps}/{report.UniqueTickTimestamps} "
            + $"counterexamples={report.Counterexamples.Count} conclusion={report.Conclusion}");
        Console.WriteLine($"report: {reportPath}");
        return 0;
    }

    /// <summary>单遍扫描解析出的一条 `meta.json` 元数据。</summary>
    internal readonly record struct MetaEntry(
        string MetaPath,
        string Directory,
        string ReportCode,
        int FightId,
        long StartTime,
        long EndTime,
        int BardActorId);

    /// <summary>递归找 `&lt;report&gt;/f&lt;fight&gt;/{meta,actors,events}`，按 `(report, fight)` 去重后排序。</summary>
    internal static IReadOnlyList<string> DiscoverMetaFiles(string corpus, int? fightFilter)
    {
        var entries = DiscoverMetaEntries(corpus, fightFilter);
        var files = new string[entries.Count];
        for (var i = 0; i < entries.Count; i++)
            files[i] = entries[i].MetaPath;
        return files;
    }

    /// <summary>单遍递归发现并并行解析 `meta.json`，主线程按 `(report, fight)` 去重排序，消除重复读盘。</summary>
    internal static IReadOnlyList<MetaEntry> DiscoverMetaEntries(string corpus, int? fightFilter)
    {
        var candidates = Directory
            .EnumerateFiles(corpus, "meta.json", SearchOption.AllDirectories)
            .OrderBy(path => CorpusRelative(corpus, path), StringComparer.Ordinal)
            .Where(static metaPath =>
            {
                var directory = Path.GetDirectoryName(metaPath)!;
                return File.Exists(Path.Combine(directory, "events.jsonl"))
                    && File.Exists(Path.Combine(directory, "actors.json"));
            })
            .ToArray();

        var parsed = new (MetaEntry Entry, Exception? Error)[candidates.Length];
        if (candidates.Length > 1)
        {
            Parallel.For(
                0,
                candidates.Length,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, candidates.Length) },
                i =>
                {
                    try
                    {
                        parsed[i] = (ParseMetaEntry(corpus, candidates[i]), null);
                    }
                    catch (Exception exception)
                    {
                        parsed[i] = (default, exception);
                    }
                });
        }
        else if (candidates.Length == 1)
        {
            parsed[0] = (ParseMetaEntry(corpus, candidates[0]), null);
        }

        var byKey = new SortedDictionary<(string Report, int Fight), MetaEntry>(
            Comparer<(string Report, int Fight)>.Create(static (left, right) =>
            {
                var report = string.CompareOrdinal(left.Report, right.Report);
                return report != 0 ? report : left.Fight.CompareTo(right.Fight);
            }));

        for (var i = 0; i < parsed.Length; i++)
        {
            if (parsed[i].Error is { } error)
                ExceptionDispatchInfo.Capture(error).Throw();

            var entry = parsed[i].Entry;
            if (fightFilter is { } filter && entry.FightId != filter)
                continue;

            // 同一场可能在 v2/、v2-101-aX/、v2-www/ 各一份；排序后第一份胜出。
            byKey.TryAdd((entry.ReportCode, entry.FightId), entry);
        }

        return byKey.Values.ToArray();
    }

    private static MetaEntry ParseMetaEntry(string corpus, string metaPath)
    {
        var directory = Path.GetDirectoryName(metaPath)!;
        using var document = JsonDocument.Parse(File.ReadAllText(metaPath));
        var root = document.RootElement;
        var reportCode = root.TryGetProperty("reportCode", out var reportElement)
            ? reportElement.GetString()
            : null;
        var fightId = root.TryGetProperty("fightId", out var fightElement)
            && fightElement.ValueKind == JsonValueKind.Number
            && fightElement.TryGetInt32(out var parsedFight)
                ? parsedFight
                : 0;
        if (string.IsNullOrWhiteSpace(reportCode) || fightId <= 0)
            throw new InvalidDataException($"malformed meta.json: {CorpusRelative(corpus, metaPath)}");
        var startTime = root.TryGetProperty("startTime", out var startElement)
            && startElement.ValueKind == JsonValueKind.Number
            && startElement.TryGetInt64(out var parsedStart)
                ? parsedStart
                : 0;
        var endTime = root.TryGetProperty("endTime", out var endElement)
            && endElement.ValueKind == JsonValueKind.Number
            && endElement.TryGetInt64(out var parsedEnd)
                ? parsedEnd
                : 0;
        var bardActorId = root.TryGetProperty("bardActorId", out var bardElement)
            && bardElement.ValueKind == JsonValueKind.Number
            && bardElement.TryGetInt32(out var parsedBard)
                ? parsedBard
                : 0;

        return new MetaEntry(metaPath, directory, reportCode, fightId, startTime, endTime, bardActorId);
    }

    private static void WriteReport(string path, FactsDotClockReport report)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(report, ReportJsonOptions);
        File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static string CorpusRelative(string corpus, string path) =>
        Path.GetRelativePath(corpus, path).Replace('\\', '/');
}
