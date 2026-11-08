using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 单场 episode 的三条出口：`trace`（逐发时间线）、`run`（按 seed 跑通用 episode）、
/// `bundle`（权重 + 候选空间哈希的可交付文件）。入口是 `EpisodeCommands.Trace` /
/// `RunEpisode` / `ExportBundle`，由 `Program.Main` 分发；评估一律走 `EpisodeEvaluation`。
/// </summary>
internal static class EpisodeCommands
{
    // P6 / M4：把"这一份权重"和它属于哪个候选空间打成一个可拒绝的交付文件。
    // 不给 `--weights` 时导出的是包内先验（10 维 `BardTuning` 基因组），也就是"现在真的会跑的东西"。
    internal static int ExportBundle(CliOptions options)
    {
        var weights = options.WeightsPath is { } path ? GenomeLoader.LoadWeights(path) : BardTuning.Prior.ToWeights();
        var outputPath = options.OutputPath ?? "artifacts/bard-ai/policy.bundle.json";

        var bundle = PolicyBundle.Create(
            weights,
            options.WeightsPath is { } source ? $"weights={source}" : "weights=embedded");

        bundle.Save(outputPath);
        Console.WriteLine($"bundle={outputPath}");
        Console.WriteLine($"hash={bundle.Hash}");
        Console.WriteLine($"catalogHash={bundle.CatalogHash}");
        Console.WriteLine($"weights={bundle.PolicyWeights.Count}");
        return 0;
    }

    // `trace` 只打印前这么多条决策（诊断命令；B4 把轨迹容量按场次放大后，这个上限保持不变）。
    private const int TraceDecisionLimit = 4_096;

    internal static int Trace(CliOptions options)
    {
        var scenario = options.ResolveScenarios(allWhenUnspecified: false)[0];
        // `--model` 必须真正生效（与 `eval kpi` 同口径）：不给则用包里嵌入的那份。
        DirectiveNet? net = null;
        if (options.ModelPath is { } modelPath)
        {
            var resolved = RepositoryPath.Resolve(modelPath);
            if (!DirectiveNet.TryParse(File.ReadAllText(resolved), out net) || net is null)
                throw new ArgumentException($"'{resolved}' is not a valid {DirectiveNet.FormatTag} document.");
        }

        var result = EpisodeEvaluation.Evaluate(GenomeLoader.LoadWeightsOrPrior(options), options.Episode, scenario, net: net);
        Console.WriteLine(result.Summary());
        if (result.ActionCoverage.Count > 0)
            Console.WriteLine(result.DescribeCoverage());
        Console.WriteLine($"-- decisions ({scenario.Name}) --");
        foreach (var decision in result.Decisions.Take(TraceDecisionLimit))
        {
            var gcd = decision.GcdCandidate is { } gcdAction ? $"{gcdAction}:{decision.GcdScore:0.00}" : "-";
            var ogcd = decision.OgcdCandidate is { } ogcdAction ? $"{ogcdAction}:{decision.OgcdScore:0.00}" : "-";
            Console.WriteLine($"{decision.AtMs,7}ms gcd({decision.HasGcd})={gcd} ogcd({decision.HasOgcd})={ogcd}");
        }

        Console.WriteLine("-- submissions --");
        var gauge = result.GaugeAtSubmit;
        for (var i = 0; i < result.Trace.Count; i++)
        {
            var entry = result.Trace[i];
            var g = i < gauge.Count ? $"  sv={gauge[i].SoulVoice} rep={gauge[i].Repertoire}" : string.Empty;
            Console.WriteLine($"{entry.AtMs,7}ms  {(entry.IsGcd ? "G" : "o")}  {EpisodeResult.ActionName(entry.ActionId)}{g}");
        }
        return 0;
    }

