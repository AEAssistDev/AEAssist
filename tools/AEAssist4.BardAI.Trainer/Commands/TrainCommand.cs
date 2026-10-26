using System.Diagnostics;
using System.Globalization;
using AEAssist.ACR.BardAI.Ai;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `train` 这一域：ES 每一代的场景选择、候选评分、`--ruler` 配对尺子、`--sigma-scale` 白化，
/// 以及训练日志的 25 个列名。入口是 `TrainCommand.Train`（由 `Program.Main` 分发）；
/// `TrainLogColumns` 是对外契约（旧日志要能逐列对比），单测直接读它。
/// </summary>
internal static class TrainCommand
{
    // P0.2 的读数：配对差值的均值与 95% 区间，外加 `n` / `n_eff`（不同局面有几个）。
    private readonly record struct RulerReading(double Mean, double Lower, double Upper, int Samples, int Effective)
    {
        public static RulerReading None => new(0, 0, 0, 0, 0);
    }

    // P0.2 的尺子：在**同一批 seed** 上把"候选"与"现任"各跑一遍，配对差值给 95% 区间。
    // 换不换现任只看 `Lower > 0`：选择集分数是单样本，它在最后 40 代自己的跨度就有 0.14 %，
    // 拿它当门等于把噪声当进步（`tools/AEAssist4.BardAI.Trainer/AGENTS.md` 的 P0.2）。
    // 种子局面由 `EpisodeScenarios.ForSeed` 决定：P0.1 去别名之后 40 个 seed 给出 40 个不同签名
    // （objective 层面只有 35~37 个不同读数，因为不同时长常落在同一个 GCD 数上），
    // 所以 `n_eff` 与 `n` 一起打印——不报这两个数，区间有多窄就没人知道。
    private static RulerReading CompareOnRuler(
        float[] candidate,
        float[] incumbent,
        CliOptions options,
        (int From, int To) range)
    {
        var deltas = new List<double>(range.To - range.From);
        var signatures = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = range.From; seed < range.To; seed++)
        {
            var split = EpisodeSplits.Of(seed);
            if (!EpisodeSplits.IsTuningAllowed(split))
                throw new ArgumentException($"--ruler seed {seed} is in {split}; the ruler may not read sealed/stress.");

            var runOptions = new EpisodeRunOptions(seed, split, options.Episode);
            var candidateResult = EpisodeSuite.Run(runOptions, candidate);
            var incumbentResult = EpisodeSuite.Run(runOptions, incumbent);
            deltas.Add(candidateResult.Objective - incumbentResult.Objective);
            signatures.Add(candidateResult.Scenario.Signature());
        }

