using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.TwoLayer;

/// <summary>一轮训练的读数。</summary>
public sealed record DirectiveTrainRound(
    int Round,
    double BaseRatio,
    int Snapshots,
    int Probes,
    int Useful,
    int Samples,
    int Dataset,
    string NetHash);

/// <summary>`two-layer-train` 的报告。</summary>
public sealed record DirectiveTrainReport(
    string Schema,
    string Method,
    int Rounds,
    int Probes,
    int Hold,
    int HoldMs,
    double MinDelta,
    int Epochs,
    float LearningRate,
    float L2,
    IReadOnlyList<DirectiveTrainRound> Rounds_,
    string ModelPath,
    string DatasetPath,
    IReadOnlyList<string> Deviations,
    IReadOnlyList<DirectiveTrainSet> Sets,
    bool HeldOutInTraining,
    int FeatureLength,
    string FeatureHash,
    string ModelHash,
    string DatasetHash);

/// <summary>训练实际用到的一个集合：集合名与取到的 parse 排名（复核训练集有没有混入留出集）。</summary>
public sealed record DirectiveTrainSet(string Set, IReadOnlyList<int> Ranks);

/// <summary>
/// `two-layer-train`：反事实 DAgger 训练 L2 位策略（计划 §4.2 的 T3 主回路）。
///
/// <para>
/// 每轮：对每个训练副本跑基线闭环并记录决策快照 → 均匀抽 <c>--probes</c> 个决策点、对每一位各做一次
/// "翻转 H 次决策" 的 CRN 复跑 → ΔR 超过 <c>--min-delta</c> 的探针变成标签（翻转更好=翻转值，
/// 翻转更差=原值），权重为 |ΔR| → 用累计数据集重新拟合 <see cref="BardDirective.BitCount"/> 个逻辑回归头 → 覆盖模型文件。
/// </para>
/// <para>
/// 不读参考动作（参考只作 R 的分母，与 G1 的口径不同——G1 是上界代理，本命令是自举）。退出码 2 只在
/// 参数/数据缺失时给；训练本身失败（样本全空）会写进报告并返回 1。
/// </para>
/// </summary>
internal static class TwoLayerTrainCommand
{
    /// <summary>parse 级并行度：每条 parse 的一轮是独立闭环（各占一核），取逻辑核数的 1/4，与探针并行相乘时不超过机器。</summary>
    private static readonly int ParseParallelism = Math.Max(1, Environment.ProcessorCount / 4);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private const string DefaultReportPath = "artifacts/reports/two-layer/two-layer-train-report.json";
    private const string DefaultModelPath = "artifacts/two-layer/directive-policy.txt";
    private const string DefaultDatasetPath = "artifacts/two-layer/directive-dataset.jsonl";

