using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>
/// `eval p2-diag`：P2 只读诊断。不跑新 DAgger 轮次，不改生产路径；只读既有标签与 P2-c / P2-d 产物。
/// 产出 Q1（按动作施放与威力，baseline）、Q2（标签质量）、Q3（窗口 / 未读特征消融，闭环 ref-102）、
/// Q4（P2-d 词表重建丢弃分析）、Q5（权重恒为 1 对比）。报告写 artifacts/reports/p2-diag/p2-diag-report.json。
/// 退出码：缺产物 → 2；否则 0（读数写在报告里）。
/// </summary>
internal static class P2DiagCommand
{
    private const string ReportFileName = "p2-diag-report.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>入口（args[0] = "eval"，args[1] = "p2-diag"）。诊断无额外参数。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        try
        {
            TrainingWorld.Configure(allowResearch: true);
        }
        catch (Exception exception) when (exception is ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var labelsDir = RepositoryPath.Resolve(LearnedPolicyConstants.LabelsDirectory);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);
        var daggerDir = RepositoryPath.Resolve(LearnedDaggerConstants.OutputDirectory);
        var outDir = RepositoryPath.Resolve(P2DiagConstants.OutputDirectory);
        var round1ModelPath = RepositoryPath.Resolve(P2DiagConstants.Round1ModelPath);
        var p2cReportPath = RepositoryPath.Resolve(P2DiagConstants.P2cReportPath);

