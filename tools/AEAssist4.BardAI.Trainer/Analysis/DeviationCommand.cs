using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze deviation`：M4 单点偏离反事实测量。
///
/// <para>
/// 用法：<c>analyze deviation --allow-research [--set=reference] [--landscape=free] [--max-points=N]
/// [--max-candidates=N] [--max-replays=N] [--prefix-ms=N] [--threads=N] [--out=path] [--md=path]</c>。
/// </para>
/// <para>
/// 这是研究工具：不在 <c>--allow-research</c> 之后不跑，机制 profile 未确认项也不放行。
/// 退出码：参数错误 / 基线不确定 / 数据缺失 → 2；否则 0。
/// </para>
/// </summary>
internal static class DeviationCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private const string DefaultReportPath = "artifacts/reports/analysis/m4-deviation.json";
    private const string DefaultMarkdownPath = "artifacts/analysis/m4-deviation.md";

    /// <summary>入口（args[0] = "analyze"，args[1] = "deviation"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        DeviationOptions options;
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
            Console.Error.WriteLine("analyze deviation reruns the fight hundreds of times and is research-only; pass --allow-research.");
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

        DeviationReport report;
        try
        {
            report = new DeviationExperiment(options).Run();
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
            DeviationMarkdown.Write(report, options.MarkdownPath);
            Print(report, jsonPath, RepositoryPath.Resolve(options.MarkdownPath, DefaultMarkdownPath));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        return 0;
    }

    // 参数解析：本命令的参数面与 CliOptions 不重叠，单独一份，未知选项直接报错。
    // `internal`：测试要按真实参数面断言默认值与拒绝面，但不跑世界。
    internal static DeviationOptions Parse(string[] args)
    {
        var options = new DeviationOptions { AllowResearch = false };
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
                    options.MaxPoints = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "max-candidates":
                    options.MaxCandidates = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "max-replays":
                    options.MaxReplays = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "prefix-ms":
                    options.PrefixMs = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "threads":
                    options.Threads = Positive(Value(args, ref index, key, inline), key);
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
    private static void Print(DeviationReport report, string jsonPath, string markdownPath)
    {
        foreach (var baseline in report.Baselines)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"baseline set={baseline.Set} rank={baseline.Rank} potency={baseline.PolicyPotency:0.##} "
                + $"prefix={baseline.PrefixPotency:0.##} hash={baseline.DecisionHash} "
                + $"deterministic={baseline.Deterministic} wrapper={baseline.WrapperMatchesDefault}"));
        }

        foreach (var category in report.OverallCategories)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"category={category.Category} points={category.PointsTested} tests={category.DeviationTests} "
                + $"positive={category.PositiveDeltas} aboveNoise={category.AboveNoise} "
                + $"aboveNoisePct={category.AboveNoisePercent:0.###} crossSetSameSign={category.CrossSetSameSign} "
                + $"maxDelta={category.MaxDelta:0.##} maxPct={category.MaxDeltaPercent:0.###} "
                + $"medianDelta={category.MedianDelta:0.##} replays={category.Replays} "
                + $"wallClock={category.WallClockSeconds:0.0}s needsSearch={category.NeedsSearch}"));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"replays={report.TotalReplays} (planned={report.PlannedReplays}) elapsed={report.ElapsedSeconds:0.0}s "
            + $"prefixMs={report.PrefixMs} sets={report.Set} landscape={report.LandscapeRequest} copies={report.Copies}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"verification baselineIdentical={report.Verification.BaselineTwiceIdentical} "
            + $"wrapperMatchesDefault={report.Verification.WrapperMatchesDefault} "
            + $"spotChecks={report.Verification.SpotChecks} spotChecksIdentical={report.Verification.SpotChecksIdentical} "
            + $"identityChecks={report.Verification.IdentityChecks} identityExact={report.Verification.IdentityChecksExact} "
            + $"forceExact={report.Verification.ForceExact} forceApproximated={report.Verification.ForceApproximated} forceMissed={report.Verification.ForceMissed}"));
        Console.WriteLine($"report={RepositoryPath.Display(jsonPath)}");
        Console.WriteLine($"markdown={RepositoryPath.Display(markdownPath)}");
    }
}
