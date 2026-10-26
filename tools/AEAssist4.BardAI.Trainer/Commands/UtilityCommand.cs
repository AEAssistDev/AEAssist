using System.Globalization;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval utility`：D4 的拟合值迭代一轮（`docs/archive/plans/2026-10-25-bard-ai-rebuild-program.md` 的 D4）。
/// 产物：`utility.json` + `Utility.g.cs`（契约见 `docs/contracts/brd-utility-v1.md`）与同源的
/// `fit.json` / `fit.md`（证据）。判据只报告、不决定退出码（与 `eval ceiling` 同一条纪律）。
/// </summary>
internal static class UtilityCommand
{
    /// <summary>`--out` 的默认落点。</summary>
    internal const string DefaultOutputDirectory = "artifacts/utility";

    /// <summary>缩减轮的默认 cap（一条完整轮会跑几小时；本命令默认按 ≤ 45 分钟的缩减轮跑）。</summary>
    internal const int DefaultMaxStates = 240;

    internal const int DefaultStride = 4;
    internal const int DefaultMonteCarloStates = 12;
    internal const int DefaultIterations = 10;
    internal const double DefaultLambda = 1e-3d;
    internal const int DefaultHoldoutEvery = 5;
    internal const string DefaultRuler = "0:8";

    internal static int Run(CliOptions options)
    {
        var generatedOn = CeilingCommand.RequireGeneratedOn(options.GeneratedOn);
        var fights = CeilingHarness.ResolveFights(options.CeilingFights);
        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var procScript = GenomeLoader.LoadProcScript(options);
        var episode = GenomeLoader.WithProcScript(options.Episode, procScript);
        var (rulerFrom, rulerTo) = ResolveRuler(options.UtilityRuler);
        var round = new UtilityRoundOptions(
            generatedOn,
            fights,
            options.UtilityMaxStates,
            options.UtilityStride,
            options.UtilityMonteCarloStates,
            options.UtilityIterations,
            options.UtilityLambda,
            options.UtilityHoldoutEvery,
            options.CeilingWorkers,
            rulerFrom,
            rulerTo,
            options.OutputPath ?? DefaultOutputDirectory,
            ResolveModel(options.UtilityModelName));
        return UtilityRound.Run(round, episode, weights);
    }

    /// <summary>`--utility-model=state|advantage`（默认 `state` = 第一轮）。未知值当场抛（退出码 2）。</summary>
    internal static BardUtilityModel ResolveModel(string model)
    {
        if (BardUtility.TryParseModel(model, out var parsed))
            return parsed;
        throw new ArgumentException("--utility-model must be 'state' or 'advantage'.");
    }

    /// <summary>`--utility-ruler=off|from:to`（默认 `0:8`，缩减轮）。只允许 train/validation 分区。</summary>
    internal static (int From, int To) ResolveRuler(string ruler)
    {
        var text = ruler.Trim();
        if (text.Equals("off", StringComparison.OrdinalIgnoreCase))
            return (0, 0);
        var parts = text.Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var from)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var to)
            || to <= from)
        {
            throw new ArgumentException("--utility-ruler must be 'off' or 'from:to' with to > from.");
        }

        foreach (var seed in new[] { from, to - 1 })
        {
            var split = EpisodeSplits.Of(seed);
            if (!EpisodeSplits.IsTuningAllowed(split))
            {
                throw new ArgumentException(
                    $"--utility-ruler seed {seed} is in {split}; the ruler may not read sealed/stress.");
            }
        }

        return (from, to);
    }
}
