using System.Globalization;
using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Axes;

namespace AEAssist4.CombatRoutine.DataPipeline.Buffs;

/// <summary>
/// `data buffs`：从三个参考集的 v2 缓存重建队友 buff 与诗人自己 buff 的相位分布。
/// 只读缓存；不建世界、不改 `Schedules/`、不引用 Simulation。输出必须可复现：
/// 没有墙钟（`--generated-on` 必填）、没有随机、所有列表有序。
/// </summary>
public static class PartyBuffsCommand
{
    private const string DefaultCorpus = "artifacts/fflogs";
    private const string DefaultOut = "artifacts/reports/party-buffs";
    private const string SummarySchema = "brd-party-buffs-summary-v1";

    private static readonly string[] AllSets = ["reference", "reference-101", "reference-102"];

    private static readonly Dictionary<string, string> SetFights = new(StringComparer.Ordinal)
    {
        ["reference"] = "lindwurm",
        ["reference-101"] = "m1s",
        ["reference-102"] = "m2s",
    };

    /// <summary>参数在 `buffs` 之后（`Program.Main` 只剥掉 `data buffs` 两个词）。</summary>
    public static int Run(string[] args)
    {
        var selectedSets = new List<string>();
        var corpus = DefaultCorpus;
        var outDirectory = DefaultOut;
        string? generatedOn = null;
        string? fightOverride = null;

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

            if (TryValue(argument, "--generated-on", args, ref argumentIndex, out var generatedValue))
            {
                generatedOn = generatedValue;
                continue;
            }

            Console.Error.WriteLine($"unknown 'data buffs' option '{argument}'.");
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

        var rows = new List<PartyBuffsSummaryRow>();
        var writtenFights = new HashSet<string>(StringComparer.Ordinal);
        foreach (var set in selectedSets)
        {
            var fight = fightOverride ?? SetFights[set];
            if (!writtenFights.Add(fight))
            {
                Console.Error.WriteLine($"fight '{fight}' was already written by another set in this run.");
                return 2;
            }

            PartyBuffsReport report;
            try
            {
                var parses = BardAxesCorpus.LoadSet(corpus, set, index);
                report = PartyBuffsAnalyzer.Analyze(parses, fight, set, generatedOn);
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
            PrintReport(report);
        }

        var summary = new PartyBuffsSummaryReport(SummarySchema, generatedOn, rows);
        try
        {
            WriteJson(Path.Combine(outDirectory, "summary.json"), summary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"could not write summary: {exception.Message}");
            return 2;
        }

        var belowMin = rows.Sum(row => row.BelowMinSamples.Count);
        Console.WriteLine(FormattableString.Invariant(
            $"buffs summary: reports={rows.Count} below-min-samples={belowMin} out={NormalizePath(outDirectory)}"));
        return 0;
    }

    private static PartyBuffsSummaryRow Summarize(PartyBuffsReport report)
    {
        var belowMin = report.Warnings
            .Where(warning => string.Equals(warning.Code, "below-min-samples", StringComparison.Ordinal))
            .Select(warning => new PartyBuffSummaryWarning(
                warning.StatusId, warning.Name, warning.Section, warning.N))
            .ToArray();
        return new PartyBuffsSummaryRow(
            report.Set,
            report.Fight,
            report.Parses.N,
            report.TeammateBuffs.Count,
            report.OwnBuffs.Count,
            report.UnknownSources.Count,
            report.TeammateBuffs.Sum(row => row.Applications),
            report.OwnBuffs.Sum(row => row.Applications),
            belowMin);
    }

    private static void PrintReport(PartyBuffsReport report)
    {
        Console.WriteLine(FormattableString.Invariant(
            $"buffs {report.Set}/{report.Fight}: parses={report.Parses.N} teammate={report.TeammateBuffs.Count} own={report.OwnBuffs.Count} unknown-sources={report.UnknownSources.Count} below-min={report.Warnings.Count(warning => string.Equals(warning.Code, "below-min-samples", StringComparison.Ordinal))}"));

        foreach (var row in report.TeammateBuffs)
            PrintRow(row);
        foreach (var row in report.OwnBuffs)
            PrintRow(row);

        foreach (var source in report.UnknownSources)
        {
            Console.WriteLine(FormattableString.Invariant(
                $"  unknown source {source.SourceId} \"{source.Name}\" subType=\"{source.SubType}\" reason={source.Reason} applications={source.Applications} statuses={source.Statuses.Count} parses={source.ParseIds.Count}"));
        }
    }

    private static void PrintRow(PartyBuffStatusReport row)
    {
        Console.WriteLine(FormattableString.Invariant(
            $"  {row.Section} {row.StatusId} \"{row.Name}\" n={row.FirstStarts.N} p25={Format(row.FirstStarts.P25)} p50={Format(row.FirstStarts.P50)} p75={Format(row.FirstStarts.P75)} all-n={row.AllStarts.N} dur-p50={Format(row.Durations.P50)} missing-remove={row.Durations.MissingRemove} applications={row.Applications} parses={row.Parses} party-wide={row.PartyWide}{FormatWarning(row.SampleWarning)}"));
    }

    private static string Format(long? value) =>
        value is { } milliseconds ? milliseconds.ToString(CultureInfo.InvariantCulture) + "ms" : "n/a";

    private static string FormatWarning(string warning) =>
        warning.Length == 0 ? string.Empty : " warning=" + warning;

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