        var stats = PairedStats.Bootstrap(deltas, effectiveSamples: signatures.Count);
        return new RulerReading(stats.Mean, stats.Lower, stats.Upper, stats.Samples, stats.EffectiveSamples);
    }

    // `--ruler=off` 关掉；`from:to` 换一批 seed（必须是 train/validation，sealed/stress 不许当尺子）。
    private static (int From, int To)? ResolveRuler(string ruler)
    {
        if (ruler.Trim().Equals("off", StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = ruler.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var from) || !int.TryParse(parts[1], out var to) || to <= from)
            throw new ArgumentException("--ruler must be 'off' or 'from:to' with to > from.");
        // 分区在经济代跑起来之前就得验：等第 0 代跑完再抛，等于白花一分钟才知道参数写错了。
        foreach (var seed in new[] { from, to - 1 })
        {
            var split = EpisodeSplits.Of(seed);
            if (!EpisodeSplits.IsTuningAllowed(split))
                throw new ArgumentException($"--ruler seed {seed} is in {split}; the ruler may not read sealed/stress.");
        }

        return (from, to);
    }

    // `--sigma-scale=off|auto|<path>`（P2）：
    //   off  = 各向同性（默认），与 P2 之前逐位相同；
    //   auto = 现量 10 维基因组的敏感度（3 场固定子集、±σ，60 场 episode）并缓存，均值 ≤ 1；
    //   path = 读缓存，不测量（换权重时 `SigmaScale.Load` 会在 stderr 提示指纹不符）。
    // 返回 null 表示"不缩放"：`EvolutionStrategy` 把 null 当作全 1。
    private static float[]? ResolveSigmaScale(CliOptions options, float[] weights)
    {
        var value = options.SigmaScale;
        if (value.Equals("off", StringComparison.OrdinalIgnoreCase))
            return null;

        if (value.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var measured = SigmaScale.Measure(weights, options.Episode, options.Sigma, options.Threads, Console.Out);
            SigmaScale.Save(measured, SigmaScale.DefaultPath);
            Console.WriteLine(SigmaScale.Describe(measured, SigmaScale.DefaultPath));
            // 幅值单独一行：scale 已经被归一化/夹住，判断"白化动了多少"要看原始幅值。
            Console.WriteLine(SigmaScale.DescribeAmplitudes(measured));
            return measured.Scale;
        }

        var loaded = SigmaScale.Load(value, weights);
        Console.WriteLine(SigmaScale.Describe(loaded, value));
        Console.WriteLine(SigmaScale.DescribeAmplitudes(loaded));
        return loaded.Scale;
    }

    // ---- 训练日志 CSV（S6b）----

    // 训练日志的 25 个列名：**顺序与拼写是对外契约**（旧日志要能逐列对比），所以只在这里写一次，
    // 表头与每行的列数由同一个 `CsvTable` 维护。改列 = 改这里 + `Train` 里那一次 `AddRow`。
    // X2 删掉了意图派生的 `switches` / `phase_ms` 两列（训练器的意图计数已不存在）。
    internal static readonly string[] TrainLogColumns =
    [
        "generation", "best", "mean", "global_best", "sigma", "potency", "gcd", "ogcd", "gaps",
        "dot_uptime", "burst_potency", "dot_locked_potency", "banned_potency", "violations",
        "mix1_potency", "mix2_potency", "objective", "own", "party_buff", "raw_potency",
        "ruler_mean", "ruler_lo", "ruler_hi", "ruler_n", "ruler_n_eff",
    ];

    // 行里的数字一律按不变文化格式化：小数点必须写 `.`，否则换台 de-DE 机器整份日志的列都对不上。
    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    internal static int Train(CliOptions options)
    {
        // `--split`/`--seeds` 只属于 seeded `run`：训练的场景来自 `EpisodeScenarios.Training`，
        // 不是 seed 分区。给 train 传这些开关只会让人以为"训练被限制到了某一区"。
        if (options.SplitName is not null || options.SeedFrom is not null)
            throw new ArgumentException("--split/--seeds belong to the seeded `run` mode, not train.");

        Directory.CreateDirectory("artifacts/bard-ai");
        var prior = GenomeLoader.LoadWeightsOrPrior(options);
        // P2：每维步长（白化）。`off` 返回 null = 各向同性，与 P2 之前逐位相同。
        var dimensionScale = ResolveSigmaScale(options, prior);
        var es = new EvolutionStrategy(prior, options.Sigma, options.Lr, options.Population, options.Seed,
            dimensionScale);
        // 先验也在**同一组场景**上评分：训练从第 0 代的场景集合出发，起跑分才有可比性。
        var (priorFitness, priorResults) = EpisodeEvaluation.EvaluateAll(prior, options.Episode, ScenariosFor(options, 0));
        var priorFree = priorResults[0];
        Console.WriteLine($"prior: {priorFree.Summary()}");
        Console.WriteLine($"prior fitness={priorFitness:0} (weighted across {priorResults.Length} scenarios)");

        // 全局 best **只在固定选择集上评**（`EpisodeScenarios.Selection`）：轮换禁用名单只服务这一代的
        // 梯度，拿它跨代比大小等于每代换一把尺（`docs/contracts/objective-v2.md` §3）。
        var selectionScenarios = EpisodeScenarios.Selection();
        var (priorSelection, _) = EpisodeEvaluation.EvaluateAll(prior, options.Episode, selectionScenarios);
        Console.WriteLine($"prior selection={priorSelection:0} (fixed set of {selectionScenarios.Length} scenarios)");

        var bestWeights = (float[])prior.Clone();
        var bestSelection = priorSelection;
        // P0.2 的尺子：给了区间就**每代在那一批 seed 上配对比较**，只有 95% 下界 > 0 才换现任。
        // 关掉它（`--ruler=off`）就退回"选择集分数严格变大就换"——那道门只有 1 个样本。
        var rulerRange = ResolveRuler(options.Ruler);
        Console.WriteLine(rulerRange is { } r
            ? $"ruler: {r.To - r.From} seeds [{r.From}..{r.To}) paired against the incumbent each generation"
            : "ruler: off (selection score only -- 1 sample, do not trust deltas below 0.3%)");
        // P0.3：训练族的每一场都钉一份固定运气，同一代里所有候选共享同一批脚本（去噪声），逐代轮换剖面。
        Console.WriteLine($"proc: {EpisodeScenarios.LuckProfileCount} fixed luck profiles, one pinned per scene, "
                          + $"rotated per generation (variant = (scene + generation) % {EpisodeScenarios.LuckProfileCount})");
        // C5：训练期扰动。先把 (seed, 场景) 的偏移逐场打出来——同一代里所有候选共享同一组偏移，
        // 候选之间的差异只剩权重；评估命令看不到这些行（它们根本不接受 --perturb）。
        if (options.Episode.PerturbSeed is { } perturbSeed)
        {
            Console.WriteLine($"perturb: seed={perturbSeed} (training only; eval/run/trace never perturb)");
            foreach (var scenario in ScenariosFor(options, 0))
                Console.WriteLine($"  perturb {scenario.Name}: {TrainingPerturbation.For(perturbSeed, scenario).Describe()}");
        }
        // C3：队友 buff 相位（只 train）。先打装载摘要，再逐场打解析结果——没有匹配副本的场景在这里
        // 被写明"退回默认 5000ms"，不是静默忽略；有匹配但样本不足（`n < 10`）的也一样写明。
        if (options.Episode.PartyBuffs is { } partyBuffs)
        {
            Console.WriteLine($"{partyBuffs.DescribeLoad()} (training only; eval/run/trace/baseline never read it)");
            foreach (var scenario in ScenariosFor(options, 0))
                Console.WriteLine($"  party-buffs {partyBuffs.Describe(scenario.Name)}");
        }
        // 日志跟着 `--out` 走：两条训练同时跑（例如 A/B 两种 σ 方案）时，共用一个固定文件名
        // 会让后启动的那条把前一条的曲线覆盖掉，而两边的 stdout 却都"看着正常"。
        var logPath = options.OutputPath is { } outputPathForLog
            ? Path.ChangeExtension(outputPathForLog, ".csv")
            : Path.Combine("artifacts", "bard-ai", "train-log.csv");
        using var log = new StreamWriter(logPath, append: false);
        // 表头与行共用同一份列名：少一个逗号会在 `AddRow` 当场抛，不会再写出"表头 27 列、行 26 列"。
        var csv = new CsvTable(TrainLogColumns);
        var stopwatch = Stopwatch.StartNew();

        for (var generation = 0; generation < options.Generations; generation++)
        {
            var scenarios = ScenariosFor(options, generation);
            var candidates = es.Ask();
            var fitness = new double[candidates.Length];
            var results = new EpisodeResult[candidates.Length][];
            Parallel.For(0, candidates.Length,
                new ParallelOptions { MaxDegreeOfParallelism = options.Threads },
                index =>
                {
                    // 每个候选自己的 policy/世界/调度器，**四个场景共用同一个 policy**：
                    // 场景只改控制状态，策略权重与观测口径完全相同。
                    var (objective, perScenario) = EpisodeEvaluation.EvaluateAll(candidates[index], options.Episode, scenarios);
                    fitness[index] = objective;
                    results[index] = perScenario;
                });

            var generationBest = es.Tell(candidates, fitness);
            var bestIndex = Array.IndexOf(fitness, generationBest);
            var bestRun = results[bestIndex];
            // 每代只把**这一代最好的那个候选**放到选择集上评一次（5 场，不是 5×种群）。
            var (selection, _) = EpisodeEvaluation.EvaluateAll(candidates[bestIndex], options.Episode, selectionScenarios);
            // 换不换现任**不由选择集分数决定**：那道门是一把单样本尺，最后 40 代它自己的跨度就有 0.14 %。
            // 给了 ruler 就只看配对差值的 95% 下界；唯一下界 > 0 才换，换的时候把选择集分数记成新基准。
            var ruler = rulerRange is { } range
                ? CompareOnRuler(candidates[bestIndex], bestWeights, options, range)
                : RulerReading.None;
            if (rulerRange is null ? selection > bestSelection : ruler.Lower > 0)
            {
                bestSelection = selection;
                bestWeights = (float[])candidates[bestIndex].Clone();
            }

            var free = bestRun[0];
            var violations = bestRun.Sum(run => run.ControlViolations);
            // 25 个字段按 `TrainLogColumns` 的顺序给；`--ruler=off` 时五个 ruler 列是空串
            // （原来那串手写的 ",,,,," 已删除——空串由 `CsvTable` 照常当空字段写出去）。
            csv.AddRow(
                generation.ToString(CultureInfo.InvariantCulture),
                Inv($"{generationBest:0.###}"),
                Inv($"{fitness.Average():0.###}"),
                Inv($"{bestSelection:0.###}"),
                Inv($"{es.Sigma:0.0000}"),
                Inv($"{free.TotalPotency:0}"),
                free.GcdSubmissions.ToString(CultureInfo.InvariantCulture),
                free.OgcdSubmissions.ToString(CultureInfo.InvariantCulture),
                free.GcdGaps.ToString(CultureInfo.InvariantCulture),
                Inv($"{free.DotUptime:0.000}"),
                Inv($"{PotencyAt(bestRun, 1):0}"),
                Inv($"{PotencyAt(bestRun, 2):0}"),
                Inv($"{PotencyAt(bestRun, 3):0}"),
                violations.ToString(CultureInfo.InvariantCulture),
                Inv($"{PotencyAt(bestRun, 4):0}"),
                Inv($"{PotencyAt(bestRun, 5):0}"),
                Inv($"{free.ObjectiveValue:0}"),
                Inv($"{free.ExpectedDamage:0}"),
                Inv($"{free.PartyBuffDamage:0}"),
                Inv($"{free.TotalPotency:0}"),
                rulerRange is null ? string.Empty : Inv($"{ruler.Mean:0.0}"),
                rulerRange is null ? string.Empty : Inv($"{ruler.Lower:0.0}"),
                rulerRange is null ? string.Empty : Inv($"{ruler.Upper:0.0}"),
                rulerRange is null ? string.Empty : ruler.Samples.ToString(CultureInfo.InvariantCulture),
                rulerRange is null ? string.Empty : ruler.Effective.ToString(CultureInfo.InvariantCulture));
            // 每代续写一次（`WriteTo` 表头只写一次）：被杀时盘上已有到当前代的曲线。
            csv.WriteTo(log);
            log.Flush();

            if (generation % options.LogEvery == 0 || generation == options.Generations - 1)
            {
                Console.WriteLine(
                    $"gen {generation,4}: best={generationBest,9:0} mean={fitness.Average(),9:0} "
                    + $"selection={selection,9:0} bestSelection={bestSelection,9:0} "
                    + (rulerRange is null
                        ? "-- "
                        : $"ruler ci95=[{ruler.Lower:0.0}..{ruler.Upper:0.0}] n_eff={ruler.Effective}/{ruler.Samples} ")
                    + $"sigma={es.Sigma:0.0000} free={free.TotalPotency:0}/{free.DamageDealt:0} "
                    + $"gcd={free.GcdSubmissions} gaps={free.GcdGaps} dot={free.DotUptime:P0} "
                    + $"burst={PotencyAt(bestRun, 1):0} nodot={PotencyAt(bestRun, 2):0} ban={PotencyAt(bestRun, 3):0} mix={PotencyAt(bestRun, 4):0}/{PotencyAt(bestRun, 5):0} "
                    + $"viol={violations} elapsed={stopwatch.Elapsed:hh\\:mm\\:ss}");
            }
        }

        // 均值 θ 通常比任何一个采样点都稳：在**同一个选择集**上单独评一次，再由 ruler 判它是否能取代现任。
        var (thetaSelection, thetaResults) = EpisodeEvaluation.EvaluateAll(es.Theta, options.Episode, selectionScenarios);
        Console.WriteLine($"mean theta: {thetaResults[0].Summary()}");
        Console.WriteLine($"mean selection={thetaSelection:0} (best sample {bestSelection:0})");
        var thetaRuler = rulerRange is { } thetaRange
            ? CompareOnRuler(es.Theta, bestWeights, options, thetaRange)
            : RulerReading.None;
        var previousBestSelection = bestSelection;
        if (rulerRange is null ? thetaSelection >= bestSelection : thetaRuler.Lower > 0)
        {
            bestWeights = (float[])es.Theta.Clone();
            bestSelection = thetaSelection;
            // `--ruler=off` 时 `thetaRuler` 是空读数：再打一行 `ci95=[0.0..0.0] n_eff=0/0` 只会骗人。
            Console.WriteLine(rulerRange is null
                ? $"mean theta wins: selection {thetaSelection:0} >= {previousBestSelection:0} (ruler off)"
                : $"mean theta wins: paired ci95=[{thetaRuler.Lower:0.0}..{thetaRuler.Upper:0.0}] "
                  + $"n_eff={thetaRuler.Effective}/{thetaRuler.Samples}");
        }

        // 报告与元数据用**固定的四个标准场景**：训练末代的禁用名单是轮换出来的，写进产物不可复现。
        var (_, standard) = EpisodeEvaluation.EvaluateAll(bestWeights, options.Episode, EpisodeScenarios.Standard);
        var freeResult = standard[0];
        var metadata = $"trained {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z | selection={bestSelection:0} | {freeResult.Summary()} "
                       + $"| burst={standard[1].TotalPotency:0} nodot={standard[2].TotalPotency:0} ban={standard[3].TotalPotency:0}";
        var json = PolicyWeightsJson.ToJson(bestWeights, metadata);
        var output = options.OutputPath ?? Path.Combine("artifacts", "bard-ai", "genome.json");
        File.WriteAllText(output, json);
        Console.WriteLine($"wrote {output}");
        if (options.ExportPath is { } export)
        {
            File.WriteAllText(export, json);
            Console.WriteLine($"exported {export}");
        }

        Console.WriteLine($"best: {freeResult.Summary()}");
        Console.WriteLine($"best actions: {freeResult.DescribeActions()}");
        foreach (var result in standard)
        {
            Console.WriteLine($"  {result.Scenario}: potency={result.TotalPotency:0} damage={result.DamageDealt:0} "
                              + $"gcd={result.GcdSubmissions} dot={result.DotUptime:P0} violations={result.ControlViolations}");
        }

        // 留出场次（`mix3`/`mix4`）：训练里从没出现过的时间轴。**这两个数才是"泛化"的读数**，
        // 训练集上的分数只说明拟合得好不好。判据看威力（伤害里的暴击/直击是确定性节拍）。
        var (_, heldOut) = EpisodeEvaluation.EvaluateAll(bestWeights, options.Episode, EpisodeScenarios.HeldOut);
        for (var index = 0; index < heldOut.Length; index++)
        {
            var result = heldOut[index];
            var blind = EpisodeEvaluation.Evaluate(bestWeights, options.Episode with { FeedTimeline = false }, EpisodeScenarios.HeldOut[index]);
            var gain = (result.TotalPotency - blind.TotalPotency) / Math.Max(1f, blind.TotalPotency);
            Console.WriteLine($"held-out {result.Scenario}: potency={result.TotalPotency:0} "
                              + $"damage={result.DamageDealt:0} gcd={result.GcdSubmissions} "
                              + $"no-timeline={blind.TotalPotency:0} (timeline {gain:+0.0%;-0.0%;0.0%})");
        }

        // P0.3：同一份权重在**固定选择集**上分别钉死三档运气，极差就是"这份权重有多依赖运气"。
        // 场景内容一个字不动，只克隆出带脚本的副本；评分仍走 `EvaluateAll` → `EpisodeSuite.Aggregate`，
        // 不新增评测路径（选择集的场景集合、权重与聚合方式都和上面那几次完全相同）。
        var profileScores = new double[EpisodeScenarios.LuckProfileCount];
        for (var index = 0; index < profileScores.Length; index++)
        {
            var script = EpisodeScenarios.LuckProfiles[index];
            var scenarios = selectionScenarios.Select(scenario => scenario with { ProcScript = script }).ToArray();
            profileScores[index] = EpisodeEvaluation.EvaluateAll(bestWeights, options.Episode, scenarios).Objective;
        }

        var profileMin = profileScores.Min();
        var profileMax = profileScores.Max();
        var profileMean = profileScores.Average();
        var profileSpread = profileMean > 0 ? (profileMax - profileMin) / profileMean * 100 : 0;
        Console.WriteLine($"proc profiles: min={profileMin:0} mean={profileMean:0} max={profileMax:0} "
                          + $"spread={profileSpread:0.0}%");

        return 0;
    }

    // 训练一代用哪些场景。`--free-only` 是给"第二阶段微调"用的：已经从混合场景训过一版，
    // 再单独把正常循环往上推一点，然后自己核对受限场景退了多少。
    // `--death-family`（S7）把候选 fitness 换成 `TrainingWithDeaths()`：shipped 的 `Training(0, 0)`
    // 一动不动，只加三条显式死亡轴（14 场）；选优仍然是 `Selection()`，与 shipped 训练共用同一把尺。
    private static EpisodeScenario[] ScenariosFor(CliOptions options, int generation) =>
        options.FreeOnly
            ? [EpisodeScenario.Free]
            : options.DeathFamily
                ? EpisodeScenarios.TrainingWithDeaths()
                : EpisodeScenarios.Training(generation, options.Seed);

    // 报告用：场景集合里没有那一档时打 0，而不是让日志崩掉。
    private static double PotencyAt(EpisodeResult[] runs, int index) =>
        runs.Length > index ? runs[index].TotalPotency : 0;
}
