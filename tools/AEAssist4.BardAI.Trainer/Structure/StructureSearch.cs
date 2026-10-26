using System.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval structure` 的全部输入。`Initial` 来自 <see cref="EpisodeOptions"/>（也就是命令行
/// `--beam-depth` / `--beam-width` / `--ogcd-per-slot` / `--gcd-branches` 的现值），所以搜索是在
/// **现行配置**上做坐标下降，而不是写死从 8/8/2/6 出发。
/// </summary>
internal readonly record struct StructureSearchOptions(
    string GeneratedOn,
    float[] Weights,
    string WeightsLabel,
    EpisodeOptions Episode,
    int SeedFrom,
    int SeedTo,
    int Workers,
    StructureConfig Initial,
    StructureGridSet Grid,
    StructureGateLimits Limits,
    string OutputDirectory,
    int SceneLimit = 0,
    int AxisSceneLimit = 0,
    EpisodeScenario[]? SelectionScenes = null,
    EpisodeScenario[]? HeldOutScenes = null);

/// <summary>训练族里的一个配对样本：`(generation-seed, 场景序号)`。场景由
/// `EpisodeScenarios.Training(seed, seed)` 给出——同一代里所有候选看到同一批场景与同一份运气脚本。</summary>
internal readonly record struct StructureSample(int Seed, int SceneIndex, EpisodeScenario Scene);

/// <summary>一个配置在训练样本集上的读数（目标值按样本顺序，聚合按 <see cref="EpisodeSuite.Aggregate"/>）。</summary>
internal readonly record struct StructureReading(double[] Objectives, double Aggregate, long WallClockMs);

/// <summary>一个配置在一个留出轴上的读数。</summary>
internal readonly record struct StructureAxisReading(string[] Names, double[] Objectives, double Aggregate);

/// <summary>坐标搜索里一个候选的全部读数（报告直接消费它）。</summary>
internal sealed class StructureCandidateReport
{
    public StructureCandidateReport(
        StructureConfig config,
        StructureReading reading,
        double meanDelta,
        PairedBootstrapResult paired,
        StructureGateDecision trainingGate)
    {
        Config = config;
        Reading = reading;
        MeanDelta = meanDelta;
        Paired = paired;
        TrainingGate = trainingGate;
    }

    public StructureConfig Config { get; }

    public StructureReading Reading { get; }

    public double MeanDelta { get; }

    public PairedBootstrapResult Paired { get; }

    /// <summary>只判了训练门（配对下界 / 噪声线 / 墙钟）的那次判定。</summary>
    public StructureGateDecision TrainingGate { get; }

    /// <summary>成为坐标胜者后补查两轴时填；null = 没资格（连训练门都没过）。</summary>
    public StructureGateDecision? FullGate { get; set; }

    public double? SelectionGain { get; set; }

    public double? HeldOutGain { get; set; }

    public StructureAxisReading? Selection { get; set; }

    public StructureAxisReading? HeldOut { get; set; }
}

/// <summary>一个坐标在某一轮的搜索记录。</summary>
internal sealed class StructureCoordinateReport
{
    public StructureCoordinateReport(
        StructureCoordinate coordinate,
        StructureConfig incumbent,
        StructureCandidateReport[] candidates,
        StructureConfig? winner,
        string verdict,
        in StructureGateLimits limits)
    {
        Coordinate = coordinate;
        Incumbent = incumbent;
        Candidates = candidates;
        Winner = winner;
        Verdict = verdict;
        // `limits` 是 `in` 参数，不能进 lambda：先取一份本地副本。
        var localLimits = limits;
        NoiseOnly = candidates.All(candidate =>
            StructureGate.IsNoiseOnly(candidate.TrainingGate.RelativeGain, localLimits));
    }

    public StructureCoordinate Coordinate { get; }

    public StructureConfig Incumbent { get; }

    public StructureCandidateReport[] Candidates { get; }

    public StructureConfig? Winner { get; }

    /// <summary>`accepted` / `noise-line` / `gate-rejected`。</summary>
    public string Verdict { get; }

    /// <summary>该坐标所有候选都落在噪声线内（相对增益 ≤ 0.3 %）。</summary>
    public bool NoiseOnly { get; }
}

/// <summary>一轮（四个坐标各一次）的记录。</summary>
internal sealed class StructureRoundReport
{
    public StructureRoundReport(int round, StructureConfig starting, StructureCoordinateReport[] coordinates)
    {
        Round = round;
        Starting = starting;
        Coordinates = coordinates;
        Ending = coordinates.Length == 0 ? starting : coordinates[^1].Winner ?? coordinates[^1].Incumbent;
        Accepted = coordinates.Any(coordinate => coordinate.Verdict == "accepted");
    }

    public int Round { get; }

    public StructureConfig Starting { get; }

    public StructureConfig Ending { get; }

    public StructureCoordinateReport[] Coordinates { get; }

    public bool Accepted { get; }
}

/// <summary>一次实际求值（配置 → 训练族读数）。网格里的每个配置最多一条；报告用它列墙钟。</summary>
internal readonly record struct StructureEvaluation(StructureConfig Config, StructureReading Reading);

/// <summary>`eval structure` 的完整结果（报告的唯一来源）。</summary>
internal sealed class StructureSearchResult
{
    public StructureSearchResult(
        StructureSearchOptions options,
        StructureSample[] samples,
        StructureConfig initial,
        StructureConfig final,
        StructureRoundReport[] rounds,
        StructureEvaluation[] evaluations,
        string stopReason,
        long wallClockMs)
    {
        Options = options;
        Samples = samples;
        Initial = initial;
        Final = final;
        Rounds = rounds;
        Evaluations = evaluations;
        StopReason = stopReason;
        WallClockMs = wallClockMs;
    }

    public StructureSearchOptions Options { get; }

    public StructureSample[] Samples { get; }

    public StructureConfig Initial { get; }

    public StructureConfig Final { get; }

    public StructureRoundReport[] Rounds { get; }

    /// <summary>本次搜索实际求值过的全部配置与训练族墙钟（报告 (a) 的读数面）。</summary>
    public StructureEvaluation[] Evaluations { get; }

    /// <summary>`accepted` = 末配置不同于初始；`frozen-noise` = 两轮全部落在噪声线内（报告写「不再搜」）；
    /// `frozen-gate` = 有候选越过噪声线但被留出轴 / 墙钟拦下。</summary>
    public string StopReason { get; }

    public long WallClockMs { get; }

    public bool Frozen => Final == Initial;

    /// <summary>选中目标的相对增益（末配置 vs 初始配置，训练族聚合）。</summary>
    public double RelativeGain { get; set; }
}

/// <summary>
/// D6 的坐标搜索（2 轮 × 4 坐标）：一次只动一个整数，其余保持现任；每个候选在训练族
/// 11 场 × `--seeds` 个配对种子上与现任**同场比**，用配对 bootstrap 的 95 % 下界 + 0.3 % 噪声线
/// 初筛，胜者再查 Selection / HeldOut 两轴的劣化与墙钟。**门只报告、不决定退出码。**
/// </summary>
internal static class StructureSearch
{
    /// <summary>跑完整搜索。返回报告需要的全部读数。</summary>
    internal static StructureSearchResult Run(in StructureSearchOptions options)
    {
        var clock = Stopwatch.StartNew();
        var samples = BuildSamples(options.SeedFrom, options.SeedTo, options.SceneLimit);
        var effectiveSamples = samples.Select(sample => sample.Scene.Signature())
            .Distinct(StringComparer.Ordinal).Count();
        var trainingCache = new Dictionary<StructureConfig, StructureReading>();
        var selectionCache = new Dictionary<StructureConfig, StructureAxisReading>();
        var heldOutCache = new Dictionary<StructureConfig, StructureAxisReading>();
        // 两轴默认就是生产口径；测试用内联的短场景覆盖（缩样只压成本，不改门的算术）。
        var selectionScenes = options.SelectionScenes ?? EpisodeScenarios.Selection();
        var heldOutScenes = options.HeldOutScenes ?? EpisodeScenarios.HeldOut.ToArray();

        var incumbent = options.Initial;
        var incumbentReading = TrainingReading(
            incumbent, options, samples, trainingCache);
        var initialReading = incumbentReading;
        var initial = incumbent;
        Console.WriteLine($"structure search: initial={incumbent} "
                          + $"trainingFamily={samples.Length} episodes "
                          + $"({samples.Length / (options.SeedTo - options.SeedFrom)} scenes x "
                          + $"{options.SeedTo - options.SeedFrom} seeds[{options.SeedFrom}..{options.SeedTo})) "
                          + $"initial aggregate={incumbentReading.Aggregate:0.00} "
                          + $"wall={incumbentReading.WallClockMs / 1000.0:0.0}s");

        var rounds = new List<StructureRoundReport>(2);
        for (var round = 1; round <= 2; round++)
        {
            var roundStart = incumbent;
            var coordinates = new List<StructureCoordinateReport>(StructureGrid.Coordinates.Length);
            foreach (var coordinate in StructureGrid.Coordinates)
            {
                var report = SearchCoordinate(
                    coordinate, incumbent, incumbentReading, options, samples, effectiveSamples,
                    trainingCache, selectionCache, heldOutCache, selectionScenes, heldOutScenes);
                coordinates.Add(report);
                if (report.Winner is { } winner)
                {
                    incumbent = winner;
                    incumbentReading = TrainingReading(incumbent, options, samples, trainingCache);
                }

                var line = $"  round {round} {report.Coordinate,-11} "
                           + (report.Winner is { } accepted
                               ? $"ACCEPT -> {accepted} "
                               : $"keep {report.Incumbent} ({report.Verdict}) ");
                Console.WriteLine(line);
                foreach (var candidate in report.Candidates)
                {
                    Console.WriteLine(
                        $"    {candidate.Config} aggregate={candidate.Reading.Aggregate,10:0.00} "
                        + $"gain={candidate.TrainingGate.RelativeGain:+0.000%;-0.000%;0.000%} "
                        + $"ci95lo={candidate.Paired.Lower,8:0.0} mean={candidate.MeanDelta,8:0.0} "
                        + $"wall={candidate.Reading.WallClockMs / 1000.0:0.0}s "
                        + $"{(candidate.FullGate is { } full ? (full.Pass ? "PASS" : "FAIL:" + string.Join("+", full.Reasons)) : "training-gate:" + string.Join("+", candidate.TrainingGate.Reasons))}");
                }
            }

            rounds.Add(new StructureRoundReport(round, roundStart, [.. coordinates]));
        }

        clock.Stop();
        var allNoiseOnly = rounds.All(r => r.Coordinates.All(c => c.NoiseOnly));
        var acceptedAny = rounds.Any(r => r.Accepted);
        var stopReason = acceptedAny ? "accepted" : allNoiseOnly ? "frozen-noise" : "frozen-gate";
        var evaluations = trainingCache
            .OrderBy(pair => pair.Key.Depth)
            .ThenBy(pair => pair.Key.BeamWidth)
            .ThenBy(pair => pair.Key.OgcdPerSlot)
            .ThenBy(pair => pair.Key.GcdBranches)
            .Select(pair => new StructureEvaluation(pair.Key, pair.Value))
            .ToArray();
        var result = new StructureSearchResult(
            options, samples, initial, incumbent, [.. rounds], evaluations, stopReason,
            clock.ElapsedMilliseconds)
        {
            RelativeGain = StructureGateLimits.RelativeGain(incumbentReading.Aggregate, initialReading.Aggregate),
        };
        return result;
    }

    // ── 一个坐标：枚举网格，每个候选都补查两轴 ─────────────────────────────────

    private static StructureCoordinateReport SearchCoordinate(
        StructureCoordinate coordinate,
        StructureConfig incumbent,
        StructureReading incumbentReading,
        in StructureSearchOptions options,
        StructureSample[] samples,
        int effectiveSamples,
        Dictionary<StructureConfig, StructureReading> trainingCache,
        Dictionary<StructureConfig, StructureAxisReading> selectionCache,
        Dictionary<StructureConfig, StructureAxisReading> heldOutCache,
        EpisodeScenario[] selectionScenes,
        EpisodeScenario[] heldOutScenes)
    {
        // 现任的两轴读数只算一次（缓存里；同一配置两轮只跑一遍）。
        var incumbentSelection = AxisReading(incumbent, selectionScenes, options, selectionCache);
        var incumbentHeldOut = AxisReading(incumbent, heldOutScenes, options, heldOutCache);
        var candidates = new List<StructureCandidateReport>();
        var gridValues = options.Grid.Values(coordinate);
        foreach (var value in gridValues)
        {
            if (value == incumbent.Get(coordinate))
                continue;
            var config = incumbent.With(coordinate, value);
            var reading = TrainingReading(config, options, samples, trainingCache);
            var deltas = new double[samples.Length];
            for (var index = 0; index < samples.Length; index++)
                deltas[index] = reading.Objectives[index] - incumbentReading.Objectives[index];
            var paired = PairedStats.Bootstrap(deltas, effectiveSamples: effectiveSamples);
            var trainingGate = StructureGate.Decide(
                paired.Lower, reading.Aggregate, incumbentReading.Aggregate, reading.WallClockMs,
                selectionGain: null, heldOutGain: null, options.Limits);

            // 留出轴**每个候选都算**（报告 (b) 要逐候选的 Selection / HeldOut 读数），
            // 不只是初筛通过者；缓存让同一配置在第二轮免费。
            var selection = AxisReading(config, selectionScenes, options, selectionCache);
            var heldOut = AxisReading(config, heldOutScenes, options, heldOutCache);
            var selectionGain = StructureGateLimits.RelativeGain(
                selection.Aggregate, incumbentSelection.Aggregate);
            var heldOutGain = StructureGateLimits.RelativeGain(
                heldOut.Aggregate, incumbentHeldOut.Aggregate);
            var fullGate = StructureGate.Decide(
                paired.Lower, reading.Aggregate, incumbentReading.Aggregate, reading.WallClockMs,
                selectionGain, heldOutGain, options.Limits);
            var report = new StructureCandidateReport(
                config, reading, paired.Mean, paired, trainingGate)
            {
                Selection = selection,
                HeldOut = heldOut,
                SelectionGain = selectionGain,
                HeldOutGain = heldOutGain,
                FullGate = fullGate,
            };
            candidates.Add(report);
        }

        // 过完整门的候选按相对增益降序、网格顺序作平手（确定性）；第一个成为胜者。
        var eligible = candidates
            .Where(candidate => candidate.FullGate is { Pass: true })
            .OrderByDescending(candidate => candidate.TrainingGate.RelativeGain)
            .ThenBy(candidate => Array.IndexOf(gridValues, candidate.Config.Get(coordinate)))
            .ToArray();
        var winner = eligible.Length > 0 ? eligible[0].Config : (StructureConfig?)null;

        // `options` 是 `in` 参数，不能进 lambda：先取门限的本地副本。
        var limits = options.Limits;
        var verdict = winner is not null
            ? "accepted"
            : candidates.All(candidate =>
                StructureGate.IsNoiseOnly(candidate.TrainingGate.RelativeGain, limits))
                ? "noise-line"
                : "gate-rejected";
        return new StructureCoordinateReport(
            coordinate, incumbent, [.. candidates], winner, verdict, limits);
    }

    // ── episode 求值 ──────────────────────────────────────────────────────────

    private static StructureReading TrainingReading(
        StructureConfig config,
        in StructureSearchOptions options,
        StructureSample[] samples,
        Dictionary<StructureConfig, StructureReading> cache)
    {
        if (cache.TryGetValue(config, out var cached))
            return cached;

        // `options` 是 `in` 参数，不能进 lambda（CS1628）：先把两个只读值取成本地量。
        var weights = options.Weights;
        var workers = options.Workers;
        var episode = EpisodeFor(config, options.Episode);
        var results = new EpisodeResult[samples.Length];
        var clock = Stopwatch.StartNew();
        Parallel.For(0, samples.Length, new ParallelOptions { MaxDegreeOfParallelism = workers }, index =>
        {
            results[index] = EpisodeEvaluation.Evaluate(weights, episode, samples[index].Scene);
        });
        clock.Stop();
        var scenarios = new EpisodeScenario[samples.Length];
        for (var index = 0; index < samples.Length; index++)
            scenarios[index] = samples[index].Scene;
        var objectives = new double[results.Length];
        for (var index = 0; index < results.Length; index++)
            objectives[index] = results[index].ObjectiveValue;
        var reading = new StructureReading(
            objectives, EpisodeSuite.Aggregate(scenarios, results), clock.ElapsedMilliseconds);
        cache[config] = reading;
        return reading;
    }

    private static StructureAxisReading AxisReading(
        StructureConfig config,
        EpisodeScenario[] scenes,
        in StructureSearchOptions options,
        Dictionary<StructureConfig, StructureAxisReading> cache)
    {
        if (cache.TryGetValue(config, out var cached))
            return cached;

        // `axisSceneLimit` > 0 只给测试/预算缩样用（取轴的前 N 场）；生产恒 0 = 整条轴。
        var count = options.AxisSceneLimit > 0 && options.AxisSceneLimit < scenes.Length
            ? options.AxisSceneLimit
            : scenes.Length;
        var effective = count == scenes.Length ? scenes : scenes[..count];
        var weights = options.Weights;
        var workers = options.Workers;
        var episode = EpisodeFor(config, options.Episode);
        var results = new EpisodeResult[effective.Length];
        Parallel.For(0, effective.Length, new ParallelOptions { MaxDegreeOfParallelism = workers }, index =>
        {
            results[index] = EpisodeEvaluation.Evaluate(weights, episode, effective[index]);
        });
        var names = new string[effective.Length];
        var objectives = new double[effective.Length];
        for (var index = 0; index < effective.Length; index++)
        {
            names[index] = effective[index].Name;
            objectives[index] = results[index].ObjectiveValue;
        }

        var reading = new StructureAxisReading(
            names, objectives, EpisodeSuite.Aggregate(effective, results));
        cache[config] = reading;
        return reading;
    }

    // 把一个结构配置落到 episode 选项上：只换四个整数，其余（权重以外的一切）照旧。
    private static EpisodeOptions EpisodeFor(StructureConfig config, EpisodeOptions episode) => episode with
    {
        BeamDepth = config.Depth,
        BeamWidth = config.BeamWidth,
        OgcdPerSlot = config.OgcdPerSlot,
        GcdBranches = config.GcdBranches,
    };

    // 训练族 11 场 × 配对种子。每代轮换运气脚本与禁用名单（`Training` 自己的规则），
    // 同一代里所有候选共享同一批场景——这就是"配对"的来源。
    // `sceneLimit` > 0 只给测试/预算缩样用（取训练族的前 N 场）；生产命令恒传 0 = 完整 11 场。
    private static StructureSample[] BuildSamples(int from, int to, int sceneLimit)
    {
        var samples = new List<StructureSample>((to - from) * 11);
        for (var seed = from; seed < to; seed++)
        {
            var scenes = EpisodeScenarios.Training(seed, seed);
            var count = sceneLimit > 0 && sceneLimit < scenes.Length ? sceneLimit : scenes.Length;
            for (var index = 0; index < count; index++)
                samples.Add(new StructureSample(seed, index, scenes[index]));
        }

        return [.. samples];
    }
}
