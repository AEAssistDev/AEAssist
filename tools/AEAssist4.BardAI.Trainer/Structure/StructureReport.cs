using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `brd-structure-v1` 的写出：同一份 <see cref="StructureSearchResult"/> → 规范 JSON + 人读 Markdown。
/// 契约见 `docs/contracts/brd-structure-v1.md`。墙钟字段（`wallClockMs`）是唯一不逐位可复现的量，
/// 其余字段在同样的输入下逐字节相同。
/// </summary>
internal static class StructureReport
{
    /// <summary>报告 schema。</summary>
    internal const string Schema = "brd-structure-v1";

    /// <summary>报告版本。</summary>
    internal const int Version = 1;

    /// <summary>规范 JSON 的字典（键顺序 = 写出顺序）。</summary>
    internal static Dictionary<string, object?> ToJson(StructureSearchResult result)
    {
        var options = result.Options;
        var rounds = new List<object?>(result.Rounds.Length);
        foreach (var round in result.Rounds)
        {
            var coordinates = new List<object?>(round.Coordinates.Length);
            foreach (var coordinate in round.Coordinates)
            {
                coordinates.Add(new Dictionary<string, object?>
                {
                    ["coordinate"] = coordinate.Coordinate.ToString(),
                    ["incumbent"] = ConfigJson(coordinate.Incumbent),
                    ["winner"] = coordinate.Winner is { } winner ? ConfigJson(winner) : null,
                    ["verdict"] = coordinate.Verdict,
                    ["noiseOnly"] = coordinate.NoiseOnly,
                    ["candidates"] = coordinate.Candidates.Select(CandidateJson).ToArray(),
                });
            }

            rounds.Add(new Dictionary<string, object?>
            {
                ["round"] = round.Round,
                ["starting"] = ConfigJson(round.Starting),
                ["ending"] = ConfigJson(round.Ending),
                ["accepted"] = round.Accepted,
                ["coordinates"] = coordinates.ToArray(),
            });
        }

        return new Dictionary<string, object?>
        {
            ["schema"] = Schema,
            ["version"] = Version,
            ["generatedOn"] = options.GeneratedOn,
            ["weights"] = options.WeightsLabel,
            ["grid"] = new Dictionary<string, object?>
            {
                ["depth"] = options.Grid.Depth,
                ["beamWidth"] = options.Grid.BeamWidth,
                ["ogcdPerSlot"] = options.Grid.OgcdPerSlot,
                ["gcdBranches"] = options.Grid.GcdBranches,
            },
            ["seeds"] = new Dictionary<string, object?>
            {
                ["from"] = options.SeedFrom,
                ["to"] = options.SeedTo,
            },
            ["training"] = new Dictionary<string, object?>
            {
                ["generations"] = Enumerable.Range(options.SeedFrom, options.SeedTo - options.SeedFrom).ToArray(),
                ["scenesPerGeneration"] = result.Samples.Length / (options.SeedTo - options.SeedFrom),
                ["sceneNames"] = SceneNames(result),
                ["episodes"] = result.Samples.Length,
                ["aggregation"] = "EpisodeSuite.Aggregate (120s-normalised)",
            },
            ["limits"] = new Dictionary<string, object?>
            {
                ["noiseLine"] = options.Limits.NoiseLine,
                ["holdoutDegradationLine"] = options.Limits.HoldoutDegradationLine,
                ["wallClockLimitMs"] = options.Limits.WallClockLimitMs,
            },
            ["initial"] = ConfigJson(result.Initial),
            ["final"] = ConfigJson(result.Final),
            ["frozen"] = result.Frozen,
            ["stopReason"] = result.StopReason,
            ["note"] = result.StopReason == "frozen-noise" ? "不再搜" : null,
            ["relativeGain"] = result.RelativeGain,
            ["evaluations"] = result.Evaluations.Select(evaluation => new Dictionary<string, object?>
            {
                ["config"] = ConfigJson(evaluation.Config),
                ["aggregate"] = evaluation.Reading.Aggregate,
                ["wallClockMs"] = evaluation.Reading.WallClockMs,
            }).ToArray(),
            ["rounds"] = rounds.ToArray(),
            ["wallClockMs"] = result.WallClockMs,
        };
    }