    // 通用 episode runner：seed = 确定性场景变体 id，不是随机数。`--seeds=from:to` 逐 seed 跑，
    // 每个 seed 自带不重叠的轨迹文件；`--against` 给出同一批 seed 的配对差值，`--bootstrap` 给 95% 区间。
    internal static int RunEpisode(CliOptions options)
    {
        // `run` 的 episode 只由 `BardPolicy` 驱动；手写对照臂有自己的固定跑道（`eval`/`trace`），
        // 这里不静默退回 AI 先验。
        if (options.Episode.Rotation == TrainerRotation.Handwritten)
            throw new ArgumentException("run supports --rotation=ai only; use eval/trace for the handwritten baseline.");

        var weights = GenomeLoader.LoadWeightsOrPrior(options);
        var from = options.SeedFrom ?? options.Seed;
        var to = options.SeedTo ?? (from + 1);
        if (to <= from)
            throw new ArgumentException("--seeds must be from:to with to > from.");

        if (options.TraceJsonlPath is not null && to - from > 1)
            throw new ArgumentException("--trace-jsonl writes one episode; narrow --seeds to one seed.");

        // 场景由 seed 决定（`EpisodeScenarios.ForSeed`），控制开关只对 `eval`/`baseline` 生效。
        // 静默忽略会让"锁了爆发怎么没差别"这种读数看起来像结论——实测 `run --lock-burst` 与不锁
        // 逐位相同（2026-10-25 门 P0 现场踩到），所以这里必须出声。
        if (options.LockBurst || options.LockDot || options.BanKeys is not null)
            Console.Error.WriteLine(
                "warning: run takes its scenario from the seed; --lock-burst/--lock-dot/--ban are ignored here "
                + "(use eval for controlled scenarios).");

        var baseline = options.AgainstPath is { } againstPath ? GenomeLoader.LoadWeights(againstPath) : null;
        var deltas = new List<double>(to - from);
        // `n_eff` = 这批 seed 里不同的局面有几个：同签名的两场是同一道题，配对区间不能当两个样本。
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = from; seed < to; seed++)
        {
            var split = EpisodeSplits.Of(seed);
            if (options.SplitName is { } splitName && EpisodeSplits.Parse(splitName) != split)
                throw new ArgumentException($"seed {seed} belongs to split {split}, not {splitName}.");

            // sealed/stress 是"只看一次"的读数：拿它们和另一份权重做配对比较 = 调参。
            if ((baseline is not null || options.Bootstrap) && !EpisodeSplits.IsTuningAllowed(split))
            {
                throw new ArgumentException(
                    $"seed {seed} is in {split}; --against/--bootstrap are tuning reads and may not use sealed/stress.");
            }

            var result = EpisodeSuite.Run(
                new EpisodeRunOptions(seed, split, options.Episode, options.TraceJsonlPath, options.Bootstrap),
                weights);
            Console.WriteLine($"{split} seed={seed} objective={result.Objective:0} {result.Episode.Summary()}");
            Console.WriteLine($"  actions: {result.Episode.DescribeActions()}");
            signatures.Add(result.Scenario.Signature());

            if (baseline is not null)
            {
                var baselineResult = EpisodeSuite.Run(new EpisodeRunOptions(seed, split, options.Episode), baseline);
                deltas.Add(result.Objective - baselineResult.Objective);
            }
        }

        if (deltas.Count > 0)
        {
            // 逐 seed 的配对差值：均值/[最小..最大] 是"改动值多少"的可信度。旧注释在这句后面写着
            // "单场方差 ±1%"——那个数没有实测依据；2026-10-25 之前 `ForSeed` 只把 seed 映射到 8 个格子、
            // 40 个 seed 只给出 13 个不同读数，所以现在只认区间：跨 0 就是分不出来。
            Console.WriteLine(
                $"paired deltas: mean={deltas.Average():0.0} min={deltas.Min():0.0} max={deltas.Max():0.0} "
                + $"n={deltas.Count} n_eff={signatures.Count}");
            if (options.Bootstrap)
            {
                var stats = PairedStats.Bootstrap(deltas, effectiveSamples: signatures.Count);
                Console.WriteLine(
                    $"paired bootstrap: mean={stats.Mean:0.0} ci95=[{stats.Lower:0.0}..{stats.Upper:0.0}] "
                    + $"n={stats.Samples} n_eff={stats.EffectiveSamples} narrowing={stats.NarrowingFactor:0.00}x "
                    + $"resamples={stats.Resamples}");
            }
        }

        return 0;
    }
}

