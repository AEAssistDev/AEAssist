using System.Globalization;
using System.Text.Json;

namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// `data audit`：把参考集审计成一份冻结清单并发布到 `--out`。
/// 只读本地缓存；不联网、不读凭据、不写语料。缺 `--source-commit` / `--source-worktree` 会让
/// `source-provenance` 必守门禁失败——没记来源的清单不能当证据。
/// </summary>
public static class Top20AuditCommand
{
    private const string DefaultCorpus = "artifacts/fflogs";
    private const string DefaultOut = "artifacts/reports/data/top20-audit.json";

    /// <summary>参数在 `audit` 之后（`Program.Main` 只剥掉 `data audit` 两个词）。</summary>
    public static int Run(string[] args)
    {
        var corpus = DefaultCorpus;
        var outPath = DefaultOut;
        string? generatedOn = null;
        string? sourceCommit = null;
        var sourceWorktree = "unknown";
        string? schedules = null;
        var sets = new List<string>();

        for (var argumentIndex = 0; argumentIndex < args.Length; argumentIndex++)
        {
            var argument = args[argumentIndex];
            if (TryValue(argument, "--corpus", args, ref argumentIndex, out var corpusValue))
            {
                corpus = corpusValue;
                continue;
            }

            if (TryValue(argument, "--out", args, ref argumentIndex, out var outValue))
            {
                outPath = outValue;
                continue;
            }

            if (TryValue(argument, "--generated-on", args, ref argumentIndex, out var generatedValue))
            {
                generatedOn = generatedValue;
                continue;
            }

            if (TryValue(argument, "--source-commit", args, ref argumentIndex, out var commitValue))
            {
                sourceCommit = commitValue;
                continue;
            }

            if (TryValue(argument, "--source-worktree", args, ref argumentIndex, out var worktreeValue))
            {
                sourceWorktree = worktreeValue;
                continue;
            }

            if (TryValue(argument, "--schedules", args, ref argumentIndex, out var schedulesValue))
            {
                schedules = schedulesValue;
                continue;
            }

            if (TryValue(argument, "--set", args, ref argumentIndex, out var setValue))
            {
                var items = setValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (items.Length == 0)
                {
                    Console.Error.WriteLine("--set needs at least one declared set (reference|reference-101|reference-102).");
                    return 2;
                }

                foreach (var item in items)
                {
                    if (Top20Declarations.Find(item) is null)
                    {
                        Console.Error.WriteLine($"unknown --set '{item}' (expected reference|reference-101|reference-102).");
                        return 2;
                    }

                    if (!sets.Contains(item, StringComparer.Ordinal))
                        sets.Add(item);
                }

                continue;
            }

            Console.Error.WriteLine($"unknown 'data audit' option '{argument}'.");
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

        if (sourceWorktree is not ("clean" or "dirty" or "unknown"))
        {
            Console.Error.WriteLine("--source-worktree must be clean|dirty|unknown.");
            return 2;
        }

        if (!Directory.Exists(corpus))
        {
            Console.Error.WriteLine($"corpus directory not found: {corpus}");
            return 2;
        }

        if (schedules is not null && !Directory.Exists(schedules))
        {
            Console.Error.WriteLine($"schedules directory not found: {schedules}");
            return 2;
        }

        var corpusFull = Path.GetFullPath(corpus);
        var outFull = Path.GetFullPath(outPath);
        if (IsInside(corpusFull, outFull))
        {
            Console.Error.WriteLine($"--out must not point inside the corpus (would write into read-only input): {outPath}");
            return 2;
        }

        Top20AuditResult result;
        try
        {
            result = Top20Audit.Run(new Top20AuditRequest(
                Corpus: corpus,
                GeneratedOn: generatedOn,
                SourceCommit: sourceCommit,
                SourceWorktree: sourceWorktree,
                SchedulesDirectory: schedules,
                Sets: sets.Count == 0 ? null : sets));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException
            or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        Top20Manifest manifest;
        try
        {
            manifest = Top20ManifestWriter.Publish(result.Manifest, outFull);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"could not write manifest: {exception.Message}");
            return 2;
        }

        foreach (var gate in manifest.Gates)
            Console.WriteLine($"audit gate {gate.Id}: {gate.Status}{(gate.Required ? " (required)" : " (optional)")} - {gate.Detail}");

        var coverage = string.Join(
            ' ',
            manifest.Splits.CoverageBySet.Select(item => FormattableString.Invariant(
                $"{item.Set}=t{item.Train}/v{item.Validation}/c{item.Calibration}")));
        Console.WriteLine(FormattableString.Invariant(
            $"audit: rows={manifest.Counts.RowsIncluded} exclusions={manifest.Counts.RowsExcluded} reports={manifest.Counts.ReportClusters} players={manifest.Counts.PlayerClusters} splits={coverage} dataset={manifest.DatasetHash[..16]} out={NormalizePath(outFull)} exit={result.ExitCode}"));
        return result.ExitCode;
    }

    private static bool IsInside(string parent, string child)
    {
        if (string.Equals(parent, child, StringComparison.OrdinalIgnoreCase))
            return true;
        var prefix = parent.EndsWith(Path.DirectorySeparatorChar) ? parent : parent + Path.DirectorySeparatorChar;
        return child.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/');

    private static bool TryValue(string argument, string name, string[] args, ref int index, out string value)
    {
        value = string.Empty;
        if (argument.StartsWith(name + "=", StringComparison.Ordinal))
        {
            value = argument[(name.Length + 1)..];
            return true;
        }

        if (!string.Equals(argument, name, StringComparison.Ordinal))
            return false;

        if (index + 1 >= args.Length)
            return false;

        index++;
        value = args[index];
        return true;
    }
}
