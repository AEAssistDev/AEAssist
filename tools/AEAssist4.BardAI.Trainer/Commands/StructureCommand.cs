using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval structure`：D6 的结构参数坐标搜索（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` 的 D6）。
/// 训练族 11 场 × `--seeds` 个配对种子上与现任配对比较，两轮 × 四坐标；胜者再查 Selection /
/// HeldOut（mix5..8）与单配置墙钟。产物是 `brd-structure-v1` 的 JSON + Markdown
/// （契约见 `docs/contracts/brd-structure-v1.md`）。**门只报告、不决定退出码**（与 ceiling / utility 同）。
/// </summary>
internal static class StructureCommand
{
    /// <summary>`--out` 的默认落点。</summary>
    internal const string DefaultOutputDirectory = "artifacts/reports/structure";

    /// <summary>
    /// `--seeds` 的默认配对种子区间。**一代**（11 场）是在 20 秒/配置预算内能装下的最大样本：
    /// 10 分钟级的 mix 场次在 20 核上单配置约 5–12 秒；`0:3` 会把样本翻三倍，重配置直接撞墙钟门
    /// （实测 depth=12 的 33 场求值约 34 秒）。要更多配对代就显式给 `--seeds=0:2` / `0:3`。
    /// </summary>
    internal const int DefaultSeedFrom = 0;

    internal const int DefaultSeedTo = 1;

    internal static int Run(CliOptions options)
    {
        var generatedOn = CeilingCommand.RequireGeneratedOn(options.GeneratedOn);
        if (options.SuiteName is not null)
            throw new ArgumentException("eval structure fixes its own sample set; --suite is not supported.");
        if (options.ScheduleName is not null
            && !options.ScheduleName.Trim().Equals("free", StringComparison.OrdinalIgnoreCase)
            && !options.ScheduleName.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "eval structure fixes the training family's schedules; --schedule (non-free) is not supported.");
        }

        if (options.RotationName is not null
            && options.RotationName.Trim().Equals("handwritten", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("eval structure needs the AI policy; --rotation=handwritten is not supported.");
        }

        if (options.PerturbSeed is not null)
            throw new ArgumentException("eval structure never perturbs; --perturb is not supported.");
        if (options.FailBelow is not null)
            throw new ArgumentException("eval structure reports gates written by the plan; --fail-below is not supported.");
        if (options.LeadTime)
            throw new ArgumentException("eval structure does not emit lead-time tables; --lead-time is not supported.");

        var (seedFrom, seedTo) = ResolveSeeds(options.SeedFrom, options.SeedTo);
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var initial = new StructureConfig(
            options.Episode.BeamDepth,
            options.Episode.BeamWidth,
            options.Episode.OgcdPerSlot,
            options.Episode.GcdBranches);
        var searchOptions = new StructureSearchOptions(
            generatedOn,
            weights,
            options.WeightsPath ?? "(prior)",
            options.Episode,
            seedFrom,
            seedTo,
            // 配对样本之间完全独立：没显式给 `--workers` 时按满核跑，单配置墙钟才贴近真实成本
            // （`--workers` 的全局默认 8 是给 ceiling / utility 的，那些每次只并行几个续跑）。
            options.WorkersSpecified ? options.CeilingWorkers : Math.Min(Environment.ProcessorCount, 20),
            initial,
            StructureGridSet.Default,
            StructureGateLimits.Default,
            options.OutputPath ?? DefaultOutputDirectory);

        Console.WriteLine(
            $"eval structure: weights={searchOptions.WeightsLabel} generated-on={generatedOn} "
            + $"seeds={seedFrom}:{seedTo} workers={searchOptions.Workers} "
            + $"grid depth=[{string.Join(',', StructureGrid.Depth)}] "
            + $"beamWidth=[{string.Join(',', StructureGrid.BeamWidth)}] "
            + $"ogcdPerSlot=[{string.Join(',', StructureGrid.OgcdPerSlot)}] "
            + $"gcdBranches=[{string.Join(',', StructureGrid.GcdBranches)}]");
        Console.WriteLine(
            "  2 rounds x 4 coordinates; each candidate is paired against the incumbent on the training family "
            + "(11 scenes); noise line 0.3%, holdout degradation 0.5%, wall clock 20s per config.");

        var result = StructureSearch.Run(searchOptions);
        var directory = searchOptions.OutputDirectory;
        Directory.CreateDirectory(directory);
        var jsonPath = Path.Combine(directory, "structure.json");
        var markdownPath = Path.Combine(directory, "structure.md");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(StructureReport.ToJson(result), StructureReport.JsonOptions));
        File.WriteAllText(markdownPath, StructureReport.ToMarkdown(result));

        Console.WriteLine();
        Console.WriteLine(
            $"final={result.Final} {(result.Frozen ? "FROZEN" : "ACCEPTED")} "
            + $"stopReason={result.StopReason} relativeGain={result.RelativeGain:+0.000%;-0.000%;0.000%}");
        if (result.StopReason == "frozen-noise")
            Console.WriteLine("  两轮全部落在噪声线内 -> 不再搜 (freeze the current values).");
        Console.WriteLine($"wall clock: {result.WallClockMs / 1000.0:0.0}s "
                          + $"({result.Evaluations.Length} distinct configurations evaluated)");
        Console.WriteLine($"-> {jsonPath}");
        Console.WriteLine($"-> {markdownPath}");
        return 0;
    }

    /// <summary>`--seeds=from:to`（默认 `0:1`）：配对种子只能落在 train / validation 分区。</summary>
    internal static (int From, int To) ResolveSeeds(int? from, int? to)
    {
        var start = from ?? DefaultSeedFrom;
        var end = to ?? DefaultSeedTo;
        if (end <= start)
        {
            throw new ArgumentException(
                $"--seeds must be 'from:to' with to > from (got {start}:{end}).");
        }

        for (var seed = start; seed < end; seed++)
        {
            var split = EpisodeSplits.Of(seed);
            if (!EpisodeSplits.IsTuningAllowed(split))
            {
                throw new ArgumentException(
                    $"paired seed {seed} is in {split}; structure search may not read sealed/stress.");
            }
        }

        return (start, end);
    }
}
