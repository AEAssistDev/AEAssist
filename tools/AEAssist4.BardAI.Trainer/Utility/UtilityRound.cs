using System.Globalization;
using System.Text;
using System.Text.Json;
using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Ai;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>D4 一轮的全部输入（`eval utility` 的纯值面）。</summary>
internal sealed record UtilityRoundOptions(
    string GeneratedOn,
    IReadOnlyList<CeilingFight> ComparisonFights,
    int MaxStates,
    int Stride,
    int MaxMonteCarloStates,
    int Iterations,
    double Lambda,
    int HoldoutEvery,
    int Workers,
    int RulerFrom,
    int RulerTo,
    string OutputDirectory,
    BardUtilityModel Model = BardUtilityModel.State);

/// <summary>
/// `eval utility` 的编排（D4）：探索数据集 → V_0 + 拟合值迭代 → 写 `utility.json` / `Utility.g.cs`
/// → **诱导策略**在 D0 的比较集（free + lindwurm）上端到端跑 → 三条判据。
///
/// 口径与计划 §D4 逐条对应：
/// <list type="bullet">
/// <item>**数据**：训练族 11 场（含 `free` 与 `lindwurm` 1.00）。决策点 = 生产轨迹上策略真的交了 GCD
///       的帧；候选面用诊断面（三道资格门关掉）。</item>
/// <item>**方法**：`V_{k+1}(s) = max_a [r + V_k(s')]`，γ = 1、episodic；岭回归线性模型，
///       44 个特征；最多 `--utility-iterations` 轮，留出残差第一次不降就停。</item>
/// <item>**V_0**：采样状态上的 `max_a Q^π(s,a)`（ceiling 式续跑）；没被 MC 抽到的状态退回现行搜索的
///       8 槽最优序列分（"一步替代"）。</item>
/// <item>**诱导策略**：`Utility` 作为叶子（`Damage + V(s)`）跑 `free` + `lindwurm`，与无价值层比。
///       判据①≥ D0 的 80 %（+0.4968 %）、②配对 seed 95 % 下界 &gt; 0、③`dotUptime ≥ 95 %`。</item>
/// </list>
/// **reduced round**：`--utility-max-states` / `--utility-mc-states` / `--utility-stride` /
/// `--utility-iterations` 只缩样、不改算术；报告把实际 cap 与"满轮外推"一起写出来，所有读数带
/// `reducedRound` 标记。
/// </summary>
internal static class UtilityRound
{
    internal const string ReportSchema = "brd-utility-fit-v1";

    /// <summary>跑一轮，写产物并返回退出码（0 = 测完；判据不过不改退出码，与 `eval ceiling` 同一条纪律）。</summary>
    internal static int Run(UtilityRoundOptions options, EpisodeOptions episode, float[] weights)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(weights);
        Directory.CreateDirectory(options.OutputDirectory);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        // 1) 探索数据集：训练族 11 场（含 free / lindwurm 1.00）。
        var datasetFights = EpisodeScenarios.Training(generation: 0, seed: 0)
            .Select(static scenario => new CeilingFight(
                scenario.Name, scenario, EpisodeScenarios.Weight(scenario)))
            .ToArray();
        Console.WriteLine(
            $"eval utility: comparison={string.Join(",", options.ComparisonFights.Select(static fight => fight.Name))} "
            + $"dataset={datasetFights.Length} scenarios (training family) "
            + $"model={BardUtility.ModelName(options.Model)} "
            + $"maxStates={options.MaxStates} stride={options.Stride} mcStates={options.MaxMonteCarloStates} "
            + $"iterations={options.Iterations} lambda={options.Lambda.ToString("0.######", CultureInfo.InvariantCulture)} "
            + $"workers={options.Workers} reduced-round");
        Console.WriteLine("  dataset candidate surface = the diagnostic GCD surface (the three eligibility gates are off).");

        var exploration = UtilitySampler.Explore(
            datasetFights, episode, weights, options.Stride, options.MaxStates,
            options.MaxMonteCarloStates, options.Workers);
        var transitions = exploration.States.Sum(static state => state.Actions.Count);
        Console.WriteLine(
            $"  dataset: states={exploration.States.Count} transitions={transitions} "
            + $"mcRows={exploration.MonteCarlo.Count} decisionPoints={exploration.DecisionPoints} "
            + $"wall={exploration.WallClockMs / 1000.0:0.0}s (mc {exploration.MonteCarloWallClockMs / 1000.0:0.0}s)");

