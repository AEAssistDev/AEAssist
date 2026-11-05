using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// `eval p2-dagger`（P2-d 一轮 DAgger）：①复现 P2-c 基线（同配置重训、断言与 p2c-report.json 一致、落盘 p2c-model.json）；
/// ②用基线 ε-贪心探索 reference 与 reference-101 的副本，在探索轨迹上打 P2-b 同款反事实标签 → round1-{set}.jsonl；
/// ③聚合 P2-b 原标签（Kept）与本轮新标签（Kept）；④同配置重训 → round1-model.json；⑤reference-102 闭环复评 → round1-report.json。
/// reference-102 的任何状态都不进入训练。退出码：参数错误 / 缺输入 → 2；基线复现断言失败 → 3；否则 0。
/// </summary>
internal static class LearnedDaggerCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "eval"，args[1] = "p2-dagger"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        LearnedDaggerArgs daggerArgs;
        CliOptions options;
        try
        {
            daggerArgs = LearnedDaggerArgs.Split(args);
            options = CliOptions.Parse(daggerArgs.Remaining);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        if (daggerArgs.Round != LearnedDaggerConstants.DefaultRound)
        {
            Console.Error.WriteLine($"p2-dagger: only --round={LearnedDaggerConstants.DefaultRound} is implemented in P2-d (got {daggerArgs.Round}).");
            return 2;
        }

        try
        {
            TrainingWorld.Configure(options.AllowResearch);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        try
        {
            return Execute(daggerArgs, options);
        }
        catch (InvalidDataException exception)
        {
            Console.Error.WriteLine(exception.Message);
            return exception.Message.StartsWith("baseline reproduction", StringComparison.Ordinal) ? 3 : 2;
        }
    }

    // 主流程（见类注释 ①–⑤）。
    private static int Execute(LearnedDaggerArgs daggerArgs, CliOptions options)
    {
        var config = new LearnedPolicyTrainingConfig();
        var labelsDir = RepositoryPath.Resolve(LearnedPolicyConstants.LabelsDirectory);
        var outDir = RepositoryPath.Resolve(options.OutputPath, LearnedDaggerConstants.OutputDirectory);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);
        Directory.CreateDirectory(outDir);

        // ① 基线：P2-b 原标签（Kept）→ 词表 → 同配置重训 → 闭环复现并与 p2c-report.json 断言。
        var baseKept = new Dictionary<string, IReadOnlyList<LearnedLabelRow>>(StringComparer.Ordinal);
        foreach (var set in LearnedPolicyConstants.TrainSets)
        {
            var path = Path.Combine(labelsDir, LearnedLabelDataset.FileName(set, LearnedLabelConstants.BaseSeed));
            if (!File.Exists(path))
                throw new InvalidDataException($"P2-b label file missing: {RepositoryPath.Display(path)}");
            baseKept[set] = LearnedPolicyLabelReader.ReadKept(path);
        }

        var baseVocabulary = LearnedPolicyCandidateVocabulary.FromRows(LearnedPolicyConstants.TrainSets.SelectMany(set => baseKept[set]));
        var baseSamples = LearnedPolicyConstants.TrainSets
            .SelectMany(set => LearnedPolicySampleBuilder.Build(set, baseKept[set], baseVocabulary, config.WeightFloor).Samples)
            .ToList();
        var baseTrained = LearnedPolicyTrainer.Train(baseSamples, baseVocabulary.Count, config);
        var heldParses = LoadParses(dataRoot, LearnedPolicyConstants.HeldOutSet);
        var baseLoop = LearnedDaggerHeldOutEvaluator.Evaluate(heldParses, LearnedPolicyConstants.HeldOutSet, baseTrained.Model, baseVocabulary);
        var baseline = CheckBaseline(baseTrained.EpochLoss, baseLoop);
        if (!baseline.Pass)
        {
            throw new InvalidDataException(
                $"baseline reproduction mismatch: median {baseline.ReproducedMedian:R} vs report {baseline.ReportMedian:R}, "
                + $"lastLoss {baseline.ReproducedLastLoss:R} vs report {baseline.ReportLastLoss:R}, violations {baseline.ReproducedViolations}.");
        }

        LearnedDaggerModelWriter.Write(
            RepositoryPath.Resolve(LearnedDaggerConstants.BaselineModelPath), "p2c-baseline", baseTrained.Model, baseVocabulary, config.Seed);

        // ② 探索 + 打标（仅 reference 与 reference-101；reference-102 不进入）。
        var exploreOptions = new LearnedDaggerRoundOptions(daggerArgs.StatesPerParse, daggerArgs.Seeds, daggerArgs.EpsilonPercent);
        var exploreSets = new List<LearnedDaggerSetStats>();
        var roundKept = new Dictionary<string, IReadOnlyList<LearnedLabelRow>>(StringComparer.Ordinal);
        foreach (var set in LearnedPolicyConstants.TrainSets)
        {
            var setIndex = Array.IndexOf(LearnedDaggerConstants.CanonicalSets, set);
            var parses = LoadParses(dataRoot, set);
            var run = LearnedDaggerSetRunner.Run(set, setIndex, parses, baseTrained.Model, baseVocabulary, exploreOptions);
            var path = Path.Combine(outDir, LearnedDaggerConstants.RoundLabelsFile(daggerArgs.Round, set));
            LearnedLabelDataset.Write(path, run.Rows);
            roundKept[set] = LearnedPolicyLabelReader.ReadKept(path);
            exploreSets.Add(run.Stats);
        }

        // ③ 聚合：P2-b Kept + 本轮 Kept，同集拼接，权重统一（不做时间加权）。
        var sources = LearnedPolicyConstants.TrainSets
            .Select(set => (Set: set, KeptRows: (IReadOnlyList<LearnedLabelRow>)baseKept[set].Concat(roundKept[set]).ToList()))
            .ToList();
        var aggregated = LearnedDaggerAggregator.Aggregate(sources).ToList();
        var aggregation = LearnedPolicyConstants.TrainSets
            .Select(set => new LearnedDaggerAggregateCount(set, baseKept[set].Count, roundKept[set].Count, baseKept[set].Count + roundKept[set].Count))
            .ToList();

        // ④ 重训：词表由聚合行重建（与 P2-c 同规则）。
        var vocabulary = LearnedPolicyCandidateVocabulary.FromRows(aggregated);
        var batches = LearnedPolicyConstants.TrainSets
            .Select(set => LearnedPolicySampleBuilder.Build(set, aggregated.Where(row => row.Sample.Set == set), vocabulary, config.WeightFloor))
            .ToList();
        var samples = batches.SelectMany(batch => batch.Samples).ToList();
        var dropped = batches.Sum(batch => batch.DroppedLabelOutOfVocab);
        var trained = LearnedPolicyTrainer.Train(samples, vocabulary.Count, config);
        LearnedDaggerModelWriter.Write(
            Path.Combine(outDir, LearnedDaggerConstants.RoundModelFile(daggerArgs.Round)), $"round{daggerArgs.Round}", trained.Model, vocabulary, config.Seed);
        var trainMetrics = LearnedPolicyMetrics.Evaluate(trained.Model, samples);

        // ⑤ 闭环复评：reference-102，20 副本，口径同 P2-c。
        var loop = LearnedDaggerHeldOutEvaluator.Evaluate(heldParses, LearnedPolicyConstants.HeldOutSet, trained.Model, vocabulary);
        var report = new LearnedDaggerReport(
            Schema: LearnedDaggerConstants.Schema,
            Round: daggerArgs.Round,
            Options: exploreOptions,
            ExploreRule: $"epsilon-greedy eps={daggerArgs.EpsilonPercent}% on legal candidates, uniform draw from LearnedScenarioRandom(seed per parse = LearnedCeilingSeeds.For(0x{LearnedDaggerConstants.BaseSeed:X}, setIndex, rank, {LearnedDaggerConstants.ExploreGcdIndex}, 0)); argmax otherwise; NONE legal on oGCD lane only",
            Baseline: baseline,
            ExploreSets: exploreSets,
            Aggregation: aggregation,
            VocabularyBase: baseVocabulary.Count,
            VocabularyAggregated: vocabulary.Count,
            AggregatedSamples: samples.Count,
            DroppedLabelOutOfVocab: dropped,
            ParameterCount: trained.Model.ParameterCount,
            EpochLoss: trained.EpochLoss,
            TrainMetrics: trainMetrics,
            ClosedLoopRatio: loop.Ratio,
            Replicas: loop.Replicas,
            ControlViolations: loop.ControlViolations,
            Completed: loop.Completed,
            P2cReferenceMedianRatio: baseline.ReportMedian,
            Deviations: Deviations());
        var reportPath = Path.Combine(outDir, LearnedDaggerConstants.RoundReportFile(daggerArgs.Round));
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, JsonOptions));

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"p2-dagger round={daggerArgs.Round} aggregatedSamples={samples.Count} vocab={baseVocabulary.Count}->{vocabulary.Count} "
            + $"closedLoopMedianR={loop.Ratio.Median:0.####} lower95={loop.Ratio.LowerOneSided95Median:0.####} upper95={loop.Ratio.UpperOneSided95Median:0.####} "
            + $"min={loop.Ratio.Min:0.####} max={loop.Ratio.Max:0.####} violations={loop.ControlViolations} completed={loop.Completed}/{loop.Replicas.Count} "
            + $"p2cMedianR={baseline.ReportMedian:0.####} out={RepositoryPath.Display(reportPath)}"));
        return 0;
    }

    // 基线断言：复现的 R 中位、末轮损失与 p2c-report.json 逐位比较（容差 BaselineTolerance），且闭环违规为 0。
    private static LearnedDaggerBaselineCheck CheckBaseline(IReadOnlyList<double> epochLoss, LearnedDaggerClosedLoopResult loop)
    {
        var reportPath = RepositoryPath.Resolve(LearnedPolicyConstants.ReportPath);
        if (!File.Exists(reportPath))
            throw new InvalidDataException($"baseline reproduction needs P2-c report: {RepositoryPath.Display(reportPath)}");
        using var document = JsonDocument.Parse(File.ReadAllText(reportPath));
        var root = document.RootElement;
        var reportMedian = root.GetProperty("ClosedLoopRatio").GetProperty("Median").GetDouble();
        var epochs = root.GetProperty("EpochLoss");
        var reportLastLoss = epochs[epochs.GetArrayLength() - 1].GetDouble();
        var reproducedMedian = loop.Ratio.Median;
        var reproducedLastLoss = epochLoss[^1];
        var pass = Math.Abs(reproducedMedian - reportMedian) <= LearnedDaggerConstants.BaselineTolerance
                   && Math.Abs(reproducedLastLoss - reportLastLoss) <= LearnedDaggerConstants.BaselineTolerance
                   && loop.ControlViolations == 0;
        return new LearnedDaggerBaselineCheck(reproducedMedian, reportMedian, reproducedLastLoss, reportLastLoss, loop.ControlViolations, pass);
    }

    // 读取某集的 parse，按 Rank 升序；文件缺失直接报错（不补数）。
    private static List<FflogsReferenceSequence> LoadParses(string dataRoot, string set)
    {
        var path = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
            throw new InvalidDataException($"reference sequences missing for set '{set}': {RepositoryPath.Display(path)}");
        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        return sequences;
    }

    private static IReadOnlyList<string> Deviations() =>
    [
        "探索 ε-贪心 ε=0.1（固定种子派生，每副本一个种子）；未采用 Boltzmann。",
        "探索轨迹的动作时刻取自帧时刻（10 ms 步进、每步两次求值），非动作瞬时提交时刻；同帧多次提交计入 MissedSubmissions。",
        "探索时实时快照特征只在内存里计数（DecisionRecords），训练特征仍取前缀重放快照（与 P2-b 同源）。",
        "词表在聚合行上重建（与 P2-c 同规则），可能新增类；基线模型用 P2-c 词表。",
        "切点取自探索轨迹（策略实际到达的状态），种子键与 P2-b 不重叠（BaseSeed 0x5EED_DA66_2026_1106）。",
        "闭环 Timing 偏移未实现（同 P2-c）；窗口时刻取自参考 parse（同 P2-c）。",
        "未读取 reference-102 标签，因此没有 top-1 留出读数；reference-102 仅用于闭环 R 与违规。",
        "每集每轮状态数上限 300 解读为每份 parse 300（与 P2-b --states-per-parse 一致）。",
    ];
}
