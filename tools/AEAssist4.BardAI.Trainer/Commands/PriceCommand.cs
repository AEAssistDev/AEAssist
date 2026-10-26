using System.Globalization;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval prices`：D3 的影子价格拟合（配对扰动 + NNLS）。
///
/// 输入是**生产策略自己的轨迹**（`free` + `lindwurm`，与 D0 同一批 Selection 场景）；每个决策帧上
/// 只扰动一个特征（±1 单位），两条完整续跑取差。产物：
/// <list type="bullet">
/// <item>`prices.json`：`brd-prices-v1`，含 `pricesHash` / `factsHash` / `fittedOn` / `samples` / 逐特征读数；</item>
/// <item>`fit.json` + `fit.md`：逐系数估计、SE、95 % CI、残差、训练/留出划分；</item>
/// <item>`Prices.g.cs`：确定性 C#（不参与编译——价格层是 opt-in，默认路径不读它）。</item>
/// </list>
/// **Codegen 未接**：这一版用训练器里的小写入器生成 `Prices.g.cs`（理由见 `docs/contracts/brd-prices-v1.md`
/// 的「实现状态」：价格层是 opt-in、`Prices.g.cs` 不参与编译，直接扩 `AEAssist4.BardAI.Codegen` 会把
/// 一个构建期工具绑到训练器上，收益为零）。`pricesHash` 的规范 JSON 只在这一处实现。
/// 不读墙钟：`--generated-on` 必填，同一输入两跑逐字节相同（`fit.json` 里的 `wallClockMs` 除外，
/// 它是证据不是哈希输入）。
/// </summary>
internal static class PriceCommand
{
    /// <summary>`--out` 的默认落点。</summary>
    internal const string DefaultOutputDirectory = "artifacts/prices";

    internal static int Run(CliOptions options)
    {
        if (options.PricesPath is not null)
            throw new ArgumentException("--prices is the input for eval/run; `eval prices` writes a new fit instead.");
        var generatedOn = CeilingCommand.RequireGeneratedOn(options.GeneratedOn);
        var fights = CeilingHarness.ResolveFights(options.CeilingFights);
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var procScript = GenomeLoader.LoadProcScript(options);
        var episode = GenomeLoader.WithProcScript(options.Episode, procScript);

        Console.WriteLine(
            $"eval prices: fights={string.Join(",", fights.Select(static fight => fight.Name))} "
            + $"stride={options.PriceStride} max-states={options.PriceMaxStates} "
            + $"holdout-every={options.HoldoutEvery} workers={options.CeilingWorkers} "
            + $"weights={options.WeightsPath ?? "(prior)"} generated-on={generatedOn}");
        Console.WriteLine(
            "  paired perturbations on the production trajectory: SoulVoice +-1, Repertoire +-1, "
            + "DoT remaining +-3000ms (both DoTs of the current target), party-support window +-3000ms, "
            + "GCD opportunity = production continuation vs skipping this GCD. y = Q(+) - Q(-), "
            + "A = the observed dx (never 2*epsilon by assumption).");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var fit = PriceSampler.Fit(
            fights, episode, weights, options.CeilingWorkers, options.PriceStride,
            options.PriceMaxStates, options.HoldoutEvery);
        clock.Stop();

        if (fit.Samples.Count == 0)
            throw new InvalidDataException(
                "no paired sample was collected (every sampled state was ineligible); nothing to fit.");

        var outputDirectory = options.OutputPath ?? DefaultOutputDirectory;
        var factsHash = BardPrices.FactsHash;
        var coefficients = new double?[PriceDocument.Keys.Length];
        for (var index = 0; index < fit.Features.Count; index++)
            coefficients[index] = fit.Features[index].Estimate;

        var hasUnfitted = fit.Features.Any(static feature => feature.Estimate is null);
        var coefficientMap = new Dictionary<string, double?>(StringComparer.Ordinal);
        for (var index = 0; index < PriceDocument.Keys.Length; index++)
            coefficientMap[PriceDocument.Keys[index]] = coefficients[index];
        var pricesHash = PriceDocument.ComputeHash(factsHash, coefficientMap);

        var diagnostics = BuildDiagnostics(fit, options);
        PriceDocument.Write(
            outputDirectory, coefficients, factsHash, pricesHash, generatedOn, fit.Samples.Count, diagnostics);

        WriteFitReport(outputDirectory, fit, options, generatedOn, factsHash, pricesHash, clock.ElapsedMilliseconds);

        Console.WriteLine();
        PrintTable(fit);
        Console.WriteLine($"pricesHash   {pricesHash}");
        Console.WriteLine($"factsHash    {factsHash}");
        Console.WriteLine($"samples      {fit.Samples.Count} paired rows ({fit.States.Count} states, "
                          + $"{fit.Episodes} continuation episodes)");
        Console.WriteLine($"r2           {Format(fit.R2, "0.0000")}  "
                          + $"rmse train={Format(fit.RmseTrain, "0.0000")} holdout={Format(fit.RmseHoldout, "0.0000")} "
                          + $"(mean |y|={Format(Math.Abs(fit.MeanDeltaValue), "0.0000")})");
        Console.WriteLine($"wall clock   {clock.ElapsedMilliseconds / 1000.0:0.0}s");
        Console.WriteLine($"-> {Path.Combine(outputDirectory, "prices.json")}");
        Console.WriteLine($"-> {Path.Combine(outputDirectory, "fit.json")}");
        if (hasUnfitted)
        {
            Console.Error.WriteLine(
                "price fit has unfitted coefficients; prices.json keeps null and Prices.g.cs was NOT written "
                + "(brd-prices-v1: null means 'no price', and the generator refuses to ship it).");
            return 1;
        }

        return 0;
    }

    private static IReadOnlyDictionary<string, object?> BuildDiagnostics(
        PriceFitResult fit, CliOptions options)
    {
        var features = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var feature in fit.Features)
        {
            features[feature.Key] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["estimate"] = feature.Estimate is { } estimate ? Number(estimate) : null,
                ["unconstrained"] = Number(feature.Unconstrained),
                ["standardError"] = Number(feature.StandardError),
                ["ci95"] = new object?[] { Number(feature.ConfidenceLow), Number(feature.ConfidenceHigh) },
                ["nTrain"] = feature.TrainRows,
                ["nHoldout"] = feature.HoldoutRows,
                ["rmseTrain"] = Number(feature.RmseTrain),
                ["rmseHoldout"] = Number(feature.RmseHoldout),
                ["meanDelta"] = Number(feature.MeanDeltaValue),
            };
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["r2"] = Number(fit.R2),
            ["rmseTrain"] = Number(fit.RmseTrain),
            ["rmseHoldout"] = Number(fit.RmseHoldout),
            ["meanDelta"] = Number(fit.MeanDeltaValue),
            ["activeSet"] = fit.Features
                .Where(static feature => feature.Estimate is > 0d)
                .Select(static feature => feature.Key)
                .ToArray(),
            ["unfitted"] = fit.Features
                .Where(static feature => feature.Estimate is null)
                .Select(static feature => feature.Key)
                .ToArray(),
            ["features"] = features,
            ["states"] = fit.States.Count,
            ["continuations"] = fit.Episodes,
            ["fights"] = fit.FightCount,
            ["stride"] = options.PriceStride,
            ["maxStates"] = options.PriceMaxStates,
            ["holdoutEvery"] = options.HoldoutEvery,
            ["split"] = "deterministic: every holdoutEvery-th sampled state is holdout (index % n == 0)",
        };
    }

    private static void WriteFitReport(
        string outputDirectory,
        PriceFitResult fit,
        CliOptions options,
        string generatedOn,
        string factsHash,
        string pricesHash,
        long wallClockMs)
    {
        var directory = outputDirectory;
        Directory.CreateDirectory(directory);
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["schema"] = "brd-prices-fit-v1",
            ["generatedOn"] = generatedOn,
            ["factsHash"] = factsHash,
            ["pricesHash"] = pricesHash,
            ["method"] = PriceDocument.Method,
            ["generatedOnContract"] = "brd-prices-v1",
            ["samples"] = fit.Samples.Count,
            ["states"] = fit.States.Count,
            ["continuations"] = fit.Episodes,
            ["stride"] = options.PriceStride,
            ["maxStates"] = options.PriceMaxStates,
            ["holdoutEvery"] = options.HoldoutEvery,
            ["features"] = fit.Features.Select(feature => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["key"] = feature.Key,
                ["feature"] = feature.Feature.ToString(),
                ["unit"] = PriceDocument.UnitOf(feature.Key),
                ["estimate"] = feature.Estimate is { } estimate ? Number(estimate) : null,
                ["unconstrained"] = Number(feature.Unconstrained),
                ["standardError"] = Number(feature.StandardError),
                ["ci95Low"] = Number(feature.ConfidenceLow),
                ["ci95High"] = Number(feature.ConfidenceHigh),
                ["nTrain"] = feature.TrainRows,
                ["nHoldout"] = feature.HoldoutRows,
                ["sumSquares"] = Number(feature.SumSquares),
                ["rmseTrain"] = Number(feature.RmseTrain),
                ["rmseHoldout"] = Number(feature.RmseHoldout),
                ["meanDelta"] = Number(feature.MeanDeltaValue),
            }).ToArray(),
            ["overall"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["r2"] = Number(fit.R2),
                ["rmseTrain"] = Number(fit.RmseTrain),
                ["rmseHoldout"] = Number(fit.RmseHoldout),
                ["meanDelta"] = Number(fit.MeanDeltaValue),
            },
            ["statesDetail"] = fit.States.Select(state => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["fight"] = state.Fight,
                ["frameMs"] = state.FrameMs,
                ["holdout"] = state.Holdout,
                ["soulVoice"] = state.State.SoulVoice,
                ["repertoire"] = state.State.Repertoire,
                ["maxRepertoire"] = state.State.MaxRepertoire,
                ["windowSeconds"] = Number(state.State.WindowSeconds),
                ["dots"] = state.State.Dots.Select(dot => new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["statusId"] = dot.StatusId,
                    ["remainingMs"] = dot.RemainingMs,
                }).ToArray(),
            }).ToArray(),
            ["samplesDetail"] = fit.Samples.Select(sample => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["fight"] = sample.Fight,
                ["frameMs"] = sample.FrameMs,
                ["feature"] = sample.Feature.ToString(),
                ["deltaValue"] = Number(sample.DeltaValue),
                ["deltaFeature"] = Number(sample.DeltaFeature),
                ["holdout"] = sample.Holdout,
            }).ToArray(),
            ["wallClockMs"] = wallClockMs,
        };
        var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(Path.Combine(directory, "fit.json"), JsonSerializer.Serialize(payload, jsonOptions));
        File.WriteAllText(Path.Combine(directory, "fit.md"), FitMarkdown(fit, generatedOn, factsHash, pricesHash));
    }

    private static string FitMarkdown(
        PriceFitResult fit, string generatedOn, string factsHash, string pricesHash)
    {
        var builder = new StringBuilder(2048);
        builder.AppendLine("# D3 price fit (brd-prices-v1)");
        builder.AppendLine();
        builder.AppendLine($"generatedOn = {generatedOn}; method = nnls; "
                           + $"samples = {fit.Samples.Count} paired rows, states = {fit.States.Count}, "
                           + $"continuations = {fit.Episodes}.");
        builder.AppendLine();
        builder.AppendLine("| key | unit | estimate | SE | 95% CI | nTrain | nHoldout | rmseTrain | rmseHoldout |");
        builder.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var feature in fit.Features)
        {
            builder.AppendLine(
                $"| {feature.Key} | {PriceDocument.UnitOf(feature.Key)} | {Format(feature.Estimate, "0.0000")} | "
                + $"{Format(feature.StandardError, "0.0000")} | "
                + $"[{Format(feature.ConfidenceLow, "0.0000")}, {Format(feature.ConfidenceHigh, "0.0000")}] | "
                + $"{feature.TrainRows} | {feature.HoldoutRows} | {Format(feature.RmseTrain, "0.0000")} | "
                + $"{Format(feature.RmseHoldout, "0.0000")} |");
        }

        builder.AppendLine();
        builder.AppendLine($"overall r2 = {Format(fit.R2, "0.0000")}, "
                           + $"rmse train = {Format(fit.RmseTrain, "0.0000")}, "
                           + $"holdout = {Format(fit.RmseHoldout, "0.0000")}.");
        builder.AppendLine();
        builder.AppendLine($"factsHash = `{factsHash}`; pricesHash = `{pricesHash}`.");
        builder.AppendLine();
        builder.AppendLine("Split: every 5th sampled state (index % 5 == 0) is holdout; the remaining rows are the fit.");
        return builder.ToString();
    }

    private static void PrintTable(PriceFitResult fit)
    {
        Console.WriteLine(
            "key".PadRight(26) + "estimate".PadLeft(10) + "se".PadLeft(9) + "ci95".PadLeft(22) + " "
            + "nTrain".PadLeft(6) + "nHold".PadLeft(6) + "rmseTrain".PadLeft(10) + "rmseHold".PadLeft(9));
        foreach (var feature in fit.Features)
        {
            var ci = $"[{Format(feature.ConfidenceLow, "0.000")}, {Format(feature.ConfidenceHigh, "0.000")}]";
            Console.WriteLine(
                feature.Key.PadRight(26)
                + Format(feature.Estimate, "0.0000").PadLeft(10)
                + Format(feature.StandardError, "0.0000").PadLeft(9)
                + ci.PadLeft(22)
                + feature.TrainRows.ToString(CultureInfo.InvariantCulture).PadLeft(6)
                + feature.HoldoutRows.ToString(CultureInfo.InvariantCulture).PadLeft(6)
                + Format(feature.RmseTrain, "0.0000").PadLeft(10)
                + Format(feature.RmseHoldout, "0.0000").PadLeft(9));
        }
    }

    // JSON 里不写 NaN / Infinity：契约的数字字段要么是有限值，要么是 null（不是 0）。
    private static object? Number(double value) => double.IsFinite(value) ? value : null;

    private static string Format(double? value, string format) =>
        value is { } present && double.IsFinite(present)
            ? present.ToString(format, CultureInfo.InvariantCulture)
            : "n/a";
}
