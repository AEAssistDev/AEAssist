using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze headroom`：一类的「可达状态表 → 影子 → 同时采纳」对拍，量的是**可兑现**收益（研究工具，不进生产策略）。
///
/// <para>
/// 用法：<c>analyze headroom --allow-research --category=dot-refresh|burst-gcd [--set=...] [--landscape=auto]
/// [--slots=2] [--max-points=N] [--prefix-ms=N] [--advance-slack-ms=N] [--max-replays=N] [--threads=N]
/// [--no-verify-full] [--table=path] [--out=path] [--md=path]</c>。
/// </para>
/// <para>
/// 退出码：参数错误 / 基线不确定 / 数据缺失 / 自检失败 → 2；否则 0。
/// </para>
/// </summary>
internal static class HeadroomCommand
{
    private const string ReportRoot = "artifacts/reports/analysis";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>表文件默认落盘位置（按类别分文件：两类不同质，不能混在一张表里）。</summary>
    public static string DefaultTablePath(string category) => $"{ReportRoot}/headroom-{category}-table.json";

    /// <summary>报告 JSON 的默认落盘位置。</summary>
    public static string DefaultReportPath(string category) => $"{ReportRoot}/headroom-{category}.json";

    /// <summary>Markdown 的默认落盘位置。</summary>
    public static string DefaultMarkdownPath(string category) => $"artifacts/analysis/headroom-{category}.md";

    /// <summary>入口（args[0] = "analyze"，args[1] = "headroom"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        HeadroomOptions options;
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
                "analyze headroom rebuilds an offline table and replays every fight several times; "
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

        HeadroomReport report;
        try
        {
            report = new HeadroomExperiment(options, Console.WriteLine).Run();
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
            var jsonPath = RepositoryPath.Resolve(options.OutputPath, DefaultReportPath(options.Category));
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, JsonOptions));
            var markdownPath = RepositoryPath.Resolve(options.MarkdownPath, DefaultMarkdownPath(options.Category));
            HeadroomMarkdown.Write(report, markdownPath);
            Print(report, jsonPath, markdownPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        return 0;
    }

    // 参数解析：与 `analyze apex-shadow` 同名同义，另加 --category 与 --slots；未知选项直接报错。
    // `internal`：测试要按真实参数面断言默认值与拒绝面，但不跑世界。
    internal static HeadroomOptions Parse(string[] args)
    {
        var options = new HeadroomOptions { AllowResearch = false };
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
                case "category":
                    options.Category = Value(args, ref index, key, inline);
                    break;
                case "set":
                case "sets":
                    options.Sets = SplitList(Value(args, ref index, key, inline));
                    break;
                case "landscape":
                    options.Landscape = Value(args, ref index, key, inline);
                    break;
                case "slots":
                    options.Slots = Between(Value(args, ref index, key, inline), key, 1, 3);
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

        if (string.IsNullOrWhiteSpace(options.Category))
            throw new ArgumentException($"--category is required; known categories: {string.Join('|', HeadroomCategory.All)}.");
        if (!HeadroomCategory.IsKnown(options.Category))
            throw new ArgumentException($"Unknown category '{options.Category}'; known categories: {string.Join('|', HeadroomCategory.All)}.");
        if (string.IsNullOrWhiteSpace(options.Landscape))
            throw new ArgumentException("--landscape must not be empty.");
        if (options.Sets.Length == 0)
            throw new ArgumentException("--set must name at least one set.");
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
    private static string[] SplitList(string value) =>
        value
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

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

    // 区间内的整数（含两端）。
    private static int Between(string value, string key, int minimum, int maximum)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed < minimum
            || parsed > maximum)
        {
            throw new ArgumentException($"--{key} must be an integer in [{minimum},{maximum}], got '{value}'.");
        }

        return parsed;
    }

    // 控制台摘要：英文，便于 CI 日志与终端检索；详细读数在 JSON / Markdown 里。
    private static void Print(HeadroomReport report, string jsonPath, string markdownPath)
    {
        var invariant = CultureInfo.InvariantCulture;
        foreach (var census in report.Census)
        {
            Console.WriteLine(string.Create(
                invariant,
                $"census set={census.Set} points={census.Points} positive={census.Positive} "
                + $"aboveNoise={census.AboveNoise} sumDelta={census.SumDelta:+0.##;-0.##;0} "
                + $"sumPct={census.SumDeltaPercent:+0.0000;-0.0000;0.0000}"));
        }

        foreach (var baseline in report.Baselines)
        {
            Console.WriteLine(string.Create(
                invariant,
                $"baseline set={baseline.Set} prefix={baseline.Prefix:0.##} whole={baseline.Whole:0.##} "
                + $"hash={baseline.DecisionHash} segments={baseline.Segments} "
                + $"phaseMismatches={baseline.PhaseMismatches}"));
        }

        var table = report.Table;
        Console.WriteLine(string.Create(
            invariant,
            $"table category={report.Category} entries={table.Entries} keys={table.DistinctKeys} "
            + $"coarseKeys={table.DistinctCoarseKeys} duplicates={table.Duplicates} conflicts={table.Conflicts} "
            + $"hash={table.Hash} build={table.BuildSeconds:0.0}s replays={table.Replays}"));

        foreach (var run in report.Adopt)
        {
            Console.WriteLine(string.Create(
                invariant,
                $"adopt set={run.Set} prefix={run.Prefix:0.##} delta={run.Delta:+0.##;-0.##;0} "
                + $"deltaPct={run.DeltaPercent:+0.0000;-0.0000;0.0000} lookups={run.Lookups} hits={run.Hits} "
                + $"stale={run.Stale} forced={run.Forced} abandoned={run.Abandoned}"));
        }

        foreach (var run in report.Oracle)
        {
            Console.WriteLine(string.Create(
                invariant,
                $"oracle set={run.Set} prefix={run.Prefix:0.##} delta={run.Delta:+0.##;-0.##;0} "
                + $"deltaPct={run.DeltaPercent:+0.0000;-0.0000;0.0000} hits={run.Hits}/{run.Lookups} "
                + $"anchorMisses={run.AnchorMisses}"));
        }

        var verdict = report.Verdict;
        Console.WriteLine(string.Create(
            invariant,
            $"verdict={verdict.Verdict} realized={verdict.RealizedDelta:+0.##;-0.##;0} "
            + $"realizedPct={verdict.RealizedPercent:+0.0000;-0.0000;0.0000} "
            + $"offlinePct={verdict.OfflinePercent:+0.0000;-0.0000;0.0000} "
            + $"earlyPct={verdict.EarlyPercent:+0.0000;-0.0000;0.0000} "
            + $"oraclePct={verdict.OraclePercent:+0.0000;-0.0000;0.0000}"));
        foreach (var check in report.Verification)
            Console.WriteLine($"verify {check.Name} ok={check.Ok} {check.Detail}");
        Console.WriteLine($"table={RepositoryPath.Display(RepositoryPath.Resolve(report.Table.File, DefaultTablePath(report.Category)))}");
        Console.WriteLine($"report={RepositoryPath.Display(jsonPath)}");
        Console.WriteLine($"markdown={RepositoryPath.Display(markdownPath)}");
    }
}
