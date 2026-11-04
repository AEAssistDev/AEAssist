using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval e2e`（训练方案 P0.2）：**唯一的端到端采纳尺子**。同一批「副本 × 种子」上，把候选臂与基线臂
/// 各跑一整场（默认 150 秒），按配对差给均值、95% CI、噪声底线与采纳判定。
///
/// <para>
/// 臂的定义：
/// 候选 = <c>--weights</c>（缺省先验）+ 可选 <c>--model</c>（价值模型，走生产装载判据）；
/// 基线 = <c>--against</c> 权重（缺省先验）+ 闭式估值。候选与基线一致时就是**自检**：
/// 世界与搜索都是确定性的，所以每个配对差必须恰好为 0、轨迹签名必须逐位相同，否则这把尺子本身不可信。
/// </para>
/// <para>
/// 种子的含义：boss 轴本身没有随机源，同一副本的 32 场若不加变化就是同一场。这里让每个种子带一份
/// <see cref="TrainingPerturbation"/>（DoT 跳相位 / GCD 余量 / 队友窗起点），**只作用于这条命令内部**
/// （不是 <c>--perturb</c> 开关），两条臂吃到同一份扰动——这是配对的前提。
/// n_eff 取基线臂不同轨迹签名的个数，区间按 <see cref="PairedStats"/> 的设计效应修正，不会把重复场当独立样本。
/// </para>
/// <para>
/// 噪声底线：把种子按先后切成不相交的两半，各自算平均配对差，底线 = 两半均值之差的绝对值。
/// 采纳判定 = 配对差 95% 下界 &gt; 0 且 均值 &gt; 噪声底线 且 硬项不退（违规数、GCD 总数、DoT 覆盖率、空转毫秒）。
/// </para>
/// </summary>
internal static class E2eCommand
{
    private const int DefaultFirstSeed = 10_000;
    private const int DefaultEpisodes = 32;
    private const int DefaultEpisodeMs = 150_000;

    private sealed record ArmReading(
        double Objective,
        int Gcds,
        double DotUptime,
        long WastedBurstMs,
        int Violations,
        string Signature,
        long Calls,
        long Modelled,
        long ClosedForm,
        long Terminal,
        string Actions);

    private sealed record PairReading(string Fight, int Seed, ArmReading Candidate, ArmReading Baseline)
    {
        public double RelativeDelta => (Candidate.Objective - Baseline.Objective) / Math.Max(1d, Baseline.Objective);
    }

    internal static int Run(CliOptions options)
    {
        var from = options.SeedFrom ?? DefaultFirstSeed;
        var to = options.SeedTo ?? (from + DefaultEpisodes);
        if (to - from < 2)
            throw new ArgumentException("--seeds must cover at least 2 seeds (the noise floor needs two disjoint halves).");

        for (var seed = from; seed < to; seed++)
        {
            var split = EpisodeSplits.Of(seed);
            if (!EpisodeSplits.IsTuningAllowed(split))
            {
                throw new ArgumentException(
                    $"seed {seed} is in {split}; eval e2e is an iteration ruler and must not spend sealed/stress seeds.");
            }
        }

        // 整场口径取 150 秒（120 秒一轮循环 + 30 秒多一次爆发期）；`--episode-ms` 显式给了才改。
        var episodeMs = options.EpisodeMsExplicit ? options.Episode.DurationMs : DefaultEpisodeMs;
        var episodeBase = options.Episode with { DurationMs = episodeMs };
        var fights = options.BossList ?? EpisodeScenarios.ReferenceFightNames;
        var scenarios = new List<EpisodeScenario>();
        foreach (var name in fights)
        {
            var found = EpisodeScenarios.Reference().FirstOrDefault(s => s.Name == name);
            if (found.Name is null)
                throw new ArgumentException($"--bosses '{name}' is not a reference fight ({string.Join(",", EpisodeScenarios.ReferenceFightNames)}).");
            // 整场口径：副本轴只截取前 `--episode-ms`（默认 150 秒），不跑完整条十分钟轴。
            scenarios.Add(found with { DurationMs = episodeMs });
        }

        var candidateWeights = GenomeLoader.LoadWeightsOrPrior(options);
        var baselineWeights = options.AgainstPath is { } other ? GenomeLoader.LoadWeights(other) : GenomeLoader.LoadWeightsOrPrior(
            WithoutWeights(options));
        LoadedPlanModel? model = null;
        string modelHash = "none";
        if (options.ModelPath is { } modelPath)
        {
            var bundle = PlanModelBundleSerializer.LoadFile(modelPath);
            var kernel = new BardPlanningKernel(long.MaxValue);
            var environment = PlanModelIdentity.Environment(kernel.CreateStart());
            var verdict = PlanModelBundleLoader.Inspect(bundle, in environment);
            if (!verdict.IsAccepted)
            {
                throw new InvalidDataException(
                    $"the candidate bundle cannot be loaded in this build ({verdict.Rejection}: {verdict.Detail}); "
                    + "measure only what production would accept");
            }

            model = PlanModelBundleLoader.Load(bundle, in environment);
            modelHash = model.Bundle.Hash.ToString() ?? "unknown";
        }

        var selfCheck = model is null && candidateWeights.AsSpan().SequenceEqual(baselineWeights);

        var jobs = new List<(EpisodeScenario Scenario, int Seed)>();
        foreach (var scenario in scenarios)
        {
            for (var seed = from; seed < to; seed++)
                jobs.Add((scenario, seed));
        }

        Console.WriteLine(
            $"e2e fights={string.Join(",", scenarios.Select(s => s.Name))} seeds={from}:{to} "
            + $"episode={episodeMs / 1000.0:0.#}s arms={(selfCheck ? "SELF-CHECK (candidate == baseline)" : "candidate vs closed-form baseline")} "
            + $"model={modelHash}");

        var pairs = new PairReading[jobs.Count];
        Parallel.For(
            0,
            jobs.Count,
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(options.Threads, 1, Environment.ProcessorCount) },
            index =>
            {
                var (scenario, seed) = jobs[index];
                var episode = episodeBase with { PerturbSeed = seed };
                var candidate = RunArm(candidateWeights, model, episode, scenario, seed);
                var baseline = RunArm(baselineWeights, null, episode, scenario, seed);
                pairs[index] = new PairReading(scenario.Name, seed, candidate, baseline);
            });

        return Report(options, pairs, from, to, selfCheck, modelHash, episodeMs);
    }

    // `LoadWeightsOrPrior` 读的是 `--weights`；基线要先验，所以借一份没有权重路径的选项。
    private static CliOptions WithoutWeights(CliOptions options) => CliOptions.Parse(["eval"]);

    private static ArmReading RunArm(
        float[] weights, LoadedPlanModel? model, EpisodeOptions episode, EpisodeScenario scenario, int seed)
    {
        var policy = BardPolicy.Create(episode.ToPolicyOptions(weights, model));
        var perturbation = TrainingPerturbation.For(seed, scenario, scenario.Schedule);
        var result = new BardEpisodeRunner(
                policy, episode.OpenerPlanKey, episode.PullReady, gcdDurationMs: perturbation.GcdDurationMs)
            .Run(episode, scenario);
        var counters = policy.ValueTierCounters;
        return new ArmReading(
            result.ObjectiveValue,
            result.GcdSubmissions,
            result.DotUptime,
            result.WastedBurstMs,
            result.ControlViolations,
            Signature(result),
            counters.Calls,
            counters.Modelled,
            counters.ClosedForm,
            counters.Terminal,
            result.DescribeActions());
    }

    // 轨迹签名：逐发 (时刻, 动作, 是否 GCD) 的 SHA-256 前 12 位十六进制。
    private static string Signature(EpisodeResult result)
    {
        var builder = new StringBuilder(result.Trace.Count * 12);
        foreach (var entry in result.Trace)
            builder.Append(entry.AtMs).Append(':').Append(entry.ActionId).Append(entry.IsGcd ? 'g' : 'o').Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..12].ToLowerInvariant();
    }

    private static int Report(CliOptions options, PairReading[] pairs, int from, int to, bool selfCheck, string modelHash, int episodeMs)
    {
        var inv = CultureInfo.InvariantCulture;
        var midpoint = from + ((to - from) / 2);

        foreach (var group in pairs.GroupBy(p => p.Fight))
        {
            var rows = group.ToArray();
            PrintGroup(group.Key, rows, midpoint);
        }

        Console.WriteLine();
        var pooled = pairs;
        var nEff = Math.Max(1, pooled.Select(p => p.Fight + "|" + p.Baseline.Signature).Distinct().Count());
        var stats = PairedStats.Bootstrap([.. pooled.Select(p => p.RelativeDelta)], effectiveSamples: nEff);
        var first = pooled.Where(p => p.Seed < midpoint).Select(p => p.RelativeDelta).ToArray();
        var second = pooled.Where(p => p.Seed >= midpoint).Select(p => p.RelativeDelta).ToArray();
        var floor = Math.Abs(first.Average() - second.Average());

        Console.WriteLine(
            $"pooled  n={stats.Samples} n_eff={stats.EffectiveSamples} mean={stats.Mean.ToString("+0.000%;-0.000%;0.000%", inv)} "
            + $"95%CI=[{stats.Lower.ToString("+0.000%;-0.000%;0.000%", inv)}, {stats.Upper.ToString("+0.000%;-0.000%;0.000%", inv)}] "
            + $"noise-floor={floor.ToString("0.000%", inv)} (halves {first.Average().ToString("+0.000%;-0.000%;0.000%", inv)} vs {second.Average().ToString("+0.000%;-0.000%;0.000%", inv)})");

        // 硬项：违规与 GCD 总数、DoT 覆盖率、空转毫秒都不许退。
        var violations = pooled.Sum(p => p.Candidate.Violations) - pooled.Sum(p => p.Baseline.Violations);
        var gcds = pooled.Sum(p => p.Candidate.Gcds) - pooled.Sum(p => p.Baseline.Gcds);
        var dot = pooled.Average(p => p.Candidate.DotUptime) - pooled.Average(p => p.Baseline.DotUptime);
        var waste = pooled.Sum(p => p.Candidate.WastedBurstMs) - pooled.Sum(p => p.Baseline.WastedBurstMs);
        var hardOk = violations <= 0 && gcds >= 0 && dot >= -1e-6 && waste <= 0;
        Console.WriteLine(
            $"hard    violations{violations:+0;-0;+0} gcd{gcds:+0;-0;+0} dotUptime{dot.ToString("+0.0000;-0.0000;+0.0000", inv)} "
            + $"wasteBurstMs{waste:+0;-0;+0} => {(hardOk ? "no regression" : "REGRESSION")}");

        // 模型有没有被消费：三档之和必须等于调用数；模型臂的 modelled 为 0 就是"装了没用"。
        var calls = pooled.Sum(p => p.Candidate.Calls);
        var tiers = pooled.Sum(p => p.Candidate.Modelled + p.Candidate.ClosedForm + p.Candidate.Terminal);
        Console.WriteLine(
            $"tiers   candidate calls={calls} terminal={pooled.Sum(p => p.Candidate.Terminal)} "
            + $"modelled={pooled.Sum(p => p.Candidate.Modelled)} closedForm={pooled.Sum(p => p.Candidate.ClosedForm)} "
            + $"sum==calls:{(tiers == calls ? "yes" : "NO")}");

        var distinctCand = pooled.Select(p => p.Fight + p.Seed + p.Candidate.Signature).Distinct().Count();
        var identical = pooled.Count(p => p.Candidate.Signature == p.Baseline.Signature);
        Console.WriteLine($"sigs    candidate==baseline trajectory in {identical}/{pooled.Length} episodes (distinct candidate runs {distinctCand})");

        int exit;
        string verdict;
        if (selfCheck)
        {
            var allZero = pooled.All(p => p.RelativeDelta == 0d && p.Candidate.Signature == p.Baseline.Signature);
            verdict = allZero
                ? "SELF-CHECK PASS: identical arms give identical trajectories and zero deltas (the ruler is deterministic)"
                : "SELF-CHECK FAIL: identical arms diverged -- the ruler is not deterministic, do not trust any reading from it";
            exit = allZero ? 0 : 1;
        }
        else
        {
            var modelOk = options.ModelPath is null || (tiers == calls && pooled.Sum(p => p.Candidate.Modelled) > 0);
            var adopt = stats.Lower > 0 && stats.Mean > floor && hardOk && modelOk;
            verdict = adopt
                ? "ADOPT: paired lower bound > 0, mean above noise floor, hard items intact"
                : $"REJECT: lower>0={stats.Lower > 0} mean>floor={stats.Mean > floor} hard={hardOk} model-consumed={modelOk}";
            exit = adopt ? 0 : 1;
        }

        Console.WriteLine($"verdict {verdict}");

        if (options.JsonPath is { } jsonPath)
        {
            var report = new
            {
                tag = options.Tag ?? string.Empty,
                model = modelHash,
                seeds = new { from, to },
                episodeMs,
                selfCheck,
                pooled = new { stats.Samples, stats.EffectiveSamples, stats.Mean, stats.Lower, stats.Upper, noiseFloor = floor },
                hard = new { violations, gcds, dot, waste, ok = hardOk },
                verdict,
                episodes = pooled.Select(p => new
                {
                    p.Fight,
                    p.Seed,
                    candidate = new { p.Candidate.Objective, p.Candidate.Gcds, p.Candidate.Signature },
                    baseline = new { p.Baseline.Objective, p.Baseline.Gcds, p.Baseline.Signature },
                    delta = p.RelativeDelta,
                }),
            };
            var directory = Path.GetDirectoryName(Path.GetFullPath(jsonPath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"e2e: out={jsonPath}");
        }

        return exit;
    }

    private static void PrintGroup(string fight, PairReading[] rows, int midpoint)
    {
        var inv = CultureInfo.InvariantCulture;
        var nEff = Math.Max(1, rows.Select(p => p.Baseline.Signature).Distinct().Count());
        var stats = PairedStats.Bootstrap([.. rows.Select(p => p.RelativeDelta)], effectiveSamples: nEff);
        var baseline = rows.Average(p => p.Baseline.Objective);
        var candidate = rows.Average(p => p.Candidate.Objective);
        Console.WriteLine(
            $"{fight,-9} n={stats.Samples} n_eff={stats.EffectiveSamples} objective base={baseline:0} cand={candidate:0} "
            + $"delta={stats.Mean.ToString("+0.000%;-0.000%;0.000%", inv)} "
            + $"CI=[{stats.Lower.ToString("+0.000%;-0.000%;0.000%", inv)}, {stats.Upper.ToString("+0.000%;-0.000%;0.000%", inv)}] "
            + $"gcd={rows.Average(p => p.Candidate.Gcds):0.0}/{rows.Average(p => p.Baseline.Gcds):0.0} "
            + $"dot={rows.Average(p => p.Candidate.DotUptime):P1}/{rows.Average(p => p.Baseline.DotUptime):P1} "
            + $"waste={rows.Sum(p => p.Candidate.WastedBurstMs)}/{rows.Sum(p => p.Baseline.WastedBurstMs)}ms "
            + $"violations={rows.Sum(p => p.Candidate.Violations)}/{rows.Sum(p => p.Baseline.Violations)}");
        var first = rows[0];
        Console.WriteLine($"          seed {first.Seed} actions(base): {first.Baseline.Actions}");
    }
}