    /// <summary>入口（args[0] = "two-layer-train"）。</summary>
    public static int Run(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        // 默认只用训练集；留出集必须显式 --sets 传入，且会在报告里标 HeldOutInTraining。
        var sets = LearnedPolicyConstants.TrainSets.ToArray();
        int copies = 1;
        int probes = 2;
        int hold = 4;
        int holdMs = 8_000;
        int rounds = 4;
        int epochs = 40;
        double minDelta = 1e-4;
        float learningRate = DirectiveTrainer.DefaultLearningRate;
        var teacher = "cf";
        string? modelOption = null;
        string? datasetOption = null;
        var remaining = new List<string>();
        try
        {
            foreach (var arg in args.Skip(1))
            {
                if (arg.StartsWith("--sets=", StringComparison.Ordinal))
                    sets = ParseSets(arg["--sets=".Length..]);
                else if (arg.StartsWith("--copies=", StringComparison.Ordinal))
                    copies = ParsePositive(arg["--copies=".Length..], "--copies");
                else if (arg.StartsWith("--probes=", StringComparison.Ordinal))
                    probes = ParsePositive(arg["--probes=".Length..], "--probes");
                else if (arg.StartsWith("--hold=", StringComparison.Ordinal))
                    hold = ParsePositive(arg["--hold=".Length..], "--hold");
                else if (arg.StartsWith("--hold-ms=", StringComparison.Ordinal))
                {
                    if (!int.TryParse(arg["--hold-ms=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out holdMs) || holdMs < 0)
                        throw new ArgumentException($"--hold-ms expects a non-negative integer, got '{arg}'.");
                }
                else if (arg.StartsWith("--rounds=", StringComparison.Ordinal))
                    rounds = ParsePositive(arg["--rounds=".Length..], "--rounds");
                else if (arg.StartsWith("--epochs=", StringComparison.Ordinal))
                    epochs = ParsePositive(arg["--epochs=".Length..], "--epochs");
                else if (arg.StartsWith("--min-delta=", StringComparison.Ordinal))
                {
                    if (!double.TryParse(arg["--min-delta=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out minDelta)
                        || minDelta < 0)
                    {
                        throw new ArgumentException($"--min-delta expects a non-negative number, got '{arg}'.");
                    }
                }
                else if (arg.StartsWith("--lr=", StringComparison.Ordinal))
                {
                    if (!float.TryParse(arg["--lr=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out learningRate)
                        || learningRate <= 0f)
                    {
                        throw new ArgumentException($"--lr expects a positive number, got '{arg}'.");
                    }
                }
                else if (arg.StartsWith("--teacher=", StringComparison.Ordinal))
                {
                    teacher = arg["--teacher=".Length..];
                    if (teacher is not ("cf" or "g1"))
                        throw new ArgumentException($"--teacher expects 'cf' or 'g1', got '{arg}'.");
                }
                else if (arg.StartsWith("--model=", StringComparison.Ordinal))
                    modelOption = arg["--model=".Length..];
                else if (arg.StartsWith("--dataset=", StringComparison.Ordinal))
                    datasetOption = arg["--dataset=".Length..];
                else
                    remaining.Add(arg);
            }

            TrainingWorld.Configure(CliOptions.Parse(remaining.ToArray()).AllowResearch);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or NotSupportedException
                                              or ProfileNotCalibratedException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }

        var modelPath = RepositoryPath.Resolve(modelOption, DefaultModelPath);
        var datasetPath = RepositoryPath.Resolve(datasetOption, DefaultDatasetPath);
        var reportPath = RepositoryPath.Resolve(null, DefaultReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(datasetPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        var dataRoot = RepositoryPath.Resolve(PrefixCostCommand.DefaultDataRoot);

        var parses = new List<(string Set, FflogsReferenceSequence Parse)>();
        foreach (var set in sets)
        {
            var setParses = LoadParses(dataRoot, set);
            if (setParses.Count == 0)
            {
                Console.Error.WriteLine($"no parses for set '{set}' under {dataRoot}");
                return 2;
            }

            foreach (var parse in setParses.Take(copies))
                parses.Add((set, parse));
        }

        var heldOutInTraining = sets.Contains(LearnedPolicyConstants.HeldOutSet, StringComparer.Ordinal);
        if (heldOutInTraining)
            Console.Error.WriteLine($"warning: held-out set '{LearnedPolicyConstants.HeldOutSet}' is in the training sets; eval on it is no longer held out.");
        var usedSets = parses
            .GroupBy(entry => entry.Set, StringComparer.Ordinal)
            .Select(group => new DirectiveTrainSet(group.Key, group.Select(entry => entry.Parse.Rank).ToArray()))
            .ToArray();

        if (teacher is "g1")
            return RunImitation(parses, epochs, modelPath, datasetPath, reportPath, probes, hold, minDelta, usedSets, heldOutInTraining);

        var samples = new List<DirectiveSample>();
        var net = File.Exists(modelPath) && DirectiveNet.TryParse(File.ReadAllText(modelPath), out var loaded) && loaded is not null
            ? loaded
            : DirectiveNet.Zero;

        var readings = new List<DirectiveTrainRound>(rounds);
        var bestText = net.Serialize();
        var bestRatio = double.NegativeInfinity;
        for (var round = 1; round <= rounds; round++)
        {
            var roundStartText = net.Serialize();
            var baseRatios = new List<double>();
            var snapshots = 0;
            var probesRun = 0;
            var useful = 0;
            var added = 0;
            // 每条 parse 的一轮互不依赖（各自新建世界与内核，只读 net），所以 parse 之间并行；
            // 每条写自己的样本列表，最后按 parse 原顺序合并，结果与串行逐位一致。
            var perParse = new (DirectiveRoundReading Reading, List<DirectiveSample> Samples)[parses.Count];
            Parallel.For(0, parses.Count, new ParallelOptions { MaxDegreeOfParallelism = ParseParallelism }, index =>
            {
                var (set, parse) = parses[index];
                var local = new List<DirectiveSample>();
                var reading = DirectiveDagger.RunRound(parse, set, net, local, probes, hold, holdMs, minDelta, round);
                perParse[index] = (reading, local);
            });

            foreach (var (reading, local) in perParse)
            {
                if (!double.IsNaN(reading.BaseRatio))
                    baseRatios.Add(reading.BaseRatio);
                snapshots += reading.Snapshots;
                probesRun += reading.Probes;
                useful += reading.Useful;
                added += reading.Samples;
                samples.AddRange(local);
            }

            var median = Median(baseRatios);
            if (median > bestRatio)
            {
                bestRatio = median;
                bestText = roundStartText;
            }

            net = DirectivesFit(samples, epochs, net, learningRate);
            var modelText = net.Serialize();
            readings.Add(new DirectiveTrainRound(
                round, median, snapshots, probesRun, useful, added, samples.Count, FitHash(modelText)));
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"round={round} baseMedian={median:0.####} probes={probesRun} useful={useful} dataset={samples.Count}"));
        }

        File.WriteAllText(modelPath, bestText);

        WriteDataset(datasetPath, samples);
        var report = new DirectiveTrainReport(
            Schema: "two-layer-train-v1",
            Method: "反事实 DAgger：每轮基线闭环记录决策快照，均匀抽点把某一位翻转 H 次决策后同种子 CRN 复跑，ΔR 超阈值即打标签（翻转更好=翻转值/否则原值），权重 |ΔR|；每位一个逻辑回归头做加权交叉熵。",
            Rounds: rounds,
            Probes: probes,
            Hold: hold,
            HoldMs: holdMs,
            MinDelta: minDelta,
            Epochs: epochs,
            LearningRate: learningRate,
            L2: DirectiveTrainer.DefaultL2,
            Rounds_: readings,
            ModelPath: RepositoryPath.Display(modelPath),
            DatasetPath: RepositoryPath.Display(datasetPath),
            Deviations: Deviations(),
            Sets: usedSets,
            HeldOutInTraining: heldOutInTraining,
            FeatureLength: DirectiveFeatures.Length,
            FeatureHash: FeatureLayoutHash(),
            ModelHash: FileSha256(modelPath),
            DatasetHash: FileSha256(datasetPath));

        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine($"model={RepositoryPath.Display(modelPath)} dataset={RepositoryPath.Display(datasetPath)}");
        Console.WriteLine($"out={RepositoryPath.Display(reportPath)}");
        return samples.Count == 0 ? 1 : 0;
    }

    // 特征布局指纹：状态量 + Gain 槽个数；特征增减维时它变，旧模型/旧数据集一眼对不上。
    private static string FeatureLayoutHash() =>
        FitHash(string.Create(
            CultureInfo.InvariantCulture,
            $"directive-features;state={DirectiveFeatures.StateCount};gain={DirectiveFeatures.GainCount}"));

    // 产物文件的 SHA256（大写十六进制），与 Get-FileHash 的读数直接可比。
    private static string FileSha256(string path) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private static DirectiveNet DirectivesFit(
        List<DirectiveSample> samples,
        int epochs,
        DirectiveNet? initial = null,
        float learningRate = DirectiveTrainer.DefaultLearningRate) =>
        DirectiveTrainer.Fit(samples, epochs, learningRate, initial: initial);

    /// <summary>
    /// 按位调样本权重：
    /// <list type="bullet">
    /// <item>Fire 组（零威力动作的直接触发）正例稀少，按类平衡，避免"从不按"的退化解；</item>
    /// <item>Release 组（放行/按住）默认就是放行，保持自然比例，否则会把 Apex / 完美音调等整组按死。</item>
    /// </list>
    /// </summary>
    private static List<DirectiveSample> BalanceWeights(IReadOnlyList<DirectiveSample> samples)
    {
        var positive = new int[BardDirective.BitCount];
        var negative = new int[BardDirective.BitCount];
        foreach (var sample in samples)
        {
            var index = (int)sample.Group - 1;
            if (sample.Label)
                positive[index]++;
            else
                negative[index]++;
        }

        var balanced = new List<DirectiveSample>(samples.Count);
        foreach (var sample in samples)
        {
            var index = (int)sample.Group - 1;
            var weight = 1f;
            if (BardDirectiveGroups.ModeOf(sample.Group) == BardDirectiveMode.Fire)
            {
                var count = sample.Label ? positive[index] : negative[index];
                weight = count == 0 ? 0f : 1f / count;
            }

            balanced.Add(sample with { Weight = weight });
        }

        return balanced;
    }

    /// <summary>G1 模仿：逐决策把参考推导的位图当标签，密集监督（每步每一位）。</summary>
    private static int RunImitation(
        List<(string Set, FflogsReferenceSequence Parse)> parses,
        int epochs,
        string modelPath,
        string datasetPath,
        string reportPath,
        int probes,
        int hold,
        double minDelta,
        IReadOnlyList<DirectiveTrainSet> usedSets,
        bool heldOutInTraining)
    {
        var samples = new List<DirectiveSample>();
        var ratios = new List<double>();
        var calls = 0;
        foreach (var (set, parse) in parses)
        {
            var reading = DirectiveDagger.CollectImitation(parse, set, samples);
            if (!double.IsNaN(reading.BaseRatio))
                ratios.Add(reading.BaseRatio);
            calls += reading.Snapshots;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"imitation set={set} rank={parse.Rank} ratio={reading.BaseRatio:0.####} samples={reading.Samples}"));
        }

        var net = DirectiveTrainer.Fit(BalanceWeights(samples), Math.Max(epochs, 120));
        var modelText = net.Serialize();
        File.WriteAllText(modelPath, modelText);
        WriteDataset(datasetPath, samples);
        var round = new DirectiveTrainRound(
            1, Median(ratios), calls, 0, 0, samples.Count, samples.Count, FitHash(modelText));
        var report = new DirectiveTrainReport(
            Schema: "two-layer-train-v1",
            Method: "G1 模仿：参考推导指令在训练副本上逐决策给每位的标签（密集监督），每位一个逻辑回归头做加权交叉熵。",
            Rounds: 1,
            Probes: probes,
            Hold: hold,
            HoldMs: 0,
            MinDelta: minDelta,
            Epochs: Math.Max(epochs, 120),
            LearningRate: DirectiveTrainer.DefaultLearningRate,
            L2: DirectiveTrainer.DefaultL2,
            Rounds_: [round],
            ModelPath: RepositoryPath.Display(modelPath),
            DatasetPath: RepositoryPath.Display(datasetPath),
            Deviations: Deviations(),
            Sets: usedSets,
            HeldOutInTraining: heldOutInTraining,
            FeatureLength: DirectiveFeatures.Length,
            FeatureHash: FeatureLayoutHash(),
            ModelHash: FileSha256(modelPath),
            DatasetHash: FileSha256(datasetPath));
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, JsonOptions));
        Console.WriteLine($"model={RepositoryPath.Display(modelPath)} dataset={RepositoryPath.Display(datasetPath)}");
        Console.WriteLine($"out={RepositoryPath.Display(reportPath)}");
        return samples.Count == 0 ? 1 : 0;
    }

    // 数据集的 JSONL：一行一个样本，特征数组定长 34，浮点用 invariant 的 R 格式，跨机器逐字节一致。
    private static void WriteDataset(string path, IReadOnlyList<DirectiveSample> samples)
    {
        using var writer = new StreamWriter(path, append: false);
        foreach (var sample in samples)
        {
            var features = string.Join(',', sample.Features.Select(
                value => value.ToString("R", CultureInfo.InvariantCulture)));
            var label = sample.Label ? "true" : "false";
            var weight = sample.Weight.ToString("R", CultureInfo.InvariantCulture);
            writer.Write(string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"lane\":\"{sample.Lane}\",\"group\":{(int)sample.Group},\"label\":{label},\"weight\":{weight},\"nowMs\":{sample.NowMs},\"features\":[{features}]}}"));
            writer.Write('\n');
        }
    }

    private static IReadOnlyList<string> Deviations() =>
    [
        "标签来自自举闭环的 ΔR，不是参考序列的动作；G1 的逐决策参考位不参与训练。",
        "探针只翻转一位、持续 H 次决策；位间交互（例如 Song 与 Finale 同时开）没有探针覆盖。",
        "闭环 targets=1，位对多目标的影响本命令不测。",
        "模型是线性逻辑回归，不是计划里的小 MLP；样本量小的情况下这是有意降级，换 MLP 前先看 selection 增益。",
        "模型文件是纯文本（directive-net-v1），不是计划里写的 directive-policy.json；格式见 DirectiveNet.Serialize。",
    ];

    private static string[] ParseSets(string raw)
    {
        var sets = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (sets.Length == 0)
            throw new ArgumentException("--sets expects a comma-separated list.");
        return sets;
    }

    private static int ParsePositive(string raw, string option)
    {
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new ArgumentException($"{option} expects a positive integer, got '{raw}'.");
        return value;
    }

    private static double Median(List<double> values)
    {
        if (values.Count == 0)
            return double.NaN;
        var sorted = values.OrderBy(v => v).ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
    }

    // 模型指纹：对序列化文本做 FNV-1a，写进报告方便对照"这份读数用的是哪份权重"。
    private static string FitHash(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var character in text)
        {
            hash ^= character;
            hash *= 1099511628211UL;
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static List<FflogsReferenceSequence> LoadParses(string dataRoot, string set)
    {
        var path = Path.Combine(dataRoot, set, FflogsSequenceImporter.SequencesFileName);
        if (!File.Exists(path))
            return [];
        var sequences = new List<FflogsReferenceSequence>(FflogsSequenceImporter.ReadSequences(path));
        sequences.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        return sequences;
    }
}