        // 2) 拟合。state = 第一轮的 V_0 + 拟合值迭代（逐字节不变）；advantage = 逐动作 Q 的岭回归。
        UtilityFitResult? fit = null;
        UtilityAdvantageFitResult? advantage = null;
        double[] coefficients;
        if (options.Model == BardUtilityModel.State)
        {
            fit = UtilityFit.Run(
                exploration.States, options.Iterations, options.Lambda, options.HoldoutEvery);
            Console.WriteLine("  fitted value iteration (Bellman residual of V_k, MSE in damage^2):");
            foreach (var row in fit.Rows)
            {
                Console.WriteLine(
                    $"    iter {row.Iteration,2}: bellman train={row.TrainBellmanResidual,14:0.###} "
                    + $"holdout={row.HoldoutBellmanResidual,14:0.###} n={row.TrainStates}/{row.HoldoutStates} "
                    + $"fit={row.FitResidual,12:0.###} max|beta|={row.MaxAbsCoefficient:0.###}");
            }

            if (fit.StoppedAtIteration > 0)
            {
                Console.WriteLine(
                    $"  stopped at iteration {fit.StoppedAtIteration}: the held-out residual stopped decreasing; "
                    + $"kept the best iteration ({fit.Rows.Count - 1}).");
            }

            coefficients = fit.Coefficients;
        }
        else
        {
            advantage = UtilityAdvantageFit.Run(
                exploration.States, exploration.MonteCarlo, options.Lambda, options.HoldoutEvery);
            Console.WriteLine(
                $"  action-conditioned ridge (per-action Monte-Carlo Q targets): rows={advantage.Rows} "
                + $"states={advantage.States} holdout={advantage.HoldoutRows}/{advantage.HoldoutStates} "
                + $"unknownActions={advantage.UnknownActions}");
            WriteAdvantageScore("train", advantage.Train);
            WriteAdvantageScore("holdout", advantage.Holdout);
            Console.WriteLine("  DoT interaction coefficients (sign check; negative on remaining is the correct");
            Console.WriteLine("  'refresh less when the DoT still has time left' direction):");
            foreach (var (name, value) in UtilityAdvantageFit.ActionCoefficients(advantage.Coefficients))
            {
                if (name.Contains("Dot", StringComparison.Ordinal)
                    || name.Contains("Caustic", StringComparison.Ordinal)
                    || name.Contains("Storm", StringComparison.Ordinal)
                    || name.Contains("IronJaws", StringComparison.Ordinal))
                {
                    Console.WriteLine($"    {name,-38} {value,14:0.####}");
                }
            }

            coefficients = advantage.Coefficients;
        }

        var utilityHash = UtilityDocument.ComputeHash(
            BardUtility.FactsHashOf(options.Model), coefficients, options.Model);
        var utility = new BardUtility(options.Model, coefficients);

        // 3) Monte-Carlo 校验 + 证据（state 的 V_0 读数；advantage 的拟合读数在上面）。
        var monteCarlo = SummarizeMonteCarlo(exploration);
        var v0 = fit is null
            ? null
            : SummarizeV0(exploration.States, fit.V0Coefficients, coefficients);
        var gate = EvaluateInduced(options, episode, weights, utility);
        clock.Stop();
        var reduced = BuildReducedRound(options, exploration, transitions, gate);
        var payload = BuildReport(
            options, exploration, transitions, fit, advantage, coefficients, utilityHash, v0, monteCarlo, gate,
            reduced, clock.ElapsedMilliseconds);

        // 4) 落盘：utility.json / Utility.g.cs / fit.json / fit.md。utility.json 不含墙钟，同输入逐字节相同。
        UtilityDocument.Write(
            options.OutputDirectory,
            coefficients,
            BardUtility.FactsHashOf(options.Model),
            utilityHash,
            options.GeneratedOn,
            fit?.Rows.Count ?? 1,
            exploration.States.Count,
            transitions,
            BuildModelDiagnostics(options, exploration, transitions, fit, advantage, v0, monteCarlo),
            options.Model);
        var jsonPath = Path.Combine(options.OutputDirectory, "fit.json");
        var markdownPath = Path.Combine(options.OutputDirectory, "fit.md");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(markdownPath, BuildMarkdown(payload, fit, advantage, gate));

        Console.WriteLine();
        if (v0 is not null)
        {
            Console.WriteLine($"  V_0 target = max_a Q^pi(s,a) from the ceiling-style continuations where sampled, "
                              + $"else the current search's 8-slot score; r2={v0.V0R2:0.0000} n={v0.States} "
                              + $"(mc={v0.MonteCarloStates}/search={v0.SearchStates})");
            Console.WriteLine($"  Monte-Carlo check: n={monteCarlo.States} states / {monteCarlo.Rows} rollouts "
                              + $"searchMean={monteCarlo.SearchMean:0.0} mcBestMean={monteCarlo.McMean:0.0} "
                              + $"ratio={monteCarlo.Ratio:0.000} r={monteCarlo.Correlation:0.000}");
        }
        else if (advantage is not null)
        {
            Console.WriteLine($"  Monte-Carlo targets: n={advantage.Rows} per-action Q rows over "
                              + $"{advantage.States} states ({monteCarlo.Rows} rollouts, "
                              + $"{advantage.HoldoutRows} held-out rows / {advantage.HoldoutStates} states)");
        }
        Console.WriteLine();
        Console.WriteLine("  induced policy (free + lindwurm, 120 s aggregate):");
        foreach (var fight in gate.Fights)
        {
            Console.WriteLine(
                $"    {fight.Fight,-9} baseline={fight.BaselineObjective,10:0.0} utility={fight.UtilityObjective,10:0.0} "
                + $"gain={fight.Gain:+0.000%;-0.000%;0.000%} dotUptime={fight.DotUptime:P2} "
                + $"violations={fight.ControlViolations} gcd={fight.GcdSubmissions} ogcd={fight.OgcdSubmissions}");
        }

