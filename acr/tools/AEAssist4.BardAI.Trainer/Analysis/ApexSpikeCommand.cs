using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze apex`：apex/blast 决策点上的三槽穷举（研究工具，只量上界，不进生产策略）。
///
/// <para>
/// 用法：<c>analyze apex --allow-research [--set=reference] [--landscape=auto] [--max-points=N]
/// [--max-missed=N] [--horizon=3] [--prefix-ms=N] [--advance-slack-ms=N] [--max-replays=N]
/// [--threads=N] [--no-verify-full] [--out=path] [--md=path]</c>。
/// </para>
/// <para>
/// 退出码：参数错误 / 基线不确定 / 数据缺失 / 自检失败 → 2；否则 0。
/// </para>
/// </summary>
internal static class ApexSpikeCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private const string DefaultReportPath = "artifacts/reports/analysis/apex-spike.json";
    private const string DefaultMarkdownPath = "artifacts/analysis/apex-spike.md";

    /// <summary>入口（args[0] = "analyze"，args[1] = "apex"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        ApexSpikeOptions options;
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
            Console.Error.WriteLine("analyze apex replays the fight thousands of times and is research-only; pass --allow-research.");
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

        ApexSpikeReport report;
        try
        {
            report = new ApexSpikeExperiment(options).Run();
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
            ApexSpikeMarkdown.Write(report, options.MarkdownPath);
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
    internal static ApexSpikeOptions Parse(string[] args)
    {
        var options = new ApexSpikeOptions { AllowResearch = false };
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
                    options.MaxChosenPointsPerSet = Positive(Value(args, ref index, key, inline), key);
                    break;
                case "max-missed":
                    options.MaxMissedPointsPerSet = NonNegative(Value(args, ref index, key, inline), key);
                    break;
                case "horizon":
                    options.Horizon = Positive(Value(args, ref index, key, inline), key);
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
        if (options.Horizon < 2)
            throw new ArgumentException("--horizon must be at least 2 (a single slot is `analyze deviation`).");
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
    private static void Print(ApexSpikeReport report, string jsonPath, string markdownPath)
    {
        foreach (var baseline in report.Baselines)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"baseline set={baseline.Set} rank={baseline.Rank} potency={baseline.PolicyPotency:0.##} "
                + $"prefix={baseline.PrefixPotency:0.##} truncated={baseline.TruncatedPrefixPotency:0.##} "
                + $"hash={baseline.DecisionHash} gcdFrames={baseline.GcdFrames} gcdCasts={baseline.GcdCasts} "
                + $"chosen={baseline.ChosenPoints} missed={baseline.MissedPoints} "
                + $"deterministic={baseline.Deterministic} wrapper={baseline.WrapperMatchesDefault}"));
        }

        foreach (var point in report.Points)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"point set={point.Set} kind={point.Kind} cast#{point.LaneIndex} frame#{point.FrameIndex} at={point.AtMs}ms "
                + $"domain={point.DomainCount} current={point.CurrentPrefixPotency:0.##} "
                + $"best={point.BestPrefixPotency:0.##} delta={point.Delta:+0.##;-0.##;0} "
                + $"deltaPct={point.DeltaPercent:+0.0000;-0.0000;0.0000} rank={point.BaselineRank}/{point.LeafCount} "
                + $"bestSeq={SequenceText(point.BestSequence)}"));
        }

        foreach (var summary in report.Summary)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"summary set={summary.Set} points={summary.Points} chosen={summary.ChosenPoints} missed={summary.MissedPoints} "
                + $"aboveNoise={summary.AboveNoise} sumDelta={summary.SumDelta:+0.##;-0.##;0} "
                + $"sumPct={summary.SumDeltaPercent:+0.0000;-0.0000;0.0000} maxPct={summary.MaxDeltaPercent:+0.0000;-0.0000;0.0000} "
                + $"medianPct={summary.MedianDeltaPercent:+0.0000;-0.0000;0.0000} leaves={summary.Leaves}"));
        }

        var verification = report.Verification;
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"replays={report.TotalReplays} elapsed={report.ElapsedSeconds:0.0}s prefixMs={report.PrefixMs} "
            + $"advanceLimitMs={report.AdvanceLimitMs} horizon={report.Horizon} sets={report.Set} "
            + $"landscape={report.LandscapeRequest} copies={report.Copies}"));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"verification baselineIdentical={verification.BaselineTwiceIdentical} "
            + $"wrapperMatchesDefault={verification.WrapperMatchesDefault} truncationExact={verification.TruncationExact} "
            + $"identityChecks={verification.IdentityChecks}/{verification.IdentityExact} "
            + $"fullLength={verification.FullLengthChecks}/{verification.FullLengthExact} "
            + $"repeats={verification.RepeatChecks}/{verification.RepeatIdentical} "
            + $"forceExact={verification.ForceExact} forceApproximated={verification.ForceApproximated} "
            + $"forceMissed={verification.ForceMissed}"));
        Console.WriteLine($"report={RepositoryPath.Display(jsonPath)}");
        Console.WriteLine($"markdown={RepositoryPath.Display(markdownPath)}");
    }

    // 序列的紧凑写法：动作名以 > 连接。
    private static string SequenceText(IReadOnlyList<ApexStepRow> sequence)
    {
        var builder = new System.Text.StringBuilder();
        for (var index = 0; index < sequence.Count; index++)
        {
            if (index > 0)
                builder.Append(" > ");
            builder.Append(sequence[index].Action);
        }

        return builder.ToString();
    }
}
