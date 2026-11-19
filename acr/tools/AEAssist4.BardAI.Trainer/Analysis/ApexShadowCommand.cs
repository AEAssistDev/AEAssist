using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex-shadow`：建可达状态离线表、影子运行、整场采纳对拍（研究工具，不进生产策略）。
///
/// <para>
/// 用法：<c>analyze apex-shadow --allow-research [--set=reference] [--landscape=auto] [--max-points=N]
/// [--prefix-ms=N] [--advance-slack-ms=N] [--max-replays=N] [--threads=N] [--no-verify-full]
/// [--table=path] [--out=path] [--md=path]</c>。
/// </para>
/// <para>
/// 退出码：参数错误 / 基线不确定 / 数据缺失 / 自检失败 → 2；否则 0。
/// </para>
/// </summary>
internal static class ApexShadowCommand
{
    /// <summary>表文件默认落盘位置（也是报告里记的路径）。</summary>
    public const string DefaultTablePath = "artifacts/reports/analysis/apex-table.json";

    private const string DefaultReportPath = "artifacts/reports/analysis/apex-shadow.json";
    private const string DefaultMarkdownPath = "artifacts/analysis/apex-shadow.md";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "analyze"，args[1] = "apex-shadow"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        ApexShadowOptions options;
        try
        {
            options = Parse(args);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (!options.AllowResearch)
        {
            Console.Error.WriteLine(
                "analyze apex-shadow rebuilds the offline table and replays every fight several times; "
                + "it is research-only; pass --allow-research.");
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        ApexShadowReport report;
        try
        {
            report = new ApexShadowExperiment(options, Console.WriteLine).Run();
        }
        catch (AggregateException exception) when (exception.InnerExceptions.Count > 0)
        {
            Console.Error.WriteLine(exception.InnerExceptions[0].Message);
            return 2;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or InvalidOperationException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            var jsonPath = RepositoryPath.Resolve(options.OutputPath, DefaultReportPath);
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, JsonOptions));
            ApexShadowMarkdown.Write(report, options.MarkdownPath);
            Print(report, jsonPath, RepositoryPath.Resolve(options.MarkdownPath, DefaultMarkdownPath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        return 0;
    }

    // 参数解析：与 `analyze apex` 同名同义，另加 --table；未知选项直接报错。
    // `internal`：测试要按真实参数面断言默认值与拒绝面，但不跑世界。
    internal static ApexShadowOptions Parse(string[] args)
    {
        var options = new ApexShadowOptions { AllowResearch = false };
        for (var index = 2; index < args.Length; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"unexpected argument '{argument}'.");
            var separator = argument.IndexOf('=');
            var key = separator < 0 ? argument[2..] : argument[2..separator];
            var inline = separator < 0 ? null : argument[(separator + 1)..];
            switch (key)
            {
                case "allow-research":
                    options.AllowResearch = true;
                    break;
                case "set":
                case "sets":
                    options.Sets = SplitList(Value(args, ref index, key, inline));
                    break;
                case "landscape":
                    options.Landscape = Value(args, ref index, key, inline);
                    break;
                case "max-points":
                    options.MaxPointsPerSet = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "prefix-ms":
                    options.PrefixMs = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "advance-slack-ms":
                    options.AdvanceSlackMs = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "max-replays":
                    options.MaxReplays = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "threads":
                    options.Threads = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "verify-full":
                    options.VerifyFullLength = true;
                    break;
                case "no-verify-full":
                    options.VerifyFullLength = false;
                    break;
                case "table":
                    options.TablePath = Value(args, ref index, key, inline);
                    break;
                case "out":
                    options.OutputPath = Value(args, ref index, key, inline);
                    break;
                case "md":
                    options.MarkdownPath = Value(args, ref index, key, inline);
                    break;
                default:
                    throw new ArgumentException($"Unknown option '--{key}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(options.Landscape))
            throw new ArgumentException("--landscape must not be empty.");
        if (options.Sets.Length == 0)
            throw new ArgumentException("--set must name at least one set.");
        if (string.IsNullOrWhiteSpace(options.TablePath))
            throw new ArgumentException("--table must not be empty.");
        return options;
    }

    // 取选项值：有内联值就用内联，否则吃下一个参数。
    private static string Value(string[] args, ref int index, string key, string? inline)
    {
        if (inline is not null)
            return inline;
        if (index + 1 >= args.Length)
            throw new ArgumentException($"--{key} requires a value.");
        return args[++index];
    }

    // 逗号或分号分隔的集名列表。
    private static string[] SplitList(string value)
    {
        var sets = value
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return sets;
    }

    // 正整数。
    private static int Positive(string value, string key)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            throw new ArgumentException($"--{key} must be a positive integer, got '{value}'.");
        return parsed;
    }

    // 非负整数。
    private static int NonNegative(string value, string key)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            throw new ArgumentException($"--{key} must be a non-negative integer, got '{value}'.");
        return parsed;
    }

    // 控制台摘要：英文，便于 CI 日志与终端检索；详细读数在 JSON / Markdown 里。
    private static void Print(ApexShadowReport report, string jsonPath, string markdownPath)
    {
        var table = report.Table;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"table entries={table.Entries} keys={table.DistinctKeys} coarseKeys={table.DistinctCoarseKeys} "
            + $"duplicates={table.Duplicates} conflicts={table.Conflicts} hash={table.Hash} "
            + $"build={table.BuildSeconds:0.0}s replays={table.Replays}"));

        foreach (var set in table.PerSet)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"table set={set.Set} chosen={set.Chosen} entries={set.Entries} failed={set.Failed}"));
        }

        foreach (var baseline in report.Baselines)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"baseline set={baseline.Set} prefix={baseline.Prefix:0.##} whole={baseline.Whole:0.##} "
                + $"hash={baseline.DecisionHash} segments={baseline.Segments} chosen={baseline.Chosen} "
                + $"missed={baseline.Missed} phaseMismatches={baseline.PhaseMismatches}"));
        }

        foreach (var run in report.Adoption)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"adopt set={run.Set} prefix={run.Prefix:0.##} delta={run.Delta:+0.##;-0.##;0} "
                + $"deltaPct={run.DeltaPercent:+0.0000;-0.0000;0.0000} lookups={run.Lookups} hits={run.Hits} "
                + $"stale={run.Stale} forced={run.Forced} abandoned={run.Abandoned} diffs={run.Diffs}"));
        }

        foreach (var early in report.Early.Where(static row => row.Differ))
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"early set={early.Set} cast#{early.Cast} tableDelta={early.TableDelta:+0.##;-0.##;0} "
                + $"realized={early.RealizedDelta:+0.##;-0.##;0} applied={early.Applied} seq={early.Sequence}"));
        }

        var verdict = report.Verdict;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"verdict={verdict.Verdict} realized={verdict.RealizedDelta:+0.##;-0.##;0} "
            + $"realizedPct={verdict.RealizedPercent:+0.0000;-0.0000;0.0000} "
            + $"offlinePct={verdict.OfflinePercent:+0.0000;-0.0000;0.0000} "
            + $"earlyPct={verdict.EarlyPercent:+0.0000;-0.0000;0.0000}"));
        foreach (var check in report.Verification)
            Console.WriteLine($"verify {check.Name} ok={check.Ok} {check.Detail}");
        Console.WriteLine($"table={RepositoryPath.Display(RepositoryPath.Resolve(report.Table.File, DefaultTablePath))}");
        Console.WriteLine($"report={RepositoryPath.Display(jsonPath)}");
        Console.WriteLine($"markdown={RepositoryPath.Display(markdownPath)}");
    }
}