    /// <summary>人读 Markdown：网格与墙钟、逐候选读数、胜者与门的算术。</summary>
    internal static string ToMarkdown(StructureSearchResult result)
    {
        var options = result.Options;
        var builder = new StringBuilder();
        builder.AppendLine("# brd-structure-v1 — D6 结构参数坐标搜索");
        builder.AppendLine();
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 生成日期：{options.GeneratedOn}（不读墙钟）");
        builder.AppendLine(CultureInfo.InvariantCulture, $"- 权重：{options.WeightsLabel}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 初始配置：{result.Initial}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 末配置：{result.Final}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 结论：{(result.Frozen ? "冻结现值" : "接受新配置")}；`stopReason={result.StopReason}`{(result.StopReason == "frozen-noise" ? " → **不再搜**" : string.Empty)}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 训练族：{result.Samples.Length} 场 = "
            + $"{result.Samples.Length / (options.SeedTo - options.SeedFrom)} 场 × "
            + $"seeds [{options.SeedFrom}..{options.SeedTo})");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 门：相对增益 > {options.Limits.NoiseLine:P1}；配对 95 % 下界 > 0；"
            + $"Selection / HeldOut 劣化 ≤ {options.Limits.HoldoutDegradationLine:P1}；"
            + $"单配置墙钟 ≤ {options.Limits.WallClockLimitMs / 1000.0:0} 秒");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 全程墙钟：{result.WallClockMs / 1000.0:0.0} 秒");
        builder.AppendLine();

