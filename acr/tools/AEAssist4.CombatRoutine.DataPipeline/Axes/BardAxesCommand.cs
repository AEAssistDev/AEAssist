using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Axes;

/// <summary>
/// `data axes`：从参考集的 20 份 v2 缓存算逐秒机器共识轴，与人工轴 / 单 parse 草稿对比并判门。
/// 只读缓存与时间轴文件；不建世界、不引用 Simulation。输出必须可复现：没有墙钟、没有随机、所有列表有序。
/// </summary>
public static class BardAxesCommand
{
    private const string DefaultCorpus = "artifacts/fflogs";
    // 宿主轴文件随构建期复制进输出的 `host-fixtures/`；不再指向宿主源码目录。
    private static string DefaultSchedules => Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");
    private const string DefaultOut = "artifacts/reports/axes";
    private const string SummarySchema = "brd-axes-summary-v1";

    private static readonly string[] AllSets = ["reference", "reference-101", "reference-102"];

    private static readonly Dictionary<string, string> SetFights = new(StringComparer.Ordinal)
    {
        ["reference"] = "lindwurm",
        ["reference-101"] = "m1s",
        ["reference-102"] = "m2s",
    };

    /// <summary>参数在 `axes` 之后（`Program.Main` 只剥掉 `data axes` 两个词）。</summary>
    public static int Run(string[] args)
    {
        var selectedSets = new List<string>();
        var corpus = DefaultCorpus;
        var schedules = DefaultSchedules;
        var outDirectory = DefaultOut;
        string? generatedOn = null;
        string? fightOverride = null;
        var confidence = BardAxesAnalyzer.DefaultConfidence;

        for (var argumentIndex = 0; argumentIndex < args.Length; argumentIndex++)
        {
            var argument = args[argumentIndex];
            if (TryValue(argument, "--set", args, ref argumentIndex, out var setValue))
            {
                var items = setValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (items.Length == 0)
                {
                    Console.Error.WriteLine("--set needs at least one of reference|reference-101|reference-102.");
                    return 2;
                }

                foreach (var item in items)
                {
                    if (!SetFights.ContainsKey(item))
                    {
                        Console.Error.WriteLine($"unknown --set '{item}' (expected reference|reference-101|reference-102).");
                        return 2;
                    }

                    if (!selectedSets.Contains(item, StringComparer.Ordinal))
                        selectedSets.Add(item);
                }

                continue;
            }

            if (TryValue(argument, "--fight", args, ref argumentIndex, out var fightValue))
            {
                fightOverride = fightValue;
                continue;
            }

            if (TryValue(argument, "--out", args, ref argumentIndex, out var outValue))
            {
                outDirectory = outValue;
                continue;
            }

            if (TryValue(argument, "--corpus", args, ref argumentIndex, out var corpusValue))
            {
                corpus = corpusValue;
                continue;
            }

            if (TryValue(argument, "--schedules", args, ref argumentIndex, out var schedulesValue))
            {
                schedules = schedulesValue;
                continue;
            }

            if (TryValue(argument, "--generated-on", args, ref argumentIndex, out var generatedValue))
            {
                generatedOn = generatedValue;
                continue;
            }

            if (TryValue(argument, "--confidence", args, ref argumentIndex, out var confidenceValue))
            {
                if (!double.TryParse(confidenceValue, NumberStyles.Float, CultureInfo.InvariantCulture, out confidence)
                    || double.IsNaN(confidence)
                    || double.IsInfinity(confidence)
                    || confidence <= 0d
                    || confidence > 1d)
                {
                    Console.Error.WriteLine("--confidence needs a number in (0, 1].");
                    return 2;
                }

                continue;
            }

            Console.Error.WriteLine($"unknown 'data axes' option '{argument}'.");
            return 2;
        }

        if (generatedOn is null)
        {
            Console.Error.WriteLine("--generated-on=YYYY-MM-DD is required (this command never reads the wall clock).");
            return 2;
        }

        if (!DateOnly.TryParseExact(generatedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            Console.Error.WriteLine("--generated-on must be exactly YYYY-MM-DD.");
            return 2;
        }

        if (selectedSets.Count == 0)
            selectedSets.AddRange(AllSets);
        selectedSets.Sort(StringComparer.Ordinal);

        if (fightOverride is not null)
        {
            if (!SetFights.ContainsValue(fightOverride))
            {
                Console.Error.WriteLine($"unknown --fight '{fightOverride}' (expected lindwurm|m1s|m2s).");
                return 2;
            }

            if (selectedSets.Count != 1)
            {
                Console.Error.WriteLine("--fight requires a single --set (each set already maps to one fight).");
                return 2;
            }

            var expectedFight = SetFights[selectedSets[0]];
            if (!string.Equals(fightOverride, expectedFight, StringComparison.Ordinal))
            {
                Console.Error.WriteLine(
                    $"--fight '{fightOverride}' does not match set '{selectedSets[0]}' (expected '{expectedFight}').");
                return 2;
            }
        }

        if (!Directory.Exists(corpus))
        {
            Console.Error.WriteLine($"corpus directory not found: {corpus}");
            return 2;
        }

        if (!Directory.Exists(schedules))
        {
            Console.Error.WriteLine($"schedules directory not found: {schedules}");
            return 2;
        }

        IReadOnlyDictionary<string, IReadOnlyList<string>> index;
        try
        {
            index = BardAxesCorpus.BuildIndex(corpus);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException
            or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var rows = new List<BardAxesSummaryRow>();
        var writtenFights = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in selectedSets)
        {
            var fight = fightOverride ?? SetFights[set];
            if (!writtenFights.Add(fight))
            {
                Console.Error.WriteLine($"fight '{fight}' was already written by another set in this run.");
                return 2;
            }

            IReadOnlyList<BardAxesParseInput> parses;
            BardAxesReport report;
            try
            {
                parses = BardAxesCorpus.LoadSet(corpus, set, index);
                var manualPath = Path.Combine(schedules, fight + ".json");
                var manual = BardAxesScheduleReader.Read(manualPath, NormalizePath(manualPath));
                var draftPath = Path.Combine(corpus, "schedules", fight + "-draft.json");
                var draft = BardAxesScheduleReader.ReadDraftOrNull(draftPath, NormalizePath(draftPath));
                report = BardAxesAnalyzer.Analyze(
                    parses,
                    fight,
                    set,
                    generatedOn,
                    confidence,
                    manual,
                    draft);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException
                or UnauthorizedAccessException or ArgumentException or FormatException)
            {
                Console.Error.WriteLine(exception.Message);
                return 2;
            }

            try
            {
                WriteJson(Path.Combine(outDirectory, fight + ".json"), report);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"could not write report for {fight}: {exception.Message}");
                return 2;
            }

            rows.Add(Summarize(report));
            PrintReportLine(report);
        }

        var summary = new BardAxesSummaryReport(SummarySchema, generatedOn, rows);
        try
        {
            WriteJson(Path.Combine(outDirectory, "summary.json"), summary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"could not write summary: {exception.Message}");
            return 2;
        }

        var failed = rows.Any(row => row.ExitCode != 0);
        Console.WriteLine($"axes summary: reports={rows.Count} gate={(failed ? "fail" : "pass")} out={NormalizePath(outDirectory)}");
        return failed ? 1 : 0;
    }

