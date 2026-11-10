using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 单场 episode 的两条出口：`trace`（逐发时间线）与 `run`（按 seed 跑通用 episode）。
/// 入口是 `EpisodeCommands.Trace` / `RunEpisode`，由 `Program.Main` 分发；评估一律走 `EpisodeEvaluation`。
/// </summary>
internal static class EpisodeCommands
{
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

        var result = EpisodeEvaluation.Evaluate(options.Episode, scenario, net: net);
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
    // 每个 seed 自带不重叠的轨迹文件。
    internal static int RunEpisode(CliOptions options)
    {
        // `run` 的 episode 只由 `BardPolicy` 驱动；手写对照臂有自己的固定跑道（`eval`/`trace`），
        // 这里不静默退回 AI 先验。
        if (options.Episode.Rotation == TrainerRotation.Handwritten)
            throw new ArgumentException("run supports --rotation=ai only; use eval/trace for the handwritten baseline.");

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

        for (var seed = from; seed < to; seed++)
        {
            var split = EpisodeSplits.Of(seed);
            if (options.SplitName is { } splitName && EpisodeSplits.Parse(splitName) != split)
                throw new ArgumentException($"seed {seed} belongs to split {split}, not {splitName}.");

            var result = EpisodeSuite.Run(
                new EpisodeRunOptions(seed, split, options.Episode, options.TraceJsonlPath));
            Console.WriteLine($"{split} seed={seed} objective={result.Objective:0} {result.Episode.Summary()}");
            Console.WriteLine($"  actions: {result.Episode.DescribeActions()}");
        }

        return 0;
    }
}
