using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval fit-candidates`：把 <c>eval deviants --pairs</c> 落下的同父候选标签拟合成一个**候选级线性打分器**。
///
/// <para>
/// 输入是一份 <c>--json</c> 转储，每个决策点给出一组同父候选，每个候选带
/// 「首步强制 + 生产续跑」的实测回报。输出是一份可被生产装载的权重文件：
///
/// <code>
/// score(action, state) = bias[action] + Σ w[action][i] · (feature[i] − mean[i]) / std[i]
/// </code>
/// </para>
/// <para>
/// <b>为什么是"线性 + 动作分块"而不是一个更大的网络。</b> 实测（`engaged` 夹具、留出种子）：
/// 一个**不含任何上下文**的静态动作表就把 top-1 从闭式的 0.397 拉到 0.679，
/// 165 维 × 30 动作的岭回归只把 regret 再降一半（96.5 → 65.1），top-1 一点没涨。
/// 也就是说当前缺的是**动作级先验**，不是更深的函数逼近；在没证明上下文信号有用之前，
/// 参数更多的模型只会把"学不动"藏起来。这条读数写在这里，是为了下次有人想换大模型时
/// 先解释清楚它要超过的是哪一组数。
/// </para>
/// <para>
/// <b>标签按局面中心化。</b> 每个点的标签减去该点候选的均值再拟合：决策永远是"在同一局面里
/// 挑一个"，跨局面不可比的绝对量级（这个窗口本来就比那个窗口值钱）不该进权重。
/// </para>
/// </summary>
internal static class FitCandidatesCommand
{
    /// <summary>特征维度的默认值；必须与 <c>PlanFeatures.Count</c> 一致，读不出时按转储里的长度走。</summary>
    private const int DefaultFeatureCount = 165;

    /// <summary>训练轮数。固定值而不是早停：早停需要一个第三方验证集，而这个命令的输出会被逐字比较。</summary>
    private const int Epochs = 240;

    /// <summary>学习率初值与衰减率：`lr = BaseLearningRate / (1 + epoch × Decay)`。</summary>
    private const double BaseLearningRate = 0.08;

    /// <summary>见 <see cref="BaseLearningRate"/>。</summary>
    private const double LearningRateDecay = 0.02;

    /// <summary>权重范数上限：数值爆炸时把权重拉回球内，而不是让整份产物变成 NaN。</summary>
    private const double MaxWeightNorm = 40.0;

    internal static int Run(CliOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var pairsPath = options.JsonPath
            ?? throw new ArgumentException("eval fit-candidates needs --json=<the eval deviants --pairs dump>.");
        var outputPath = options.OutputPath
            ?? throw new ArgumentException("eval fit-candidates needs --out=<the candidate-prior json to write>.");
        var splitSeed = options.CandidateFitSplitSeed > 0 ? options.CandidateFitSplitSeed : 10_016;
        var lambda = options.CandidateFitLambda > 0 ? options.CandidateFitLambda : 300f;

        var points = ReadPoints(pairsPath);
        if (points.Count == 0)
            throw new InvalidDataException($"{pairsPath}: no candidate points in the dump; was it produced with --pairs?");

        var featureCount = points[0].Features.Length;
        if (featureCount != DefaultFeatureCount)
            Console.Error.WriteLine($"fit-candidates: feature width {featureCount} differs from the expected {DefaultFeatureCount}.");

        var train = points.Where(point => point.Seed < (ulong)splitSeed).ToList();
        var test = points.Where(point => point.Seed >= (ulong)splitSeed).ToList();
        if (train.Count == 0 || test.Count == 0)
            throw new InvalidDataException(
                $"split seed {splitSeed} left {train.Count} training and {test.Count} held-out points; both must be non-empty.");

        var actions = train.SelectMany(static point => point.Candidates.Select(static candidate => candidate.Key))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var actionIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < actions.Length; index++)
            actionIndex[actions[index]] = index;

        var (mean, std) = Standardization(train, featureCount);
        var model = Fit(train, actionIndex, actions.Length, featureCount, lambda, mean, std);

        Report("train", train, model, actionIndex, mean, std);
        Report("held-out", test, model, actionIndex, mean, std);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllText(outputPath, Serialize(model, mean, std, actions, splitSeed, lambda, train.Count, test.Count), Encoding.UTF8);
        Console.WriteLine($"fit-candidates: out={outputPath} actions={actions.Length} features={featureCount} lambda={lambda}");
        return 0;
    }

    /// <summary>一个决策点的标签组：同一父状态下所有候选的实测回报。</summary>
    private sealed record Point(ulong Seed, string Fixture, float[] Features, IReadOnlyList<Candidate> Candidates);

    /// <summary>一个候选：动作键与它的实测回报。</summary>
    private sealed record Candidate(string Key, float Measured);

    /// <summary>拟合出来的参数：每个动作一组偏置与 165 维权重。</summary>
    private sealed class FittedModel
    {
        public required double[] Bias { get; init; }
        public required double[][] Weights { get; init; }
    }

    private static List<Point> ReadPoints(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var points = new List<Point>();
        if (!document.RootElement.TryGetProperty("candidatePoints", out var rows))
            return points;

        foreach (var row in rows.EnumerateArray())
        {
            var features = row.GetProperty("features").EnumerateArray().Select(static value => value.GetSingle()).ToArray();
            var candidates = new List<Candidate>();
            foreach (var candidate in row.GetProperty("candidates").EnumerateArray())
            {
                var measured = candidate.GetProperty("measured").GetSingle();
                if (!float.IsFinite(measured))
                    continue;
                candidates.Add(new Candidate(candidate.GetProperty("key").GetString() ?? string.Empty, measured));
            }

            if (candidates.Count < 2)
                continue;

            points.Add(new Point(
                row.GetProperty("seed").GetUInt64(),
                row.TryGetProperty("fixture", out var fixture) ? fixture.GetString() ?? string.Empty : string.Empty,
                features,
                candidates));
        }

        return points;
    }

    private static (double[] Mean, double[] Std) Standardization(List<Point> train, int featureCount)
    {
        var mean = new double[featureCount];
        var std = new double[featureCount];
        var count = 0;
        foreach (var point in train)
        {
            for (var index = 0; index < featureCount; index++)
                mean[index] += point.Features[index];
            count++;
        }

        for (var index = 0; index < featureCount; index++)
            mean[index] /= Math.Max(count, 1);

        foreach (var point in train)
        {
            for (var index = 0; index < featureCount; index++)
            {
                var delta = point.Features[index] - mean[index];
                std[index] += delta * delta;
            }
        }

        for (var index = 0; index < featureCount; index++)
        {
            std[index] = Math.Sqrt(std[index] / Math.Max(count, 1));
            // 常数特征（例如"这一帧一定成立"的掩码位）除以 0 会把整行变成 NaN；给它们一个安全的分母。
            if (std[index] < 1e-6)
                std[index] = 1.0;
        }

        return (mean, std);
    }

    /// <summary>
    /// 逐局面的小批量梯度下降：每个局面里所有候选一起更新（组内比较才是要拟合的东西）。
    ///
    /// <para>
    /// 不用正规方程：设计矩阵是 `actions × features ≈ 30 × 165` 的交互块，正规方程要解
    /// 4 980 阶方程组（约 4×10¹⁰ 次浮点运算），而这里每行只有 195 个非零，SGD 一遍就够。
    /// 目标函数是组内均方误差 + L2，损失与 <see cref="Report"/> 里的 regret 同源。
    /// </para>
    /// </summary>
    private static FittedModel Fit(
        List<Point> train,
        Dictionary<string, int> actionIndex,
        int actionCount,
        int featureCount,
        double lambda,
        double[] mean,
        double[] std)
    {
        var bias = new double[actionCount];
        var weights = new double[actionCount][];
        for (var action = 0; action < actionCount; action++)
            weights[action] = new double[featureCount];

        var order = new int[train.Count];
        for (var index = 0; index < order.Length; index++)
            order[index] = index;

        var random = new Random(1234);
        for (var epoch = 0; epoch < Epochs; epoch++)
        {
            // 确定性洗牌：同一份转储必须拟出同一份权重，否则"这次比上次好"没法归因。
            for (var index = order.Length - 1; index > 0; index--)
            {
                var swap = random.Next(index + 1);
                (order[index], order[swap]) = (order[swap], order[index]);
            }

            var learningRate = BaseLearningRate / (1 + epoch * LearningRateDecay);
            foreach (var position in order)
            {
                var point = train[position];
                var z = new double[featureCount];
                var squaredNorm = 0.0;
                for (var index = 0; index < featureCount; index++)
                {
                    z[index] = (point.Features[index] - mean[index]) / std[index];
                    squaredNorm += z[index] * z[index];
                }

                // 组内标准化：标签与预测都减去本组均值再除以本组标准差，等价于"只学谁比谁好"，
                // 且误差量级恒为 1 左右——否则不同局面动辄几千的绝对量级会让同一个学习率
                // 在一半局面上爆炸、在另一半上不动（实测：不标准化时连**训练段** top-1 都只有 0.215）。
                var labelMean = point.Candidates.Average(static candidate => (double)candidate.Measured);
                var labelStd = Math.Sqrt(point.Candidates.Average(candidate => {
                    var delta = candidate.Measured - labelMean;
                    return delta * delta;
                }));
                if (labelStd < 1e-3)
                    labelStd = 1.0;

                foreach (var candidate in point.Candidates)
                {
                    // 训练段没出现过的动作没有参数可更新：它不可能被模型选中，也不该被这里凭空初始化。
                    if (!actionIndex.TryGetValue(candidate.Key, out var action))
                        continue;

                    var prediction = bias[action];
                    for (var index = 0; index < featureCount; index++)
                        prediction += weights[action][index] * z[index];

                    var error = prediction - (candidate.Measured - labelMean) / labelStd;
                    if (!double.IsFinite(error))
                        continue;

                    // **归一化步长**（NLMS）：梯度步按 `1 / (z·z + 1)` 缩放。
                    // 不做这一步时，标准化后的 z 有 165 维、z·z ≈ 165，同一个学习率
                    // 会让一次更新把预测推走十几个单位——实测训练段 top-1 只有 0.217，
                    // 那不是"学不动"，是每一步都跨过了解。
                    var step = learningRate * error / (squaredNorm + 1.0);

                    bias[action] -= step;
                    for (var index = 0; index < featureCount; index++)
                        weights[action][index] -= step * z[index] + learningRate * lambda * 1e-4 * weights[action][index];
                }
            }

            ClampNorm(weights);
        }

        return new FittedModel { Bias = bias, Weights = weights };
    }

    private static void ClampNorm(double[][] weights)
    {
        foreach (var row in weights)
        {
            var norm = Math.Sqrt(row.Sum(static value => value * value));
            if (!(norm > MaxWeightNorm))
                continue;

            var scale = MaxWeightNorm / norm;
            for (var index = 0; index < row.Length; index++)
                row[index] *= scale;
        }
    }

    private static void Report(string label, List<Point> points, FittedModel model, Dictionary<string, int> actionIndex, double[] mean, double[] std)
    {
        var hits = 0;
        var counted = 0;
        var regret = 0.0;
        foreach (var point in points)
        {
            var z = new double[point.Features.Length];
            for (var index = 0; index < z.Length; index++)
                z[index] = (point.Features[index] - mean[index]) / std[index];

            var bestMeasured = double.NegativeInfinity;
            var bestPick = double.NegativeInfinity;
            var pickedMeasured = 0.0;
            var picked = false;
            foreach (var candidate in point.Candidates)
            {
                if (candidate.Measured > bestMeasured)
                    bestMeasured = candidate.Measured;

                if (!actionIndex.TryGetValue(candidate.Key, out var action))
                    continue;

                var score = model.Bias[action];
                var row = model.Weights[action];
                for (var index = 0; index < z.Length; index++)
                    score += row[index] * z[index];

                if (score <= bestPick)
                    continue;

                bestPick = score;
                pickedMeasured = candidate.Measured;
                picked = true;
            }

            if (!picked)
                continue;

            counted++;
            if (bestMeasured - pickedMeasured < 1e-3)
                hits++;
            regret += bestMeasured - pickedMeasured;
        }

        if (counted == 0)
            return;

        Console.WriteLine(
            $"fit-candidates: {label,-8} points={counted,4} top1={hits / (double)counted:0.000} regret/point={regret / counted:0.0}");
    }

    private static string Serialize(
        FittedModel model,
        double[] mean,
        double[] std,
        string[] actions,
        int splitSeed,
        double lambda,
        int trainPoints,
        int testPoints)
    {
        var builder = new StringBuilder();
        builder.AppendLine("{");
        builder.AppendLine("  \"featureCount\": " + mean.Length.ToString(CultureInfo.InvariantCulture) + ",");
        builder.AppendLine("  \"lookAheadMs\": 37500,");
        builder.AppendLine("  \"splitSeed\": " + splitSeed.ToString(CultureInfo.InvariantCulture) + ",");
        builder.AppendLine("  \"lambda\": " + lambda.ToString("0.###", CultureInfo.InvariantCulture) + ",");
        builder.AppendLine("  \"trainPoints\": " + trainPoints.ToString(CultureInfo.InvariantCulture) + ",");
        builder.AppendLine("  \"testPoints\": " + testPoints.ToString(CultureInfo.InvariantCulture) + ",");
        builder.AppendLine("  \"featureMean\": " + Floats(mean) + ",");
        builder.AppendLine("  \"featureStd\": " + Floats(std) + ",");
        builder.AppendLine("  \"actions\": [");
        for (var action = 0; action < actions.Length; action++)
        {
            var comma = action == actions.Length - 1 ? string.Empty : ",";
            builder.Append("    { \"key\": \"").Append(actions[action].Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\", \"bias\": ")
                .Append(model.Bias[action].ToString("0.######", CultureInfo.InvariantCulture))
                .Append(", \"weights\": ").Append(Floats(model.Weights[action])).Append(" }").AppendLine(comma);
        }

        builder.AppendLine("  ]");
        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string Floats(IReadOnlyList<double> values)
    {
        var builder = new StringBuilder("[");
        for (var index = 0; index < values.Count; index++)
        {
            if (index > 0)
                builder.Append(", ");
            builder.Append(values[index].ToString("0.######", CultureInfo.InvariantCulture));
        }

        return builder.Append(']').ToString();
    }
}