        builder.AppendLine("## (a) 网格与实际墙钟");
        builder.AppendLine();
        builder.AppendLine("| config | training aggregate | wall |");
        builder.AppendLine("|---|---:|---:|");
        foreach (var evaluation in result.Evaluations)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"| {evaluation.Config} | {evaluation.Reading.Aggregate:0.00} | "
                + $"{evaluation.Reading.WallClockMs / 1000.0:0.0} s |");
        }

        builder.AppendLine();
        builder.AppendLine("网格："
                           + $"depth [{string.Join(',', options.Grid.Depth)}]，"
                           + $"beamWidth [{string.Join(',', options.Grid.BeamWidth)}]，"
                           + $"ogcdPerSlot [{string.Join(',', options.Grid.OgcdPerSlot)}]，"
                           + $"gcdBranches [{string.Join(',', options.Grid.GcdBranches)}]。"
                           + "一次只动一个坐标，两轮；`ogcdPerSlot > 2` 在执行层与 `OgcdOption` 里仍是两个位置。");
        builder.AppendLine();

        builder.AppendLine("## (b) 逐候选读数（训练族 + 两轴）");
        foreach (var round in result.Rounds)
        {
            builder.AppendLine();
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"### 第 {round.Round} 轮（起点 {round.Starting} → 终点 {round.Ending}）");
            foreach (var coordinate in round.Coordinates)
            {
                builder.AppendLine();
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"**{coordinate.Coordinate}** — 现任 {coordinate.Incumbent}；裁决 `{coordinate.Verdict}`{(coordinate.Winner is { } winner ? $"；胜者 {winner}" : string.Empty)}");
                builder.AppendLine();
                builder.AppendLine("| candidate | train aggregate | gain | paired mean | paired ci95 | n/n_eff | wall | selection | heldOut | gate |");
                builder.AppendLine("|---|---:|---:|---:|---|---:|---:|---:|---:|---|");
                foreach (var candidate in coordinate.Candidates)
                {
                    var selection = candidate.SelectionGain is { } selectionGain
                        ? selectionGain.ToString("+0.000%;-0.000%;0.000%", CultureInfo.InvariantCulture)
                        : "-";
                    var heldOut = candidate.HeldOutGain is { } heldOutGain
                        ? heldOutGain.ToString("+0.000%;-0.000%;0.000%", CultureInfo.InvariantCulture)
                        : "-";
                    var gate = candidate.FullGate is { } full
                        ? (full.Pass ? "PASS" : "FAIL: " + string.Join("+", full.Reasons))
                        : "training-gate: " + string.Join("+", candidate.TrainingGate.Reasons);
                    builder.AppendLine(CultureInfo.InvariantCulture,
                        $"| {candidate.Config} | {candidate.Reading.Aggregate:0.00} | {candidate.TrainingGate.RelativeGain:+0.000%;-0.000%;0.000%} | {candidate.MeanDelta:0.0} | [{candidate.Paired.Lower:0.0}..{candidate.Paired.Upper:0.0}] | {candidate.Paired.Samples}/{candidate.Paired.EffectiveSamples} | {candidate.Reading.WallClockMs / 1000.0:0.0} s | {selection} | {heldOut} | {gate} |");
                }
            }
        }

        builder.AppendLine();
        builder.AppendLine("## (c) 胜者与门的算术");
        builder.AppendLine();
        var finalCandidate = FindFinalCandidate(result);
        if (result.Frozen)
        {
            builder.AppendLine(result.StopReason == "frozen-noise"
                ? "两轮四个坐标的全部候选都落在 0.3 % 噪声线内 ⇒ **冻结现值，不再搜**。"
                : "有候选越过噪声线，但没有一个通过配对下界 / 留出轴 / 墙钟的完整门 ⇒ 冻结现值。");
            // 冻结也要给出门算术：取本轮相对增益最大的候选，逐项写出它为什么没过。
            if (FindBestCandidate(result) is { } best)
            {
                builder.AppendLine();
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"门算术（本次搜索相对增益最大的候选 {best.Config}，未通过）：");
                AppendGateArithmetic(builder, best, options.Limits);
            }
        }
        else if (finalCandidate is not null)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"门算术（被接受的候选 {finalCandidate.Config}）：");
            AppendGateArithmetic(builder, finalCandidate, options.Limits);
        }

        builder.AppendLine();
        builder.AppendLine("## (d) 坐标裁决");
        builder.AppendLine();
        builder.AppendLine("| round | coordinate | incumbent | winner | verdict |");
        builder.AppendLine("|---:|---|---|---|---|");
        foreach (var round in result.Rounds)
        {
            foreach (var coordinate in round.Coordinates)
            {
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"| {round.Round} | {coordinate.Coordinate} | {coordinate.Incumbent} | {(coordinate.Winner is { } winner ? winner.ToString() : "-")} | {coordinate.Verdict} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine("> 门只报告、不决定退出码（与 ceiling / utility 同一条纪律）。"
                           + "`wallClockMs` 是唯一不逐位可复现的字段。");
        return builder.ToString();
    }

    // 末配置若被接受过，找出通往它的那次胜者的读数（补查过两轴的那一行）。
    private static StructureCandidateReport? FindFinalCandidate(StructureSearchResult result)
    {
        StructureCandidateReport? found = null;
        foreach (var round in result.Rounds)
        {
            foreach (var coordinate in round.Coordinates)
            {
                foreach (var candidate in coordinate.Candidates)
                {
                    if (coordinate.Winner is { } winner && candidate.Config == winner && candidate.FullGate is not null)
                        found = candidate;
                }
            }
        }

        return found;
    }

    // 冻结时取"本次搜索相对增益最大的候选"（同一配置只算一次：两轮会看到同一行）：
    // 报告要在没有胜者时也能给出门的算术，而不是只写一句"没赢"。
    private static StructureCandidateReport? FindBestCandidate(StructureSearchResult result)
    {
        StructureCandidateReport? best = null;
        var seen = new HashSet<StructureConfig>();
        foreach (var round in result.Rounds)
        {
            foreach (var coordinate in round.Coordinates)
            {
                foreach (var candidate in coordinate.Candidates)
                {
                    if (!seen.Add(candidate.Config))
                        continue;
                    if (best is null
                        || candidate.TrainingGate.RelativeGain > best.TrainingGate.RelativeGain)
                    {
                        best = candidate;
                    }
                }
            }
        }

        return best;
    }

    // (c) 的逐项门算术：每个子条件单独一行，读的人能自己把 PASS/FAIL 算出来。
    private static void AppendGateArithmetic(
        StringBuilder builder,
        StructureCandidateReport candidate,
        in StructureGateLimits limits)
    {
        var gate = candidate.FullGate ?? candidate.TrainingGate;
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 训练族：aggregate {candidate.Reading.Aggregate:0.00}，相对增益 {gate.RelativeGain:+0.000%;-0.000%;0.000%}（噪声线 {limits.NoiseLine:P1}，严格大于才算过）");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 配对 95 % 区间 [{candidate.Paired.Lower:0.0}..{candidate.Paired.Upper:0.0}]，下界 > 0 = {gate.PairedSignificant}，n={candidate.Paired.Samples}，n_eff={candidate.Paired.EffectiveSamples}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 墙钟 {candidate.Reading.WallClockMs / 1000.0:0.0} 秒 ≤ {limits.WallClockLimitMs / 1000.0:0} 秒 = {gate.WithinWallClock}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- Selection 相对增益 {candidate.SelectionGain:+0.000%;-0.000%;0.000%}，劣化 ≤ {limits.HoldoutDegradationLine:P1} = {gate.SelectionWithinTolerance}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- HeldOut（mix5..8）相对增益 {candidate.HeldOutGain:+0.000%;-0.000%;0.000%}，劣化 ≤ {limits.HoldoutDegradationLine:P1} = {gate.HeldOutWithinTolerance}");
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- 全门 = {(gate.Pass ? "PASS" : "FAIL: " + string.Join("+", gate.Reasons))}");
        if (candidate.Selection is { } selection)
            builder.AppendLine("  Selection 逐场：" + DescribeAxis(selection));
        if (candidate.HeldOut is { } heldOut)
            builder.AppendLine("  HeldOut 逐场：" + DescribeAxis(heldOut));
    }

    private static string DescribeAxis(StructureAxisReading reading)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < reading.Names.Length; index++)
        {
            if (index > 0)
                builder.Append("；");
            builder.Append(CultureInfo.InvariantCulture, $"{reading.Names[index]}={reading.Objectives[index]:0}");
        }

        builder.Append(CultureInfo.InvariantCulture, $"（aggregate {reading.Aggregate:0.00}）");
        return builder.ToString();
    }

    private static string[] SceneNames(StructureSearchResult result)
    {
        var names = new List<string>();
        foreach (var sample in result.Samples)
        {
            if (!names.Contains(sample.Scene.Name, StringComparer.Ordinal))
                names.Add(sample.Scene.Name);
        }

        return [.. names];
    }

    private static Dictionary<string, object?> ConfigJson(StructureConfig config) => new()
    {
        ["depth"] = config.Depth,
        ["beamWidth"] = config.BeamWidth,
        ["ogcdPerSlot"] = config.OgcdPerSlot,
        ["gcdBranches"] = config.GcdBranches,
    };

    private static Dictionary<string, object?> CandidateJson(StructureCandidateReport candidate) => new()
    {
        ["config"] = ConfigJson(candidate.Config),
        ["aggregate"] = candidate.Reading.Aggregate,
        ["meanDelta"] = candidate.MeanDelta,
        ["relativeGain"] = candidate.TrainingGate.RelativeGain,
        ["wallClockMs"] = candidate.Reading.WallClockMs,
        ["paired"] = new Dictionary<string, object?>
        {
            ["mean"] = candidate.Paired.Mean,
            ["lower"] = candidate.Paired.Lower,
            ["upper"] = candidate.Paired.Upper,
            ["resamples"] = candidate.Paired.Resamples,
            ["samples"] = candidate.Paired.Samples,
            ["effectiveSamples"] = candidate.Paired.EffectiveSamples,
        },
        ["trainingGate"] = GateJson(candidate.TrainingGate),
        ["selection"] = candidate.Selection is { } selection ? AxisJson(selection) : null,
        ["selectionGain"] = candidate.SelectionGain,
        ["heldOut"] = candidate.HeldOut is { } heldOut ? AxisJson(heldOut) : null,
        ["heldOutGain"] = candidate.HeldOutGain,
        ["gate"] = candidate.FullGate is { } full ? GateJson(full) : null,
    };

    private static Dictionary<string, object?> AxisJson(StructureAxisReading reading)
    {
        var scenes = new Dictionary<string, object?>(reading.Names.Length);
        for (var index = 0; index < reading.Names.Length; index++)
            scenes[reading.Names[index]] = reading.Objectives[index];
        return new Dictionary<string, object?>
        {
            ["aggregate"] = reading.Aggregate,
            ["scenes"] = scenes,
        };
    }

    private static Dictionary<string, object?> GateJson(StructureGateDecision gate) => new()
    {
        ["pass"] = gate.Pass,
        ["relativeGain"] = gate.RelativeGain,
        ["pairedSignificant"] = gate.PairedSignificant,
        ["clearsNoiseLine"] = gate.ClearsNoiseLine,
        ["withinWallClock"] = gate.WithinWallClock,
        ["holdoutChecked"] = gate.HoldoutChecked,
        ["selectionWithinTolerance"] = gate.SelectionWithinTolerance,
        ["heldOutWithinTolerance"] = gate.HeldOutWithinTolerance,
        ["reasons"] = gate.Reasons.ToArray(),
    };

    /// <summary>序列化选项：缩进、无命名策略（键就是字典的键）。</summary>
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
}
