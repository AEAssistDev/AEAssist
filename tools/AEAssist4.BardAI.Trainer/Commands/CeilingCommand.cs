using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval ceiling`：D0 一步改进下界（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` 的 D0）。
///
/// 一台机器上的完整测量只做三件事：跑基线、每个决策点 × 候选各跑一场完整 episode、把增益按
/// 120 秒折算后判门。读数写 `brd-ceiling-v1` JSON + 同源 Markdown；`--generated-on` 必填且不读墙钟，
/// 同一输入两跑除 `wallClockMs` 外逐字节相同。**门不决定退出码**：D0 的否决是 owner 的决策
///（计划 §D0 / §中止与回滚），命令只把数摆出来。
/// </summary>
internal static class CeilingCommand
{
    /// <summary>`--out` 的默认落点。</summary>
    internal const string DefaultOutputDirectory = "artifacts/reports/ceiling";

    /// <summary>`--fights` 的默认值（计划写死的两场）。</summary>
    internal static readonly string[] DefaultFights = ["free", "lindwurm"];

    internal static int Run(CliOptions options)
    {
        var generatedOn = RequireGeneratedOn(options.GeneratedOn);
        var fights = CeilingHarness.ResolveFights(options.CeilingFights);
        var workers = options.CeilingWorkers;
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var procScript = GenomeLoader.LoadProcScript(options);
        var episode = GenomeLoader.WithProcScript(options.Episode, procScript);

        var outputDirectory = options.OutputPath ?? DefaultOutputDirectory;
        Directory.CreateDirectory(outputDirectory);

        Console.WriteLine(
            $"eval ceiling: fights={string.Join(",", fights.Select(static fight => fight.Name))} "
            + $"workers={workers} subsample={options.CeilingSubsample.ToString("0.###", CultureInfo.InvariantCulture)} "
            + $"decisions={(options.DecisionLimit is { } cap ? cap.ToString(CultureInfo.InvariantCulture) : "all")} "
            + $"weights={options.WeightsPath ?? "(prior)"} generated-on={generatedOn}");
        Console.WriteLine(
            "  candidates = the policy's own ready GCD surface at each decision frame (cap "
            + $"{CeilingHarness.MaxCandidatesPerDecision}); D0 = sequential greedy policy (apply argmax, "
            + $"advance, re-evaluate) vs the baseline episode; D0b = every "
            + $"{CeilingArithmetic.SubsampleStride(options.CeilingSubsample)}-th decision uses a "
            + $"{CeilingHarness.StrengthenedBeamWidth}-wide beam continuation; the sum-of-advantages arm is "
            + "reported separately as an upper bound.");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var readings = new List<CeilingFightReading>(fights.Count);
        foreach (var fight in fights)
        {
            Console.WriteLine($"  running {fight.Name} ...");
            var reading = CeilingHarness.RunFight(
                fight, episode, weights, workers, options.CeilingSubsample, options.DecisionLimit);
            readings.Add(reading);
            Console.WriteLine($"  {reading.Describe()}");
            // 逐场先落一份：整场命令可能跑几十分钟，先在崩溃/中断前保住已经算完的读数。
            var perFightPath = Path.Combine(outputDirectory, $"ceiling-{fight.Name}.json");
            File.WriteAllText(perFightPath, JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["schema"] = CeilingReport.Schema,
                ["generatedOn"] = generatedOn,
                ["fight"] = reading.ToJson(),
                ["peakWorkingSetBytes"] = Process.GetCurrentProcess().PeakWorkingSet64
            }, JsonOptions));
            Console.WriteLine($"  -> {perFightPath} (peak WS "
                              + $"{Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0):0} MB)");
            if (reading.SumArm.ForcedMisses > 0)
            {
                Console.WriteLine(
                    $"  !! {reading.SumArm.ForcedMisses} forced decision(s) fell outside the policy's candidate surface; "
                    + "those rollouts continued with the policy's own choice.");
            }
        }

        clock.Stop();
        var report = CeilingHarness.BuildReport(generatedOn, readings, clock.ElapsedMilliseconds);

        var jsonPath = Path.Combine(outputDirectory, "ceiling.json");
        var markdownPath = Path.Combine(outputDirectory, "ceiling.md");
        var payload = report.ToJson();
        payload["peakWorkingSetBytes"] = Process.GetCurrentProcess().PeakWorkingSet64;
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(payload, JsonOptions));
        File.WriteAllText(markdownPath, report.ToMarkdown());

        Console.WriteLine();
        Console.WriteLine(report.ToMarkdown());
        Console.WriteLine($"combined d0Gain={report.CombinedD0Gain:+0.000%;-0.000%;0.000%} "
                          + $"d0bGain={report.CombinedD0bGain:+0.000%;-0.000%;0.000%} "
                          + $"gate={(report.Gate.Pass ? "PASS" : "FAIL")}");
        Console.WriteLine($"wall clock: {report.WallClockMs / 1000.0:0.0}s "
                          + $"({readings.Sum(static reading => (long)reading.SumArm.CandidateRollouts)} upper-bound rollouts, "
                          + $"sequential steps {readings.Sum(static reading => reading.Sequential.Steps)}/"
                          + $"{readings.Sum(static reading => reading.SequentialStrengthened.Steps)})");
        Console.WriteLine($"-> {jsonPath}");
        Console.WriteLine($"-> {markdownPath}");
        return 0;
    }

    /// <summary>`--generated-on`：严格 `YYYY-MM-DD`，只原样落盘（不读墙钟）。</summary>
    internal static string RequireGeneratedOn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                "--generated-on=YYYY-MM-DD is required by eval ceiling (it is never read from the clock).");
        }

        var generatedOn = value.Trim();
        if (!DateTime.TryParseExact(
                generatedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw new ArgumentException($"--generated-on '{generatedOn}' must be written as YYYY-MM-DD.");
        }

        return generatedOn;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };
}
