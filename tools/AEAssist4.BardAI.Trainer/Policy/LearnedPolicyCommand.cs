using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// `eval p2-train`（P2-c 学习策略训练 + 闭环 held-out）：在 reference + reference-101 的已保留标签上训练（regret 加权 softmax 交叉熵），
/// reference-102 仅做验证与闭环（20 副本，口径同 π₀）。参数在 CliOptions 之前解析（见 <see cref="LearnedPolicyArgs"/>）。
/// `--weight=max-regret|uniform` 选择样本权重（默认 max-regret，即 P2-c 口径；uniform 为恒 1 对照）。
/// 退出码：参数错误 / 缺标签或缺参考 → 2；否则 0（读数写在报告里，不靠退出码判定达标）。
/// </summary>
internal static class LearnedPolicyCommand
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "eval"，args[1] = "p2-train"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        LearnedPolicyArgs policyArgs;
        CliOptions options;
        try
        {
            policyArgs = LearnedPolicyArgs.Split(args);
            options = CliOptions.Parse(policyArgs.Remaining);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException)
        {
            Console.Error.WriteLine(exception.Message);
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

        var config = policyArgs.Config;
        var outPath = RepositoryPath.Resolve(options.OutputPath, LearnedPolicyConstants.ReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        var labelsDir = RepositoryPath.Resolve(options.LabelsPath, LearnedPolicyConstants.LabelsDirectory);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);

        var rowsBySet = new Dictionary<string, IReadOnlyList<LearnedLabelRow>>(StringComparer.Ordinal);
        foreach (var set in LearnedPolicyConstants.TrainSets.Append(LearnedPolicyConstants.HeldOutSet))
        {
            var path = Path.Combine(labelsDir, LearnedLabelDataset.FileName(set, LearnedLabelConstants.BaseSeed));
            if (!File.Exists(path))
                return 2;
            rowsBySet[set] = LearnedPolicyLabelReader.ReadKept(path);
        }

        var trainRows = LearnedPolicyConstants.TrainSets.SelectMany(set => rowsBySet[set]).ToList();
        if (trainRows.Count == 0)
            return 2;
        var vocabulary = LearnedPolicyCandidateVocabulary.FromRows(trainRows);

        var trainBatches = LearnedPolicyConstants.TrainSets
            .Select(set => LearnedPolicySampleBuilder.Build(set, rowsBySet[set], vocabulary, config.WeightFloor, config.WeightMode))
            .ToList();
        var trainSamples = trainBatches.SelectMany(batch => batch.Samples).ToList();
        var heldBatch = LearnedPolicySampleBuilder.Build(
            LearnedPolicyConstants.HeldOutSet, rowsBySet[LearnedPolicyConstants.HeldOutSet], vocabulary, config.WeightFloor, config.WeightMode);

        var trained = LearnedPolicyTrainer.Train(trainSamples, vocabulary.Count, config);
        var model = trained.Model;
        var trainMetrics = LearnedPolicyMetrics.Evaluate(model, trainSamples);
        var heldMetrics = LearnedPolicyMetrics.Evaluate(model, heldBatch.Samples);

        // 闭环：reference-102 的 parse，每个 parse 一副本。
        var replicas = new List<LearnedPolicyReplicaReading>();
        var parses = LoadParses(dataRoot, LearnedPolicyConstants.HeldOutSet);
        foreach (var parse in parses)
            replicas.Add(LearnedPolicyClosedLoop.RunReplica(parse, LearnedPolicyConstants.HeldOutSet, model, vocabulary));

        var ratios = replicas.Where(r => r.Error is null && !double.IsNaN(r.Ratio)).Select(r => r.Ratio).ToList();
        var ratioSummary = Pi0Bootstrap.Summarize(ratios, LearnedPolicyConstants.BootstrapSeed, LearnedPolicyConstants.BootstrapResamples);
        var nonAoeRatios = replicas.Where(r => r.Error is null && !double.IsNaN(r.NonAoeRatio)).Select(r => r.NonAoeRatio).ToList();
        var nonAoeSummary = Pi0Bootstrap.Summarize(nonAoeRatios, LearnedPolicyConstants.BootstrapSeed, LearnedPolicyConstants.BootstrapResamples);
        var violations = replicas.Sum(r => r.ControlViolations);
        var completed = replicas.Count(r => r.Completed && r.Error is null);

        var datasets = new List<LearnedPolicySetStats>();
        foreach (var batch in trainBatches.Append(heldBatch))
        {
            datasets.Add(new LearnedPolicySetStats(
                batch.Set,
                batch.Rows,
                batch.Samples.Count,
                batch.DroppedLabelOutOfVocab,
                batch.Samples.Count(s => s.HasUnread)));
        }

        var report = new LearnedPolicyReport(
            Schema: LearnedPolicyConstants.Schema,
            Config: new LearnedPolicyConfigSnapshot(
                config.Epochs,
                config.BatchSize,
                config.LearningRate,
                config.L2,
                $"0x{config.Seed:X}",
                $"0x{config.Seed ^ LearnedPolicyConstants.ShuffleSalt:X}",
                config.WeightFloor,
                config.WeightMode == WeightMode.Uniform1
                    ? "w = 1（对照：Uniform1，不看 regret）；regret = 候选种子均值 − 参考种子均值（按 0 估值）"
                    : "w = max(regret 向量最大值, WeightFloor)；regret = 候选种子均值 − 参考种子均值（按 0 估值）"),
            CandidateCount: vocabulary.Count,
            Features: model.Features,
            ParameterCount: model.ParameterCount,
            TrainSets: LearnedPolicyConstants.TrainSets,
            HeldOutSet: LearnedPolicyConstants.HeldOutSet,
            Datasets: datasets,
            EpochLoss: trained.EpochLoss,
            TrainMetrics: trainMetrics,
            HeldOutMetrics: heldMetrics,
            ClosedLoopRatio: ratioSummary,
            Replicas: replicas,
            ControlViolations: violations,
            Completed: completed,
            Pi0ReferenceMedianRatio: LearnedPolicyConstants.Pi0ReferenceMedianRatio,
            AoeMode: AoeHandlingScope.Current.ToString(),
            NonAoeClosedLoopRatio: nonAoeSummary,
            Deviations: Deviations());

        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"p2-train candidates={vocabulary.Count} params={model.ParameterCount} trainSamples={trainSamples.Count} "
            + $"lastLoss={trained.EpochLoss.LastOrDefault():0.######} heldTop1={heldMetrics.Top1:0.####} "
            + $"closedLoopMedianR={ratioSummary.Median:0.####} lower95={ratioSummary.LowerOneSided95Median:0.####} upper95={ratioSummary.UpperOneSided95Median:0.####} "
            + $"violations={violations} completed={completed}/{replicas.Count} out={RepositoryPath.Display(outPath)}"));
        return 0;
    }

    // 读取某集的 parse，按 Rank 升序；文件缺失时返回空列表（调用方据此得到 0 副本，不补数）。
    private static List<FflogsReferenceSequence> LoadParses(string dataRoot, string set)
    {
        var path = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
            return [];
        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        return sequences;
    }

    private static IReadOnlyList<string> Deviations() =>
    [
        "闭环候选的 Timing 偏移（TimingOffsetMs=500）未实现：同一动作的 Reference/Timing/Delay 键在闭环中执行同一即时施放。",
        "窗口时刻（Raging Strikes）取自参考 parse（LearnedLabelSyncPoint.WindowAt，与标签同源），是时间线读数而非世界内量；窗口相关特征（14–21 维）因此带入参考时间线信息。",
        "词表只由训练集（reference + reference-101）的 Kept 标签导出；reference-102 中标签不在词表内的行计入 DroppedLabelOutOfVocab，不参与验证 top-1。",
        "闭环只在 reference-102 的 20 副本上跑（每 parse 一副本），训练集副本不进闭环；未做 DAgger、未做特征消融。",
        "KPI 五原则未测（策略宿主未接 BardKpiSampler），不以 0 代替。",
        "心神风 charge 恒未读（MaxCharges=0），其 3 个数值维为 0 并由 50 号指示维标出；溢出未满时由 51/52 指示维标出。",
    ];
}