    private static BardAxesSummaryRow Summarize(BardAxesReport report)
    {
        var unmatchedMachine = report.Comparison.Unmatched.Count(item =>
            string.Equals(item.Side, "machine", StringComparison.Ordinal));
        var unmatchedManual = report.Comparison.Unmatched.Count(item =>
            string.Equals(item.Side, "manual", StringComparison.Ordinal));
        var unresolved = report.Unresolved
            .Select(item => item.StartMs)
            .Distinct()
            .Count();
        return new BardAxesSummaryRow(
            report.Set,
            report.Fight,
            report.Parses.N,
            report.Seconds.Count,
            report.Consensus.UntargetableWindows.Count,
            report.Consensus.TargetCountWindows.Count,
            report.Consensus.StopWindows.Count,
            report.Comparison.ManualUntargetableWindows.Count,
            report.Gate.MatchedWindows,
            report.Gate.MatchedWithinTolerance,
            unmatchedMachine,
            unmatchedManual,
            report.Gate.UnexplainedUnmatched,
            unresolved,
            report.Gate.Status,
            report.Gate.ExitCode);
    }

    private static void PrintReportLine(BardAxesReport report)
    {
        var unmatchedMachine = report.Comparison.Unmatched.Count(item =>
            string.Equals(item.Side, "machine", StringComparison.Ordinal));
        var unmatchedManual = report.Comparison.Unmatched.Count(item =>
            string.Equals(item.Side, "manual", StringComparison.Ordinal));
        var unresolved = report.Unresolved.Select(item => item.StartMs).Distinct().Count();
        Console.WriteLine(FormattableString.Invariant(
            $"axes {report.Set}/{report.Fight}: parses={report.Parses.N} seconds={report.Seconds.Count} untargetable={report.Consensus.UntargetableWindows.Count} matched={report.Gate.MatchedWithinTolerance}/{report.Gate.MatchedWindows} unmatched-machine={unmatchedMachine} unmatched-manual={unmatchedManual} unresolved={unresolved} gate={report.Gate.Status} draft={report.Gate.DraftStatus}"));
    }

    private static void WriteJson<T>(string path, T value)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(value, ReportJsonOptions);
        File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private static bool TryValue(string argument, string name, string[] args, ref int index, out string value)
    {
        if (argument.StartsWith(name + "=", StringComparison.Ordinal))
        {
            value = argument[(name.Length + 1)..];
            return true;
        }

        if (string.Equals(argument, name, StringComparison.Ordinal))
        {
            if (index + 1 >= args.Length)
            {
                value = string.Empty;
                return true;
            }

            value = args[++index];
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/');
}