        Console.WriteLine(
            gate.PairedEvaluated
                ? $"  paired ruler seeds {options.RulerFrom}:{options.RulerTo} -> "
                  + $"mean={gate.Paired.Mean:0.0} ci95=[{gate.Paired.Lower:0.0}..{gate.Paired.Upper:0.0}] "
                  + $"n={gate.Paired.Samples} n_eff={gate.Paired.EffectiveSamples}"
                : "  paired ruler off (--utility-ruler=off) -> criterion 2 not evaluated; the gate stays closed");
        Console.WriteLine($"  {gate.Gate.Describe()}");
        Console.WriteLine($"  utilityHash={utilityHash}");
        Console.WriteLine($"  -> {Path.Combine(options.OutputDirectory, "utility.json")}");
        Console.WriteLine($"  -> {Path.Combine(options.OutputDirectory, "Utility.g.cs")}");
        Console.WriteLine($"  -> {jsonPath}");
        Console.WriteLine($"  -> {markdownPath}");
        Console.WriteLine($"  wall clock: {clock.ElapsedMilliseconds / 1000.0:0.0}s (reduced-round)");
        return 0;
    }

    // ---------------------------------------------------------------- 诱导策略 + 门

    private static InducedGateReading EvaluateInduced(
        UtilityRoundOptions options,
        EpisodeOptions episode,
        float[] weights,
        BardUtility utility)
    {
        var fights = options.ComparisonFights;
        var readings = new List<InducedFightReading>(fights.Count);
        foreach (var fight in fights)
        {
            Console.WriteLine($"  induced arm: {fight.Name} ...");
            var baseline = CeilingHarness.RunBaseline(fight, episode, weights, onGcdCandidates: null);
            var arm = CeilingHarness.RunBaseline(
                fight, episode with { Utility = utility }, weights, onGcdCandidates: null);
            var gain = baseline.ObjectiveValue > 0d
                ? (arm.ObjectiveValue - baseline.ObjectiveValue) / baseline.ObjectiveValue
                : 0d;
            readings.Add(new InducedFightReading(
                fight.Name,
                fight.DurationMs,
                EpisodeScenarios.Weight(fight.Scenario),
                baseline.ObjectiveValue,
                arm.ObjectiveValue,
                gain,
                arm.DotUptime,
                arm.ControlViolations,
                arm.GcdSubmissions,
                arm.OgcdSubmissions,
                baseline.DotUptime,
                baseline.ControlViolations));
        }

        var combinedGain = UtilityGateArithmetic.CombinedRelativeGain(
            readings.Select(static reading => reading.Weight).ToArray(),
            readings.Select(static reading => reading.BaselineObjective).ToArray(),
            readings.Select(static reading => reading.UtilityObjective).ToArray(),
            readings.Select(static reading => reading.DurationMs).ToArray());
        var minDot = readings.Min(static reading => reading.DotUptime);
        var maxViolations = readings.Max(static reading => Math.Max(
            reading.ControlViolations, reading.BaselineControlViolations));

        // 判据②：**同一批 seed** 上两条策略各跑一遍，配对差值的 95 % bootstrap 下界。
        // `--utility-ruler=off` 时判据②**不评**：用 NaN 作哨兵（`lower > 0` 必为 false，门不会
        // 因为"没评"而放行），而不是让空样本进 Bootstrap 崩掉（E1 演练在 2026-10-26 撞到过）。
        PairedBootstrapResult paired;
        if (options.RulerTo > options.RulerFrom)
        {
            var deltas = new List<double>(options.RulerTo - options.RulerFrom);
            var signatures = new HashSet<string>(StringComparer.Ordinal);
            for (var seed = options.RulerFrom; seed < options.RulerTo; seed++)
            {
                var split = EpisodeSplits.Of(seed);
                if (!EpisodeSplits.IsTuningAllowed(split))
                    throw new ArgumentException($"ruler seed {seed} is in {split}; the ruler may not read sealed/stress.");
                var runOptions = new EpisodeRunOptions(seed, split, episode);
                var baseline = EpisodeSuite.Run(runOptions, weights);
                var arm = EpisodeSuite.Run(new EpisodeRunOptions(seed, split, episode with { Utility = utility }), weights);
                deltas.Add(arm.Objective - baseline.Objective);
                signatures.Add(arm.Scenario.Signature());
            }

            paired = PairedStats.Bootstrap(deltas, effectiveSamples: signatures.Count);
        }
        else
        {
            paired = new PairedBootstrapResult(-1d, -1d, -1d, 0, 0, 0);
        }

        var gate = UtilityGateArithmetic.Decide(combinedGain, paired.Lower, minDot, maxViolations, pairedEvaluated: options.RulerTo > options.RulerFrom);
        return new InducedGateReading(readings, paired, gate, combinedGain, minDot, maxViolations, options.RulerTo > options.RulerFrom);
    }

    // ---------------------------------------------------------------- 证据摘要

    private static MonteCarloSummary SummarizeMonteCarlo(UtilityExploration exploration)
    {
        var byState = new Dictionary<(string Scenario, long AtMs), double>();
        foreach (var row in exploration.MonteCarlo)
        {
            var key = (row.Scenario, row.AtMs);
            if (!byState.TryGetValue(key, out var best) || row.Q > best)
                byState[key] = row.Q;
        }

        var search = new List<double>(byState.Count);
        var mc = new List<double>(byState.Count);
        foreach (var state in exploration.States)
        {
            if (!byState.TryGetValue((state.Scenario, state.AtMs), out var best))
                continue;
            search.Add(state.V0Target);
            mc.Add(best);
        }

        var searchMean = search.Count == 0 ? 0d : search.Average();
        var mcMean = mc.Count == 0 ? 0d : mc.Average();
        var ratio = searchMean > 0d ? mcMean / searchMean : 0d;
        var maxRelative = 0d;
        for (var index = 0; index < search.Count; index++)
        {
            var denominator = Math.Max(1d, Math.Abs(mc[index]));
            maxRelative = Math.Max(maxRelative, Math.Abs(mc[index] - search[index]) / denominator);
        }

        return new MonteCarloSummary(
            byState.Count, exploration.MonteCarlo.Count, searchMean, mcMean, ratio,
            Correlation(search, mc), maxRelative);
    }

    private static V0Summary SummarizeV0(
        IReadOnlyList<UtilityStateSample> states, double[] v0Coefficients, double[] finalCoefficients)
    {
        var targets = states.Select(static state => state.V0Target).ToArray();
        var v0Predictions = states.Select(state => UtilityFit.Dot(state.Features, v0Coefficients)).ToArray();
        var finalPredictions = states.Select(state => UtilityFit.Dot(state.Features, finalCoefficients)).ToArray();
        return new V0Summary(
            states.Count,
            states.Count(static state => state.V0Source == "mc"),
            states.Count(static state => state.V0Source == "search"),
            R2(v0Predictions, targets),
            R2(finalPredictions, targets),
            targets.Length == 0 ? 0d : targets.Average(),
            v0Predictions.Length == 0 ? 0d : v0Predictions.Average(),
            finalPredictions.Length == 0 ? 0d : finalPredictions.Average());
    }

    private static double R2(IReadOnlyList<double> predictions, IReadOnlyList<double> targets)
    {
        if (targets.Count == 0)
            return 0d;
        var mean = targets.Average();
        var total = 0d;
        var residual = 0d;
        for (var index = 0; index < targets.Count; index++)
        {
            var deviation = targets[index] - mean;
            total += deviation * deviation;
            var error = predictions[index] - targets[index];
            residual += error * error;
        }

        return total <= 0d ? 0d : 1d - (residual / total);
    }

    private static double Correlation(IReadOnlyList<double> left, IReadOnlyList<double> right)
    {
        if (left.Count < 2)
            return 0d;
        var leftMean = left.Average();
        var rightMean = right.Average();
        var covariance = 0d;
        var leftVar = 0d;
        var rightVar = 0d;
        for (var index = 0; index < left.Count; index++)
        {
            var l = left[index] - leftMean;
            var r = right[index] - rightMean;
            covariance += l * r;
            leftVar += l * l;
            rightVar += r * r;
        }

        return leftVar <= 0d || rightVar <= 0d ? 0d : covariance / Math.Sqrt(leftVar * rightVar);
    }

    // ---------------------------------------------------------------- 报告

    private static void WriteAdvantageScore(string label, UtilityAdvantageScore score)
    {
        Console.WriteLine(
            $"    {label,-7}: r2={score.R2:0.0000} rmse={score.Rmse:0.0} contrastR2={score.ContrastR2:0.0000} "
            + $"contrastRmse={score.ContrastRmse:0.0} n={score.Rows}/{score.States} "
            + $"meanY={score.TargetMean:0.0} mean|y|={score.AbsTargetMean:0.0}");
    }

    private static void AppendAdvantageScore(StringBuilder builder, string label, UtilityAdvantageScore score)
    {
        builder.AppendLine($"- {label}：r² = {score.R2:0.0000}，rmse = {score.Rmse:0.0}；"
                           + $"contrast r² = {score.ContrastR2:0.0000}，contrast rmse = {score.ContrastRmse:0.0}；"
                           + $"n = {score.Rows} 行 / {score.States} 状态，mean|y| = {score.AbsTargetMean:0.0}");
    }

    private static Dictionary<string, object?> AdvantageJson(UtilityAdvantageFitResult advantage)
    {
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["rows"] = advantage.Rows,
            ["states"] = advantage.States,
            ["holdoutRows"] = advantage.HoldoutRows,
            ["holdoutStates"] = advantage.HoldoutStates,
            ["unknownActions"] = advantage.UnknownActions,
            ["columns"] = UtilityAdvantageFit.Columns,
            ["train"] = ScoreJson(advantage.Train),
            ["holdout"] = ScoreJson(advantage.Holdout),
            ["actionCoefficients"] = UtilityAdvantageFit.ActionCoefficients(advantage.Coefficients)
                .Select(static item => new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["name"] = item.Name,
                    ["value"] = item.Value,
                    ["unit"] = UtilityDocument.UnitOf(item.Name),
                }).ToArray(),
        };
    }

    private static Dictionary<string, object?> ScoreJson(UtilityAdvantageScore score) =>
        new(StringComparer.Ordinal)
        {
            ["rows"] = score.Rows,
            ["states"] = score.States,
            ["r2"] = score.R2,
            ["rmse"] = score.Rmse,
            ["contrastR2"] = score.ContrastR2,
            ["contrastRmse"] = score.ContrastRmse,
            ["targetMean"] = score.TargetMean,
            ["absTargetMean"] = score.AbsTargetMean,
        };

    private static ReducedRound BuildReducedRound(
        UtilityRoundOptions options, UtilityExploration exploration, int transitions, InducedGateReading gate)
    {
        // 满轮外推：状态 = 全部决策点（stride 1），MC rollout = 状态 × 每状态候选数（用本次子样均值）。
        var mcStates = exploration.MonteCarlo.Count == 0
            ? 0
            : exploration.States.Count(static state => state.Actions.Count > 0);
        var averageCandidates = mcStates > 0 ? exploration.MonteCarlo.Count / (double)mcStates : 0d;
        var fullStates = exploration.DecisionPoints;
        var fullRollouts = (long)Math.Round(fullStates * averageCandidates);
        var ratePerSecond = exploration.MonteCarloWallClockMs > 0
            ? exploration.MonteCarlo.Count / (exploration.MonteCarloWallClockMs / 1_000d)
            : 0d;
        var estimatedHours = ratePerSecond > 0d ? fullRollouts / ratePerSecond / 3_600d : 0d;
        var reduced = options.Stride > 1
                      || (options.MaxStates > 0 && exploration.States.Count >= options.MaxStates)
                      || options.MaxMonteCarloStates < exploration.States.Count
                      || options.Iterations < 20
                      || options.RulerTo - options.RulerFrom < 40;
        return new ReducedRound(
            Reduces: reduced,
            MaxStates: options.MaxStates,
            Stride: options.Stride,
            MaxMonteCarloStates: options.MaxMonteCarloStates,
            Iterations: options.Iterations,
            RulerSeeds: options.RulerTo - options.RulerFrom,
            States: exploration.States.Count,
            Transitions: transitions,
            MonteCarloRollouts: exploration.MonteCarlo.Count,
            FullRoundStates: fullStates,
            FullRoundMonteCarloRollouts: fullRollouts,
            MonteCarloRolloutsPerSecond: ratePerSecond,
            EstimatedFullRoundHours: estimatedHours,
            Label: reduced ? "reduced-round" : "full-round");
    }

    private static Dictionary<string, object?> BuildModelDiagnostics(
        UtilityRoundOptions options,
        UtilityExploration exploration,
        int transitions,
        UtilityFitResult? fit,
        UtilityAdvantageFitResult? advantage,
        V0Summary? v0,
        MonteCarloSummary monteCarlo)
    {
        if (options.Model == BardUtilityModel.State && fit is not null && v0 is not null)
        {
            // 第一轮的诊断块：键与顺序保持不变，state 的 utility.json 因此逐字节不变。
            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["featureCount"] = BardUtilityFeatures.Count,
                ["gates"] = "off (diagnostic GCD surface from BardPolicy.CopyGcdCandidates)",
                ["actionLane"] = "gcd",
                ["lambda"] = options.Lambda,
                ["holdoutEvery"] = options.HoldoutEvery,
                ["requestedIterations"] = options.Iterations,
                ["iterationsRun"] = fit.Rows.Count,
                ["stoppedAtIteration"] = fit.StoppedAtIteration,
                ["v0"] = v0.ToJson(),
                ["iterations"] = fit.Rows.Select(static row => new Dictionary<string, object?>
                {
                    ["iteration"] = row.Iteration,
                    ["trainBellmanResidual"] = row.TrainBellmanResidual,
                    ["holdoutBellmanResidual"] = row.HoldoutBellmanResidual,
                    ["fitResidual"] = row.FitResidual,
                    ["trainStates"] = row.TrainStates,
                    ["holdoutStates"] = row.HoldoutStates,
                    ["maxAbsCoefficient"] = row.MaxAbsCoefficient,
                }).ToArray(),
                ["monteCarlo"] = monteCarlo.ToJson(),
                ["dataset"] = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["scenarios"] = exploration.Scenarios,
                    ["episodes"] = exploration.Episodes,
                    ["states"] = exploration.States.Count,
                    ["transitions"] = transitions,
                    ["decisionPoints"] = exploration.DecisionPoints,
                    ["totalSimulatedMs"] = exploration.TotalSimulatedMs,
                    // 采样参数进产物：两份 `fit.json` 只有这里完全相同才可比（读数不是由墙钟或线程顺序决定的）。
                    ["stride"] = options.Stride,
                    ["maxStates"] = options.MaxStates,
                    ["maxMonteCarloStates"] = options.MaxMonteCarloStates,
                    ["iterations"] = options.Iterations,
                    ["lambda"] = options.Lambda,
                    ["holdoutEvery"] = options.HoldoutEvery,
                },
            };
        }

        ArgumentNullException.ThrowIfNull(advantage);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["model"] = BardUtility.ModelName(options.Model),
            ["featureCount"] = BardUtility.CoefficientCountOf(options.Model),
            ["stateFeatureCount"] = BardUtility.FeatureCount,
            ["actionFeatureCount"] = BardUtility.ActionFeatureCount,
            ["gates"] = "off (diagnostic GCD surface from BardPolicy.CopyGcdCandidates)",
            ["actionLane"] = "gcd",
            ["lambda"] = options.Lambda,
            ["holdoutEvery"] = options.HoldoutEvery,
            ["advantage"] = AdvantageJson(advantage),
            ["monteCarlo"] = monteCarlo.ToJson(),
            ["dataset"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["scenarios"] = exploration.Scenarios,
                ["episodes"] = exploration.Episodes,
                ["states"] = exploration.States.Count,
                ["transitions"] = transitions,
                ["decisionPoints"] = exploration.DecisionPoints,
                ["totalSimulatedMs"] = exploration.TotalSimulatedMs,
                ["stride"] = options.Stride,
                ["maxStates"] = options.MaxStates,
                ["maxMonteCarloStates"] = options.MaxMonteCarloStates,
                ["iterations"] = options.Iterations,
                ["lambda"] = options.Lambda,
                ["holdoutEvery"] = options.HoldoutEvery,
            },
        };
    }

    private static Dictionary<string, object?> BuildReport(
        UtilityRoundOptions options,
        UtilityExploration exploration,
        int transitions,
        UtilityFitResult? fit,
        UtilityAdvantageFitResult? advantage,
        double[] coefficients,
        string utilityHash,
        V0Summary? v0,
        MonteCarloSummary monteCarlo,
        InducedGateReading induced,
        ReducedRound reduced,
        long wallClockMs)
    {
        var featureNames = UtilityDocument.FeaturesFor(options.Model);
        var coefficientRows = new object?[featureNames.Count];
        for (var index = 0; index < coefficientRows.Length; index++)
        {
            var name = featureNames[index];
            coefficientRows[index] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["index"] = index,
                ["name"] = name,
                ["value"] = coefficients[index],
                ["unit"] = UtilityDocument.UnitOf(name),
            };
        }

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["schema"] = ReportSchema,
            ["generatedOn"] = options.GeneratedOn,
        };
        // state 的报告键序保持第一轮原样（不写 model）；advantage 追加 model 与拟合块。
        if (options.Model != BardUtilityModel.State)
            payload["model"] = BardUtility.ModelName(options.Model);
        payload["reducedRound"] = reduced.ToJson();
        payload["dataset"] = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["scenarios"] = exploration.Scenarios,
            ["episodes"] = exploration.Episodes,
            ["states"] = exploration.States.Count,
            ["transitions"] = transitions,
            ["decisionPoints"] = exploration.DecisionPoints,
            ["totalSimulatedMs"] = exploration.TotalSimulatedMs,
            ["gates"] = "off (diagnostic GCD surface)",
            ["actionLane"] = "gcd",
            ["wallClockMs"] = exploration.WallClockMs,
            ["monteCarloWallClockMs"] = exploration.MonteCarloWallClockMs,
        };
        if (options.Model == BardUtilityModel.State && fit is not null && v0 is not null)
        {
            payload["v0"] = v0.ToJson();
            payload["iterations"] = fit.Rows.Select(static row => new Dictionary<string, object?>
            {
                ["iteration"] = row.Iteration,
                ["trainBellmanResidual"] = row.TrainBellmanResidual,
                ["holdoutBellmanResidual"] = row.HoldoutBellmanResidual,
                ["fitResidual"] = row.FitResidual,
                ["trainStates"] = row.TrainStates,
                ["holdoutStates"] = row.HoldoutStates,
                ["maxAbsCoefficient"] = row.MaxAbsCoefficient,
            }).ToArray();
            payload["stoppedAtIteration"] = fit.StoppedAtIteration;
        }

        if (advantage is not null)
            payload["advantage"] = AdvantageJson(advantage);
        payload["coefficients"] = coefficientRows;
        payload["monteCarlo"] = monteCarlo.ToJson();
        payload["utilityHash"] = utilityHash;
        payload["factsHash"] = BardUtility.FactsHashOf(options.Model);
        payload["induced"] = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["fights"] = induced.Fights.Select(static fight => fight.ToJson()).ToArray(),
            ["combinedGain"] = induced.CombinedGain,
            ["minDotUptime"] = induced.MinDotUptime,
            ["maxControlViolations"] = induced.MaxControlViolations,
            ["pairedSeeds"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["from"] = options.RulerFrom,
                ["to"] = options.RulerTo,
                ["evaluated"] = induced.PairedEvaluated,
                ["mean"] = induced.Paired.Mean,
                ["lower"] = induced.Paired.Lower,
                ["upper"] = induced.Paired.Upper,
                ["samples"] = induced.Paired.Samples,
                ["effectiveSamples"] = induced.Paired.EffectiveSamples,
                ["narrowingFactor"] = induced.Paired.NarrowingFactor,
            },
        };
        payload["gate"] = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["pass"] = induced.Gate.Pass,
            ["gainPass"] = induced.Gate.GainPass,
            ["pairedPass"] = induced.Gate.PairedPass,
            ["dotUptimePass"] = induced.Gate.DotUptimePass,
            ["controlViolationsPass"] = induced.Gate.ControlViolationsPass,
            ["combinedGain"] = induced.Gate.CombinedGain,
            ["requiredGain"] = UtilityGateArithmetic.RequiredGain,
            ["d0CombinedGain"] = UtilityGateArithmetic.D0CombinedGain,
            ["pairedLower"] = induced.Gate.PairedLower,
            ["minDotUptime"] = induced.Gate.MinDotUptime,
            ["controlViolations"] = induced.Gate.ControlViolations,
            ["criterion"] = UtilityGateArithmetic.Criterion,
        };
        payload["wallClockMs"] = wallClockMs;
        return payload;
    }

    private static string BuildMarkdown(
        Dictionary<string, object?> payload,
        UtilityFitResult? fit,
        UtilityAdvantageFitResult? advantage,
        InducedGateReading gate)
    {
        var builder = new StringBuilder(8_192);
        builder.AppendLine(payload.TryGetValue("model", out var modelName)
            ? $"# D4 续期价值 `Q(s,a)` — 拟合报告（reduced-round，model = {modelName}）"
            : "# D4 续期价值 `V` — 拟合报告（reduced-round）");
        builder.AppendLine();
        builder.AppendLine($"> schema `{ReportSchema}`；`generatedOn` = {payload["generatedOn"]}；"
                           + $"`utilityHash` = `{payload["utilityHash"]}`。");
        builder.AppendLine("> 本报告是 `eval utility` 的产物；所有读数都在 **reduced-round** cap 下取得，"
                           + "满轮外推见「缩减轮与满轮外推」。");
        builder.AppendLine();
        builder.AppendLine("## 数据集");
        var dataset = (Dictionary<string, object?>)payload["dataset"]!;
        builder.AppendLine($"- 场景：{string.Join(" / ", (IReadOnlyList<string>)dataset["scenarios"]!)}");
        builder.AppendLine($"- states = {dataset["states"]}，transitions = {dataset["transitions"]}，"
                           + $"决策点 = {dataset["decisionPoints"]}，模拟总时长 = {dataset["totalSimulatedMs"]} ms");
        builder.AppendLine($"- 探索面：{dataset["gates"]}；动作 lane = {dataset["actionLane"]}");
        builder.AppendLine();
        if (payload.TryGetValue("v0", out var v0Payload))
        {
            builder.AppendLine("## V_0 与备份残差");
            var v0 = (Dictionary<string, object?>)v0Payload!;
            builder.AppendLine($"- V_0 = {v0["target"]}；r² = {v0["v0R2"]:0.0000}（n = {v0["states"]}："
                               + $"mc = {v0["monteCarloStates"]} / search = {v0["searchStates"]}）");
            builder.AppendLine($"- V_0 目标均值 = {v0["targetMean"]:0.0}；终版 V 均值 = {v0["finalMean"]:0.0}；"
                               + $"终版 V 对 V_0 目标的 r² = {v0["finalR2"]:0.0000}");
            builder.AppendLine();
            builder.AppendLine("| iter | Bellman residual (train) | Bellman residual (holdout) | fit residual | n (train/holdout) | max abs β |");
            builder.AppendLine("|---:|---:|---:|---:|---:|---:|");
            foreach (var row in fit!.Rows)
            {
                builder.AppendLine(
                    $"| {row.Iteration} | {row.TrainBellmanResidual:0.###} | {row.HoldoutBellmanResidual:0.###} | "
                    + $"{row.FitResidual:0.###} | {row.TrainStates}/{row.HoldoutStates} | {row.MaxAbsCoefficient:0.###} |");
            }
        }

        if (advantage is not null)
        {
            builder.AppendLine();
            builder.AppendLine("## 动作条件拟合（逐动作 Monte-Carlo Q）");
            builder.AppendLine($"- rows = {advantage.Rows}（states = {advantage.States}）；"
                               + $"holdout = {advantage.HoldoutRows} 行 / {advantage.HoldoutStates} 状态；"
                               + $"unknownActions = {advantage.UnknownActions}");
            AppendAdvantageScore(builder, "train", advantage.Train);
            AppendAdvantageScore(builder, "holdout", advantage.Holdout);
            builder.AppendLine("- contrast 口径：先减掉每个状态自己的均值，只剩动作之间的差；整体 r² 会被状态水平撑高。");
            builder.AppendLine();
            builder.AppendLine("| action feature | coefficient | unit |");
            builder.AppendLine("|---|---:|---|");
            foreach (var (name, value) in UtilityAdvantageFit.ActionCoefficients(advantage.Coefficients))
            {
                builder.AppendLine($"| `{name}` | {value:0.####} | {UtilityDocument.UnitOf(name)} |");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## 系数（单位 = 每个归一化特征的伤害）");
        builder.AppendLine();
        builder.AppendLine("| # | feature | coefficient | unit |");
        builder.AppendLine("|---:|---|---:|---|");
        foreach (var row in (object?[])payload["coefficients"]!)
        {
            var item = (Dictionary<string, object?>)row!;
            builder.AppendLine(
                $"| {item["index"]} | `{item["name"]}` | {item["value"]:0.####} | {item["unit"]} |");
        }

        builder.AppendLine();
        builder.AppendLine("## Monte-Carlo 校验");
        var mc = (Dictionary<string, object?>)payload["monteCarlo"]!;
        builder.AppendLine($"- n = {mc["states"]} states / {mc["rows"]} rollouts；"
                           + $"searchMean = {mc["searchMean"]:0.0}，mcBestMean = {mc["mcMean"]:0.0}，"
                           + $"ratio = {mc["ratio"]:0.000}，r = {mc["correlation"]:0.000}，"
                           + $"maxRelDiff = {mc["maxAbsRelativeDiff"]:0.000}");
        builder.AppendLine(advantage is null
            ? "- MC 只做校验，不进 FVI 的拟合目标。"
            : "- 逐动作 MC 的 Q 行就是本轮的拟合目标（状态主项吸收水平，动作系数由同一状态内的对照识别）。");
        builder.AppendLine();
        builder.AppendLine("## 诱导策略（free + lindwurm，120 秒折算）");
        builder.AppendLine();
        builder.AppendLine("| fight | baseline | utility | gain | dotUptime | violations | gcd | ogcd |");
        builder.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var fight in gate.Fights)
        {
            builder.AppendLine(
                $"| {fight.Fight} | {fight.BaselineObjective:0.0} | {fight.UtilityObjective:0.0} | "
                + $"{fight.Gain:+0.000%;-0.000%;0.000%} | {fight.DotUptime:P2} | {fight.ControlViolations} | "
                + $"{fight.GcdSubmissions} | {fight.OgcdSubmissions} |");
        }

        builder.AppendLine();
        builder.AppendLine($"- combined gain = {gate.CombinedGain:+0.000%;-0.000%;0.000%}；"
                           + $"判据①门槛 = {UtilityGateArithmetic.RequiredGain:+0.000%;-0.000%;0.000%}");
        builder.AppendLine($"- 配对 seed（{gate.Paired.Samples} 个，n_eff = {gate.Paired.EffectiveSamples}）："
                           + $"mean = {gate.Paired.Mean:0.0}，ci95 = [{gate.Paired.Lower:0.0} .. {gate.Paired.Upper:0.0}]，"
                           + $"narrowing = {gate.Paired.NarrowingFactor:0.00}×");
        builder.AppendLine($"- {gate.Gate.Describe()}");
        builder.AppendLine();
        builder.AppendLine("## 缩减轮与满轮外推");
        var reduced = (Dictionary<string, object?>)payload["reducedRound"]!;
        builder.AppendLine($"- cap：maxStates = {reduced["maxStates"]}，stride = {reduced["stride"]}，"
                           + $"mcStates = {reduced["maxMonteCarloStates"]}，iterations = {reduced["iterations"]}，"
                           + $"rulerSeeds = {reduced["rulerSeeds"]}");
        builder.AppendLine($"- 实得：states = {reduced["states"]}，transitions = {reduced["transitions"]}，"
                           + $"MC rollouts = {reduced["monteCarloRollouts"]}");
        builder.AppendLine($"- 满轮（stride 1、全部决策点）：states ≈ {reduced["fullRoundStates"]}，"
                           + $"MC rollouts ≈ {reduced["fullRoundMonteCarloRollouts"]}；"
                           + $"按本次 MC 吞吐 {reduced["monteCarloRolloutsPerSecond"]:0.00} rollouts/s 外推 ≈ "
                           + $"{reduced["estimatedFullRoundHours"]:0.00} h（不是实测）");
        builder.AppendLine();
        builder.AppendLine("## 可复现性");
        builder.AppendLine("- `utility.json` 不含墙钟；同一组输入两次落盘逐字节相同。");
        builder.AppendLine("- 本报告**不承诺**逐位复现诱导策略的读数：价值函数的拟合是近似解（V 的 FVI / Q 的岭回归），"
                           + "与 D0 的「同一输入逐位相同」不同级（D4 计划允许删掉这条承诺）。");
        return builder.ToString();
    }

    // ---------------------------------------------------------------- 报告内的纯值

    private sealed record InducedFightReading(
        string Fight,
        long DurationMs,
        double Weight,
        double BaselineObjective,
        double UtilityObjective,
        double Gain,
        double DotUptime,
        int ControlViolations,
        int GcdSubmissions,
        int OgcdSubmissions,
        double BaselineDotUptime,
        int BaselineControlViolations)
    {
        internal Dictionary<string, object?> ToJson() => new(StringComparer.Ordinal)
        {
            ["fight"] = Fight,
            ["durationMs"] = DurationMs,
            ["weight"] = Weight,
            ["baselineObjective"] = BaselineObjective,
            ["utilityObjective"] = UtilityObjective,
            ["gain"] = Gain,
            ["dotUptime"] = DotUptime,
            ["controlViolations"] = ControlViolations,
            ["gcdSubmissions"] = GcdSubmissions,
            ["ogcdSubmissions"] = OgcdSubmissions,
            ["baselineDotUptime"] = BaselineDotUptime,
            ["baselineControlViolations"] = BaselineControlViolations,
        };
    }

    private sealed record InducedGateReading(
        IReadOnlyList<InducedFightReading> Fights,
        PairedBootstrapResult Paired,
        UtilityGate Gate,
        double CombinedGain,
        double MinDotUptime,
        int MaxControlViolations,
        bool PairedEvaluated);

    private sealed record V0Summary(
        int States,
        int MonteCarloStates,
        int SearchStates,
        double V0R2,
        double FinalR2,
        double TargetMean,
        double V0Mean,
        double FinalMean)
    {
        internal Dictionary<string, object?> ToJson() => new(StringComparer.Ordinal)
        {
            ["target"] = "max_a Q^pi(s,a) from ceiling-style continuations (else the current search's 8-slot score)",
            ["states"] = States,
            ["monteCarloStates"] = MonteCarloStates,
            ["searchStates"] = SearchStates,
            ["v0R2"] = V0R2,
            ["finalR2"] = FinalR2,
            ["targetMean"] = TargetMean,
            ["v0Mean"] = V0Mean,
            ["finalMean"] = FinalMean,
        };
    }

    private sealed record MonteCarloSummary(
        int States,
        int Rows,
        double SearchMean,
        double McMean,
        double Ratio,
        double Correlation,
        double MaxAbsRelativeDiff)
    {
        internal Dictionary<string, object?> ToJson() => new(StringComparer.Ordinal)
        {
            ["states"] = States,
            ["rows"] = Rows,
            ["searchMean"] = SearchMean,
            ["mcMean"] = McMean,
            ["ratio"] = Ratio,
            ["correlation"] = Correlation,
            ["maxAbsRelativeDiff"] = MaxAbsRelativeDiff,
        };
    }

    private sealed record ReducedRound(
        bool Reduces,
        int MaxStates,
        int Stride,
        int MaxMonteCarloStates,
        int Iterations,
        int RulerSeeds,
        int States,
        int Transitions,
        int MonteCarloRollouts,
        int FullRoundStates,
        long FullRoundMonteCarloRollouts,
        double MonteCarloRolloutsPerSecond,
        double EstimatedFullRoundHours,
        string Label)
    {
        internal Dictionary<string, object?> ToJson() => new(StringComparer.Ordinal)
        {
            ["label"] = Label,
            ["reduced"] = Reduces,
            ["maxStates"] = MaxStates,
            ["stride"] = Stride,
            ["maxMonteCarloStates"] = MaxMonteCarloStates,
            ["iterations"] = Iterations,
            ["rulerSeeds"] = RulerSeeds,
            ["states"] = States,
            ["transitions"] = Transitions,
            ["monteCarloRollouts"] = MonteCarloRollouts,
            ["fullRoundStates"] = FullRoundStates,
            ["fullRoundMonteCarloRollouts"] = FullRoundMonteCarloRollouts,
            ["monteCarloRolloutsPerSecond"] = MonteCarloRolloutsPerSecond,
            ["estimatedFullRoundHours"] = EstimatedFullRoundHours,
        };
    }
}
