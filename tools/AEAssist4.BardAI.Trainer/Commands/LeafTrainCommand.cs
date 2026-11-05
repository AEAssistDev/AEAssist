using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval leaf-train`（训练方案 P3）：**把叶子日志训成残差价值模型**。
///
/// <para>
/// 输入是 `eval leaf-log` 写出的 JSONL，输出是一份 <see cref="PlanModelBundle"/> 与一份
/// 训练报告（loss 曲线、验证读数、同父排序一致率）。产物 <c>labelUnit</c> 写成
/// <see cref="PlanResidualLabel.LabelUnit"/>，于是装载方（<c>BardValueEstimator</c>）
/// 会按 <c>闭式 + clip(ρ)·scale</c> 还原，而不是把它当回报直接使用。
/// </para>
/// <para>
/// **对照臂一起训、一起报**（计划 P3"对照 blind / linear"）：
/// ① 残差 MLP（Huber 或 HuberRanking）；② 线性残差（正态方程闭式解）；③ 盲基线（恒 0 残差，
/// 也就是"不装模型"）。三条臂的验证损失与同父排序一致率打在同一张表上，
/// 这样"模型有没有用"是一个可比出来的数，而不是一个说法。
/// </para>
/// </summary>
internal static class LeafTrainCommand
{
    /// <summary>验证 / 密封集占比（与 `train-model` 的默认划分一致）。</summary>
    private const int ValidationPercent = 30;

    /// <summary>密封集占比。</summary>
    private const int SealedPercent = 30;

    internal static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var inputPath = options.InputPath ?? Path.Combine("artifacts", "planner", "leaf-log.jsonl");
        if (!File.Exists(inputPath))
            throw new FileNotFoundException($"leaf log not found: {inputPath}", inputPath);

        var loss = ResolveLoss(options.Tag);
        var queries = ReadQueries(inputPath, out var skipped);
        if (queries.Count == 0)
        {
            Console.Error.WriteLine($"leaf-train: {inputPath} holds no readable query; nothing to train on.");
            return 1;
        }

        var log = new PlanLeafQueryLog();
        foreach (var query in queries)
            log.Record(in query);

        var examples = log.ToTrainingExamples();
        Console.WriteLine(
            $"leaf-train in={inputPath} queries={queries.Count} skipped={skipped} shipped={examples.Length}"
            + $" discarded={log.Discarded} loss={LossName(loss)}"
            + (log.FirstDiscardReason is { } reason ? $" firstDiscard={reason}" : string.Empty));

        if (examples.Length < 32)
        {
            // 32 条是"能分出至少两组"的下限：训练器的划分按 episodeKey 分组，
            // 少于这个数时验证集读数全是噪声，训出来的东西不该进下一步。
            Console.Error.WriteLine(
                $"leaf-train: only {examples.Length} usable samples; a split needs at least 32. "
                + "Widen --seeds or --points on `eval leaf-log` first.");
            return 1;
        }

        var report = PlanMlpTrainer.Train(examples, ValidationPercent, SealedPercent, loss);
        var linear = FitLinearControl(examples, out var linearWeights);
        var blind = BlindControl(examples);

        Console.WriteLine(
            $"  episodes={DistinctEpisodes(examples)} train={report.TrainCount} validation={report.ValidationCount}"
            + $" sealed={report.SealedCount} epochs={report.EpochsRun} bestEpoch={report.BestEpoch}");
        Console.WriteLine(
            $"  {LossName(loss),-14} train={report.TrainLoss,10:0.######} validation={report.ValidationLoss,10:0.######}"
            + $" sealed={SealedLoss(report, examples),10:0.######}");
        Console.WriteLine(linear.Describe());
        Console.WriteLine(blind.Describe());

        // 信号判据：模型对训练集的解释必须**显著好于**盲基线。盲基线在同一批样本上的
        // 损失就是目标方差（恒 0 预测）；模型若压不下去，装了也只是个常数。
        var improvement = blind.ValidationLoss > 0f
            ? 1f - (report.ValidationLoss / blind.ValidationLoss)
            : 0f;
        Console.WriteLine($"  validation loss vs blind: {improvement:P2}");

        var state = BardFixture.CreateStart(BardFixture.CreateKernel(60_000));
        var environment = PlanModelIdentity.Environment(in state);
        var bundle = PlanMlpTrainer.ToBundle(
            report,
            environment.FactsHash,
            environment.MechanicsHash,
            source: $"leaf-log={Path.GetFileName(inputPath)};loss={LossName(loss)}",
            labelUnit: PlanResidualLabel.LabelUnit);

        var output = options.OutputPath ?? Path.Combine("artifacts", "planner", "residual.model.json");
        var directory = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(directory);
        PlanModelBundleSerializer.Save(bundle, output);

        Console.WriteLine($"  bundle={output} hash={bundle.Hash[..16]} label={bundle.LabelUnit}");

        // **报告（`PlanModelReport`）与产物一起落盘。**
        //
        // 没有它，`certify-model --report` 就没有输入，"训练只产开发证据、认证是另一次调用"
        // 这条结构约束在这里断掉：产物能造出来，却永远走不到认证那一步。
        // 三个哈希必须取**重新装载后**的值（`reloaded.Hash/FactsHash/MechanicsHash`），
        // 不能拿内存里那份对象的：认证会逐字比对报告与产物文件的哈希，
        // 序列化往返只要有一处不同，报告就指向一份不存在的产物。
        //
        // 排序一致率**在这里真算**，不是填 0：`PlanModelCertificateGate` 要求
        // `RankingAgreement - LinearAgreement >= 0.05`，填 0 会让任何产物都过不了门，
        // 填 1 会让任何产物都过门——两种都等于把这一栏变成常数。
        var siblings = MeasureSiblingRanking(examples, report, linearWeights);
        Console.WriteLine(
            $"  rankingSibling mlp={siblings.Mlp.Describe()} linear={siblings.Linear.Describe()}"
            + $" groups={siblings.Groups}");

        var reloaded = PlanModelBundleSerializer.LoadFile(output);
        var reportPath = Path.ChangeExtension(output, ".report.json");
        var reportDirectory = Path.GetDirectoryName(Path.GetFullPath(reportPath))!;
        Directory.CreateDirectory(reportDirectory);
        var evidence = new PlanModelReport(
            PlanModelReport.CurrentVersion,
            reloaded.Hash,
            reloaded.FactsHash,
            reloaded.MechanicsHash,
            report.Loss,
            report.TrainCount + report.ValidationCount + report.SealedCount,
            truncated: log.Discarded,
            report.ValidationCount,
            siblings.Mlp.Agreement,
            siblings.Linear.Agreement,
            siblings.Mlp.Comparable,
            report.TargetScale);
        PlanModelEvidenceSerializer.Save(PlanModelEvidenceSerializer.ToJson(evidence), reportPath);
        Console.WriteLine($"  report={reportPath}");

        // 装载判据：产物必须能被**生产装载器**接受，否则后面所有读数都是幻觉。
        var verdict = PlanModelBundleLoader.Inspect(bundle, in environment);
        Console.WriteLine($"  loader={verdict.Describe()}");
        if (!verdict.IsAccepted)
        {
            Console.Error.WriteLine($"leaf-train: the exported bundle is not loadable ({verdict.Rejection}: {verdict.Detail}).");
            return 1;
        }

        return improvement > 0f ? 0 : 1;
    }

    private static PlanTrainingLoss ResolveLoss(string? tag) => tag?.ToLowerInvariant() switch
    {
        "huber" or null or "" => PlanTrainingLoss.Huber,
        "huber-ranking" or "ranking" => PlanTrainingLoss.HuberRanking,
        "mse" => PlanTrainingLoss.MeanSquaredError,
        _ => throw new ArgumentException($"--tag must be huber|huber-ranking|mse (got '{tag}')."),
    };

    private static string LossName(PlanTrainingLoss loss) => loss switch
    {
        PlanTrainingLoss.Huber => "huber",
        PlanTrainingLoss.HuberRanking => "huber-ranking",
        PlanTrainingLoss.MeanSquaredError => "mse",
        _ => loss.ToString().ToLowerInvariant(),
    };

    private static int DistinctEpisodes(PlanTrainingExample[] examples)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var example in examples)
            keys.Add(example.EpisodeKey);
        return keys.Count;
    }

    /// <summary>
    /// 读 JSONL。坏行**跳过并计数**而不是抛：一份几万行的日志里出现一行截断（进程被杀）
    /// 不该让整份数据不可用，但也必须在读数里看得见。
    /// </summary>
    private static List<PlanLeafQuery> ReadQueries(string path, out int skipped)
    {
        var queries = new List<PlanLeafQuery>();
        skipped = 0;
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var features = new float[PlanFeatures.Count];
                var values = root.GetProperty("features");
                if (values.GetArrayLength() != PlanFeatures.Count)
                {
                    skipped++;
                    continue;
                }

                var cursor = 0;
                foreach (var value in values.EnumerateArray())
                    features[cursor++] = value.GetSingle();

                queries.Add(new PlanLeafQuery(
                    features,
                    root.GetProperty("closedForm").GetSingle(),
                    root.GetProperty("scale").GetSingle(),
                    root.GetProperty("measured").GetSingle(),
                    root.GetProperty("episodeKey").GetString() ?? "unknown",
                    root.GetProperty("atMs").GetInt64(),
                    root.GetProperty("horizonMs").GetInt64()));
            }
            catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                skipped++;
            }
        }

        return queries;
    }

    /// <summary>
    /// 对照臂：线性残差，**岭正规方程**闭式解（确定性，不开迭代）。
    ///
    /// <para>
    /// 不复用 <see cref="PlanLinearValue"/>：那个类只有 3 个特征（"剩余视域 / 自身状态条数 /
    /// 目标状态条数"），是给诱导搜索做可读性演示的。这里要喂的是 165 维的生产特征行，
    /// 硬套会抛"feature row must have 3 entries"。线性对照的意义是"同一个特征空间里线性模型够不够"，
    /// 所以必须用同一份 165 维特征。
    /// </para>
    /// <para>
    /// 加岭项 λ=1e-3：165 维上特征之间共线（状态位图大量恒零），裸正规方程会奇异；
    /// 岭项是**数值稳定手段**，且是固定的、可复现的，不是"调出来的超参"。
    /// </para>
    /// </summary>
    private static ControlReading FitLinearControl(PlanTrainingExample[] examples, out double[] weights)
    {
        var rows = BuildRows(examples);
        var targets = Targets(examples);
        var dimension = PlanFeatures.Count;
        var ata = new double[dimension, dimension];
        var atb = new double[dimension];

        for (var sample = 0; sample < rows.Length; sample++)
        {
            if (PlanDatasetSplit.BucketOf(examples[sample].EpisodeKey, ValidationPercent, SealedPercent)
                != PlanDatasetSplit.Bucket.Train)
                continue;

            var x = rows[sample];
            var y = targets[sample];
            for (var row = 0; row < dimension; row++)
            {
                atb[row] += x[row] * y;
                for (var column = row; column < dimension; column++)
                    ata[row, column] += x[row] * x[column];
            }
        }

        const double ridge = 1e-3;
        for (var index = 0; index < dimension; index++)
        {
            ata[index, index] += ridge;
            for (var column = index + 1; column < dimension; column++)
                ata[column, index] = ata[index, column];
        }

        weights = Solve(ata, atb, dimension);
        var probe = new float[dimension];
        var solution = weights;
        return Evaluate("linear", rows, examples, (features, row) =>
        {
            Array.Copy(row, probe, dimension);
            return Dot(solution, probe);
        });
    }

    /// <summary>
    /// **同父排序一致率**：把验证集里的样本按 episode 分组，让两条臂在同一批组内对上打分。
    ///
    /// <para>
    /// 为什么必须"同父"：`PlanModelReport` 的 `RankingAgreement - LinearAgreement` 是认证门的
    /// 一票（`PlanModelCertificateGate.MinimumAdvantageOverLinear`）。若允许跨 episode 比较，
    /// 那条差值主要在说"这场战斗比那场值钱"——两臂都会答对，差值被抹平；
    /// 而同父比较问的才是"同一局面里 A 与 B 谁更值"，那正是搜索要用的性质。
    /// </para>
    /// <para>
    /// 只有验证集参与：排序一致率是**选择**读数，用训练行算它会泄漏。
    /// </para>
    /// </summary>
    private static SiblingRanking MeasureSiblingRanking(
        PlanTrainingExample[] examples,
        PlanTrainingReport report,
        double[] linearWeights)
    {
        var rows = new List<float[]>(capacity: examples.Length);
        var targets = new List<float>(capacity: examples.Length);
        var groups = new List<long>(capacity: examples.Length);
        var ids = new Dictionary<string, long>(StringComparer.Ordinal);

        for (var index = 0; index < examples.Length; index++)
        {
            if (PlanDatasetSplit.BucketOf(examples[index].EpisodeKey, ValidationPercent, SealedPercent)
                != PlanDatasetSplit.Bucket.Validation)
                continue;

            if (!ids.TryGetValue(examples[index].EpisodeKey, out var group))
            {
                group = ids.Count;
                ids.Add(examples[index].EpisodeKey, group);
            }

            rows.Add(examples[index].Features);
            targets.Add(examples[index].Target);
            groups.Add(group);
        }

        if (rows.Count < 2)
            return new SiblingRanking(new PlanRankingMetric(0, 0), new PlanRankingMetric(0, 0), 0);

        var featureSpan = CollectionsMarshal.AsSpan(rows);
        var targetSpan = CollectionsMarshal.AsSpan(targets);
        var groupSpan = CollectionsMarshal.AsSpan(groups);
        var probe = new float[PlanFeatures.Count];

        var mlp = PlanRankingEvaluator.MeasureWithinGroups(
            featureSpan, targetSpan, groupSpan, report.Predict);
        var linear = PlanRankingEvaluator.MeasureWithinGroups(
            featureSpan, targetSpan, groupSpan, features =>
            {
                var length = Math.Min(features.Length, probe.Length);
                features[..length].CopyTo(probe);
                return length == linearWeights.Length ? Dot(linearWeights, probe) : 0f;
            });

        return new SiblingRanking(mlp, linear, ids.Count);
    }

    private readonly record struct SiblingRanking(PlanRankingMetric Mlp, PlanRankingMetric Linear, int Groups);

    /// <summary>高斯消元解 <c>A w = b</c>（带部分主元）。奇异时返回全零（= 退化成盲基线）。</summary>
    private static double[] Solve(double[,] matrix, double[] rhs, int dimension)
    {
        var a = (double[,])matrix.Clone();
        var b = (double[])rhs.Clone();

        for (var pivot = 0; pivot < dimension; pivot++)
        {
            var best = pivot;
            for (var row = pivot + 1; row < dimension; row++)
            {
                if (Math.Abs(a[row, pivot]) > Math.Abs(a[best, pivot]))
                    best = row;
            }

            if (Math.Abs(a[best, pivot]) < 1e-12)
                return new double[dimension];

            if (best != pivot)
            {
                for (var column = 0; column < dimension; column++)
                    (a[pivot, column], a[best, column]) = (a[best, column], a[pivot, column]);
                (b[pivot], b[best]) = (b[best], b[pivot]);
            }

            var scale = a[pivot, pivot];
            for (var row = pivot + 1; row < dimension; row++)
            {
                var factor = a[row, pivot] / scale;
                if (factor == 0d)
                    continue;

                for (var column = pivot; column < dimension; column++)
                    a[row, column] -= factor * a[pivot, column];
                b[row] -= factor * b[pivot];
            }
        }

        var solution = new double[dimension];
        for (var row = dimension - 1; row >= 0; row--)
        {
            var sum = b[row];
            for (var column = row + 1; column < dimension; column++)
                sum -= a[row, column] * solution[column];
            solution[row] = sum / a[row, row];
        }

        return solution;
    }

    private static float Dot(double[] weights, float[] features)
    {
        var sum = 0d;
        for (var index = 0; index < weights.Length; index++)
            sum += weights[index] * features[index];
        return (float)sum;
    }

    /// <summary>对照臂：盲基线（恒 0 残差 = 不装模型）。</summary>
    private static ControlReading BlindControl(PlanTrainingExample[] examples)
    {
        var rows = BuildRows(examples);
        return Evaluate(name: "blind", rows, examples, static (_, _) => 0f);
    }

    /// <summary>
    /// 三条臂用**同一份划分**评：`PlanDatasetSplit` 的分桶是键的纯函数，
    /// 所以这里重算一遍就能落到与训练器相同的三侧，不需要训练器把下标暴露出来。
    /// </summary>
    private static ControlReading Evaluate(
        string name,
        float[][] rows,
        PlanTrainingExample[] examples,
        Func<float[], float[], float> predict)
    {
        var feature = new float[PlanFeatures.Count];
        var targets = Targets(examples);
        double validation = 0d;
        var validationCount = 0;

        for (var index = 0; index < rows.Length; index++)
        {
            var bucket = PlanDatasetSplit.BucketOf(examples[index].EpisodeKey, ValidationPercent, SealedPercent);
            if (bucket != PlanDatasetSplit.Bucket.Validation)
                continue;

            Array.Copy(rows[index], feature, feature.Length);
            var error = predict(feature, rows[index]) - targets[index];
            validation += (double)error * error;
            validationCount++;
        }

        var loss = validationCount > 0 ? (float)(validation / validationCount) : float.NaN;
        return new ControlReading(name, validationCount, loss);
    }

    private static float[][] BuildRows(PlanTrainingExample[] examples)
    {
        var rows = new float[examples.Length][];
        for (var index = 0; index < examples.Length; index++)
            rows[index] = examples[index].Features;
        return rows;
    }

    private static float[] Targets(PlanTrainingExample[] examples)
    {
        var targets = new float[examples.Length];
        for (var index = 0; index < examples.Length; index++)
            targets[index] = examples[index].Target;
        return targets;
    }

    /// <summary>密封集损失：训练器不暴露密封集读数，这里用同一份划分重算一次。</summary>
    private static float SealedLoss(PlanTrainingReport report, PlanTrainingExample[] examples)
    {
        var feature = new float[PlanFeatures.Count];
        double total = 0d;
        var count = 0;
        foreach (var example in examples)
        {
            if (PlanDatasetSplit.BucketOf(example.EpisodeKey, ValidationPercent, SealedPercent)
                != PlanDatasetSplit.Bucket.SealedTest)
                continue;

            Array.Copy(example.Features, feature, feature.Length);
            var error = report.Predict(feature) - example.Target;
            total += (double)error * error;
            count++;
        }

        return count > 0 ? (float)(total / count) : float.NaN;
    }

    private readonly record struct ControlReading(string Name, int Count, float ValidationLoss)
    {
        public string Describe() => string.Format(
            CultureInfo.InvariantCulture,
            "  {0,-14} validation={1,10:0.######} samples={2}",
            Name,
            float.IsNaN(ValidationLoss) ? double.NaN : ValidationLoss,
            Count);
    }
}