        // 基础标签：全部行（Q2 用）与 Kept 行（训练 / 评估用，口径同 p2-train）。
        var allBySet = new Dictionary<string, IReadOnlyList<LearnedLabelRow>>(StringComparer.Ordinal);
        var keptBySet = new Dictionary<string, IReadOnlyList<LearnedLabelRow>>(StringComparer.Ordinal);
        foreach (var set in LearnedPolicyConstants.TrainSets.Append(LearnedPolicyConstants.HeldOutSet))
        {
            var path = Path.Combine(labelsDir, LearnedLabelDataset.FileName(set, LearnedLabelConstants.BaseSeed));
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"missing labels: {path}");
                return 2;
            }

            var all = P2DiagLabelReader.ReadAll(path);
            allBySet[set] = all;
            keptBySet[set] = all.Where(row => row.Bracket == LearnedLabelBracketStatus.Kept).ToList();
        }

        if (!File.Exists(round1ModelPath) || !File.Exists(p2cReportPath))
        {
            Console.Error.WriteLine("missing P2-c / P2-d artifacts");
            return 2;
        }

        // Q2：各集标签质量。
        var labelSummaries = LearnedPolicyConstants.TrainSets
            .Append(LearnedPolicyConstants.HeldOutSet)
            .Select(set => P2DiagLabelStats.Summarize(set, allBySet[set], keptBySet[set]))
            .ToList();

        // P2-c 同配置的训练样本（词表只来自训练集 Kept，与 p2-train 一致）。
        var config = new LearnedPolicyTrainingConfig();
        var trainKept = LearnedPolicyConstants.TrainSets.SelectMany(set => keptBySet[set]).ToList();
        var vocabulary = LearnedPolicyCandidateVocabulary.FromRows(trainKept);
        var trainSamples = LearnedPolicyConstants.TrainSets
            .SelectMany(set => LearnedPolicySampleBuilder.Build(set, keptBySet[set], vocabulary, config.WeightFloor).Samples)
            .ToList();
        var heldSamples = LearnedPolicySampleBuilder
            .Build(LearnedPolicyConstants.HeldOutSet, keptBySet[LearnedPolicyConstants.HeldOutSet], vocabulary, config.WeightFloor)
            .Samples;

        // 闭环用 ref-102 parse 与其参考读数（只用于评估）。
        var parses = LoadParses(dataRoot, LearnedPolicyConstants.HeldOutSet);
        var references = parses.Select(P2DiagReferenceParse.Build).ToList();

        // Q1（baseline 即 P2-c 配置）、Q3（两组消融）、Q5（权重 = 1）。
        var variants = new List<P2DiagVariant>
        {
            new("baseline", "P2-c 同配置：不消融，权重 max(regret, 1)", [], false),
            new("no-window", "消融窗口特征维 14–17（训练与闭环同步置零；维 17 实为 msToNextGcd）", P2DiagConstants.WindowDims, false),
            new("no-unread", "消融未读指示维 48–54（训练与闭环同步置零）", P2DiagConstants.UnreadDims, false),
            new("uniform-weight", "权重恒为 1（Q5，其余同 P2-c）", [], true),
        };

        var results = new List<P2DiagVariantResult>(variants.Count);
        foreach (var variant in variants)
        {
            var training = P2DiagTrainer.Run(variant, trainSamples, heldSamples, vocabulary);
            results.Add(P2DiagClosedLoopEvaluator.Evaluate(variant, training, vocabulary, parses, references));
        }

        // Q4：P2-d 聚合（每集 base Kept ++ round1 Kept）→ 重建词表 → 丢弃分析。
        var aggRows = new List<LearnedLabelRow>();
        foreach (var set in LearnedPolicyConstants.TrainSets)
        {
            aggRows.AddRange(keptBySet[set]);
            var roundPath = Path.Combine(daggerDir, LearnedDaggerConstants.RoundLabelsFile(P2DiagConstants.Round, set));
            if (!File.Exists(roundPath))
            {
                Console.Error.WriteLine($"missing round labels: {roundPath}");
                return 2;
            }

            aggRows.AddRange(P2DiagLabelReader.ReadAll(roundPath).Where(row => row.Bracket == LearnedLabelBracketStatus.Kept));
        }

        var aggVocabulary = LearnedPolicyCandidateVocabulary.FromRows(aggRows);
        var round1Keys = P2DiagArtifactReader.ReadVocabularyKeys(round1ModelPath);
        var drop = P2DiagDroppedStats.Compute(aggRows, vocabulary, aggVocabulary, round1Keys);

        // 复现检查：baseline 中位应与 P2-c 报告一致。
        var p2cMedian = P2DiagArtifactReader.ReadP2cClosedLoopMedian(p2cReportPath);
        var baselineMedian = results[0].Ratio.Median;
        var deviations = new List<string>(Deviations());
        if (Math.Abs(baselineMedian - p2cMedian) > 1e-9)
        {
            deviations.Add($"baseline 闭环中位 {Fmt(baselineMedian)} 与 P2-c 报告 {Fmt(p2cMedian)} 不一致（复现失败，消融读数不可直接对比）。");
        }

        var report = new P2DiagReport(
            P2DiagConstants.Schema,
            labelSummaries,
            drop,
            results,
            deviations,
            p2cMedian,
            baselineMedian);

        Directory.CreateDirectory(outDir);
        var outPath = Path.Combine(outDir, ReportFileName);
        File.WriteAllText(outPath, JsonSerializer.Serialize(report, JsonOptions));

        foreach (var result in results)
        {
            Console.WriteLine(
                $"p2-diag {result.Name}: finalLoss={Fmt(result.FinalLoss ?? double.NaN)} "
                + $"heldTop1={Fmt(result.HeldMetrics.Top1)} heldNll={Fmt(result.HeldMetrics.MeanNll)} "
                + $"R median={Fmt(result.Ratio.Median)} lower95={Fmt(result.Ratio.LowerOneSided95Median)} "
                + $"upper95={Fmt(result.Ratio.UpperOneSided95Median)} completed={result.Completed}/{result.Replicas.Count} "
                + $"violations={result.ControlViolations} worldSubmissions={result.WorldSubmissions} hostDecisions={result.HostDecisions}");
        }

        Console.WriteLine(
            $"p2-diag dropped={drop.Dropped}/{drop.AggRows} vocab={drop.BaseVocabCount}->{drop.AggVocabCount} "
            + $"vocabMatchesRound1={drop.VocabMatchesRound1} p2cMedian={Fmt(p2cMedian)} baselineMedian={Fmt(baselineMedian)} "
            + $"out={RepositoryPath.Display(outPath)}");
        return 0;
    }

    private static string Fmt(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

    // 读取某集 parse 并按 Rank 升序；文件缺失返回空列表（与 p2-train 口径相同）。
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
        "未跑新 DAgger 轮次；Q4 只读 round1 标签文件与 round1-model.json 词表做核对，不重训 P2-d 模型。",
        "Q1 的施放计数来自策略宿主的意图（Decide 返回的动作）；世界提交数另记为 worldSubmissions，两者差异即未被世界接收的意图。参考施放 = parse 中 kind 为 gcd/ogcd 且能映射到 BardAction 的行。",
        "Q1 按动作的威力按 SourceId 归集：直接伤害 SourceId = 动作 id，DoT 仅 CausticBite / Stormbite（状态 id 1200 / 1201）。",
        "Q3 消融以特征置零实现（训练与闭环同步），未改特征工程，未改生产路径。窗口组为维 14–17：其中维 17 是 msToNextGcd/2.5s，并非窗内 GCD 计数，故 no-window 同时去掉了下一 GCD 距离。",
        "Q3 闭环全部跑满 20 副本（未用开环代理替代）；训练与闭环同一 P2-c 超参（Epochs 12, Batch 64, LR 0.01, L2 1e-4, 种子 InitSeed）。",
        "Q5 的 uniform-weight 把所有样本权重设为 1（P2-c 为 max(regret, 1)），其余同配置。",
        "闭环候选的 Timing 偏移未实现（同 P2-c）；KPI 五原则未测；违规计数诊断路径恒 0（无禁用判据）。",
        "P2-d 模型本身未在本命令中跑闭环（其 R 中位 0.41242 取自既有报告）。",
    ];
}
