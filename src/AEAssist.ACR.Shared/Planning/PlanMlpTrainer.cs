namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **开发用训练器**：把带完整回报标签的样本拟合成一个 <see cref="PlanMlp"/>。
///
/// <para>
/// 配置是**写死的开发起点**，不是调优结果：<c>68 → 64 ReLU → 1</c>、MSE、Adam
/// <c>lr=1e-3</c>、batch <c>128</c>、最多 <c>100</c> epochs、验证 patience <c>10</c>、
/// 梯度范数裁剪 <c>1</c>、seed <c>7</c>。计划 §4.2 第 5 条要求它可复现，
/// 所以这些数字必须是常量而不是可传参数——一个"参数都能调"的训练器没法回答
/// "同一份数据跑两次结果一样吗"。
/// </para>
/// <para>
/// <b>它交付的是开发候选，不是可部署模型。</b>任何由它产出的
/// <see cref="PlanTrainingReport"/> 都带 <see cref="PlanTrainingReport.IsCertified"/> = <c>false</c>，
/// 因为外部保真认证还没通过。这个字段是**常量而不是标记**：
/// 训练器没有能力把自己标成已认证。
/// </para>
/// <para>
/// <b>三个"只准看训练集"的地方</b>（计划 §4.2 第 6 条）：归一化统计、标签尺度、
/// 以及早停用的验证损失。它们各自只从自己的那一侧拟合/读取，任何一处偷看全集
/// 都会让报告里的验证读数变成乐观估计。
/// </para>
/// </summary>
public static class PlanMlpTrainer
{
    /// <summary>隐层宽度（固定配置，不随数据变）。</summary>
    public const int HiddenCount = 64;

    /// <summary>Adam 学习率。</summary>
    public const float LearningRate = 1e-3f;

    /// <summary>每批样本数。</summary>
    public const int BatchSize = 128;

    /// <summary>最多训练多少轮。</summary>
    public const int MaxEpochs = 100;

    /// <summary>验证损失连续多少轮不降就停。</summary>
    public const int Patience = 10;

    /// <summary>梯度**全局范数**的裁剪上限。</summary>
    public const float GradientClip = 1f;

    /// <summary>初始化与打乱用的种子。</summary>
    public const ulong Seed = 7;

    /// <summary>Adam 一阶矩的衰减率。</summary>
    private const float BetaOne = 0.9f;

    /// <summary>Adam 二阶矩的衰减率。</summary>
    private const float BetaTwo = 0.999f;

    /// <summary>Adam 分母的稳定项。</summary>
    private const float AdamEpsilon = 1e-8f;

    /// <summary>打乱与初始化用的步长下限（避免 0 步长导致无限循环）。</summary>
    private const float MinScale = 1e-6f;

    /// <summary>
    /// 训练一个模型。
    ///
    /// <para>
    /// 样本必须带 <see cref="PlanTrainingExample.EpisodeKey"/>：划分按 **episode** 分组，
    /// 同一条轨迹里相邻的样本不许一半进训练、一半进验证——那样验证读数度量的是"记不记得住
    /// 这条轨迹"，而不是"能不能推广"。
    /// </para>
    /// </summary>
    /// <param name="examples">带标签的样本（顺序不影响结果，种子固定）。</param>
    /// <param name="validationPercent">按 episode 划给验证集的百分比。</param>
    /// <param name="sealedPercent">按 episode 划给封存集的百分比（本开发阶段不参与任何拟合）。</param>
    /// <exception cref="ArgumentException">样本为空、宽不符、或标签不是有限值。</exception>
    public static PlanTrainingReport Train(
        ReadOnlySpan<PlanTrainingExample> examples,
        int validationPercent = 30,
        int sealedPercent = 30)
    {
        if (examples.IsEmpty)
            throw new ArgumentException("training needs at least one example", nameof(examples));

        for (var index = 0; index < examples.Length; index++)
        {
            var example = examples[index];
            if (example.Features is null || example.Features.Length != PlanFeatures.Count)
            {
                throw new ArgumentException(
                    $"example {index} must carry exactly {PlanFeatures.Count} features", nameof(examples));
            }

            if (!float.IsFinite(example.Target))
                throw new ArgumentException($"example {index} has a non-finite target", nameof(examples));
            if (string.IsNullOrEmpty(example.EpisodeKey))
                throw new ArgumentException($"example {index} has no episode key", nameof(examples));

            // 特征里的 `NaN` 比目标里的更难发现：它会先污染归一化统计（于是每一列都变成
            // `NaN`），再让所有权重变成 `NaN`，最后在 `PlanMlp` 构造期才报"权重 0 不是有限数"
            // ——那个报错指着的是结果而不是原因。
            for (var column = 0; column < example.Features.Length; column++)
            {
                if (!float.IsFinite(example.Features[column]))
                {
                    throw new ArgumentException(
                        $"example {index} has a non-finite feature at column {column}", nameof(examples));
                }
            }
        }

        // **划分按 episode 分组**：`PlanDatasetSplit` 保证同一个 key 不跨集合。
        var groupKeys = new string[examples.Length];
        for (var index = 0; index < examples.Length; index++)
            groupKeys[index] = examples[index].EpisodeKey;

        var buckets = new PlanDatasetSplit.Bucket[examples.Length];
        PlanDatasetSplit.Assign(groupKeys, validationPercent, sealedPercent, buckets);

        var train = IndicesOf(buckets, PlanDatasetSplit.Bucket.Train);
        var validation = IndicesOf(buckets, PlanDatasetSplit.Bucket.Validation);
        var sealedCount = examples.Length - train.Length - validation.Length;

        if (train.Length == 0)
            throw new ArgumentException("the split left no training examples", nameof(examples));

        // **归一化只拟合训练集。** 用全集的均值/尺度会把验证集的分布信息带进模型，
        // 于是验证损失偏乐观，而这种泄漏在读数上完全看不出来。
        var normalization = FitNormalization(examples, train);

        var features = new float[examples.Length][];
        for (var index = 0; index < examples.Length; index++)
        {
            var row = (float[])examples[index].Features!.Clone();
            normalization.Apply(row);
            features[index] = row;
        }

        var (lower, upper) = FeatureBounds(examples, train);

        // **标签也要按训练集标准化**（计划 §4.2 第 6 条："标签尺度只拟合训练集"）。
        // 不做的后果不是"收敛慢一点"，而是**收敛不了**：目标量级是几十，而模型从
        // 偏置 0 起步，固定配置（100 轮、lr 1e-3）走不到那个量级，训练 MSE 会停在
        // 目标方差本身附近——看起来像"这个网络学不会线性函数"。
        var (targetMean, targetScale) = FitTargetScale(examples, train);

        // 目标值单独拷一份：`TrainingLoop` 不该持有那条 `ReadOnlySpan` 的生命周期
        // （它的生命周期只在本次调用内，而训练循环是跨调用的私有状态）。
        var targets = new float[examples.Length];
        for (var index = 0; index < examples.Length; index++)
            targets[index] = (examples[index].Target - targetMean) / targetScale;

        var rng = new DeterministicRandom(Seed);
        var weights = InitializeWeights(rng);

        var epoch = new TrainingLoop(features, targets, train, validation, lower, upper);

        var best = epoch.Run(weights, rng);

        // **把标签尺度折进输出层**，而不是留在外面。
        //
        // 训练时目标被标准化成 `(y - mean) / scale`，于是网络的输出也是标准化的；
        // 若把还原放在模型之外，装载器（它只知道"归一化特征 → 前向 → 原始单位"这一条路）
        // 会按未还原的读数对账黄金向量，于是每一条都差一个 `scale` —— 那不是模型坏了，
        // 是"还原"这件事被放错了地方。折进权重之后，`PlanMlp.Forward` 直接给出原始单位，
        // 与 `LoadedPlanModel.Evaluate` 的口径一致。
        FoldTargetScale(best, targetMean, targetScale);

        var model = new PlanMlp(HiddenCount, PlanActivation.Relu, best);

        return new PlanTrainingReport(
            model,
            normalization,
            lower,
            upper,
            targetMean,
            targetScale,
            BestEpoch: epoch.BestEpoch,
            EpochsRun: epoch.EpochsRun,
            TrainLoss: epoch.BestTrainLoss * targetScale * targetScale,
            ValidationLoss: epoch.BestValidationLoss * targetScale * targetScale,
            TrainCount: train.Length,
            ValidationCount: validation.Length,
            SealedCount: sealedCount,
            TotalCount: examples.Length);
    }

    /// <summary>
    /// 把训练结果做成一份可装载的产物。
    ///
    /// <para>
    /// 黄金向量在**导出这一刻**用与装载完全相同的流程算出（归一化 → 前向），
    /// 于是"导出时算的"与"装载时对账的"是同一条路。写死一份数字会让两边各自演化。
    /// </para>
    /// <para>
    /// 产物带 <c>dirtySnapshot: true</c> 与一条明说"未认证"的 <c>source</c>：
    /// 闸门要能一眼看出它不是发布候选。
    /// </para>
    /// </summary>
    /// <param name="report">训练结果。</param>
    /// <param name="factsHash">当前事实表哈希。</param>
    /// <param name="mechanicsHash">当前机制表哈希。</param>
    /// <param name="source">出处串（会被写进产物并参与哈希）。</param>
    public static PlanModelBundle ToBundle(
        PlanTrainingReport report,
        string factsHash,
        string mechanicsHash,
        string source = "dev-uncertified")
    {
        ArgumentNullException.ThrowIfNull(report);

        var golden = BuildGoldenVectors(report);
        return new PlanModelBundle(
            PlanModelBundle.CurrentVersion,
            createdUtc: null,
            source: source,
            dirtySnapshot: true,
            hiddenCount: PlanMlpTrainer.HiddenCount,
            activation: PlanActivation.Relu,
            weights: report.Model.ToWeights(),
            normalization: report.Normalization,
            inputLowerBound: report.InputLowerBound,
            inputUpperBound: report.InputUpperBound,
            labelUnit: "return-to-go",
            computeBudgetMicroseconds: 0,
            nodeBudget: 0,
            factsHash,
            mechanicsHash,
            PlanModelBundle.DefaultGoldenTolerance,
            golden);
    }

    /// <summary>
    /// 用**训练好的**模型与其归一化算出四类黄金向量。
    ///
    /// <para>
    /// 四类必须覆盖装载器要求的两档（<see cref="PlanGoldenVectorKind.MissingInput"/> 与
    /// <see cref="PlanGoldenVectorKind.Saturated"/>），另外两档各钉一个边界：
    /// <see cref="PlanGoldenVectorKind.Sample"/> 是"典型行"，
    /// <see cref="PlanGoldenVectorKind.Zero"/> 抓"隐层偏置被漏加"（全零输入时输出必须等于
    /// 权重里那个 output bias，而不是 0）。
    /// </para>
    /// </summary>
    private static PlanGoldenVector[] BuildGoldenVectors(PlanTrainingReport report)
    {
        var kinds = new[]
        {
            PlanGoldenVectorKind.Sample,
            PlanGoldenVectorKind.MissingInput,
            PlanGoldenVectorKind.Saturated,
            PlanGoldenVectorKind.Zero
        };

        var vectors = new PlanGoldenVector[kinds.Length];
        for (var index = 0; index < kinds.Length; index++)
        {
            var features = new float[PlanFeatures.Count];
            var mask = new byte[PlanFeatures.MaskBytes];

            switch (kinds[index])
            {
                case PlanGoldenVectorKind.Sample:
                    // 典型行：训练集归一化后的均值等价物，即"原始均值"。
                    for (var i = 0; i < features.Length; i++)
                        features[i] = report.Normalization.Mean[i];
                    break;
                case PlanGoldenVectorKind.MissingInput:
                    // 掩码置满：这一行里有读不到的量。特征本身保持 0。
                    mask.AsSpan().Fill(0xFF);
                    break;
                case PlanGoldenVectorKind.Saturated:
                    for (var i = 0; i < features.Length; i++)
                        features[i] = report.InputUpperBound;
                    break;
                case PlanGoldenVectorKind.Zero:
                    break;
            }

            var row = (float[])features.Clone();
            report.Normalization.Apply(row);

            // 权重里的输出层已经折过标签尺度（见 `FoldTargetScale`），于是
            // `Forward` 的口径**就是原始单位**，与 `LoadedPlanModel.Evaluate` 完全一致。
            // 这里再做一次乘以 `TargetScale` 会把还原算两次。
            vectors[index] = new PlanGoldenVector(features, mask, report.Model.Forward(row), kinds[index]);
        }

        return vectors;
    }

    // 把"标签标准化"折进输出层：`y = scale * out + mean` 等价于把输出权重乘 scale、
    // 输出偏置换成 `scale * bias + mean`。隐层不动，所以这是**恒等变换**，
    // 但做完之后 `PlanMlp.Forward` 的口径就是原始单位，装载器不需要知道训练做过缩放。
    private static void FoldTargetScale(float[] weights, float targetMean, float targetScale)
    {
        var outputStart = weights.Length - PlanMlpTrainer.HiddenCount - 1;
        for (var index = 0; index < HiddenCount; index++)
            weights[outputStart + index] *= targetScale;

        weights[^1] = weights[^1] * targetScale + targetMean;
    }

    // 训练集上标签的均值与尺度。**从训练集拟合**，与特征归一化同一个纪律：
    // 用全集拟合会把验证集的标签分布带进模型（于是"验证损失"其实带着答案）。
    private static (float Mean, float Scale) FitTargetScale(
        ReadOnlySpan<PlanTrainingExample> examples,
        int[] train)
    {
        var sum = 0f;
        for (var index = 0; index < train.Length; index++)
            sum += examples[train[index]].Target;
        var mean = sum / train.Length;

        var sumSquares = 0f;
        for (var index = 0; index < train.Length; index++)
        {
            var delta = examples[train[index]].Target - mean;
            sumSquares += delta * delta;
        }

        // 与特征侧同一条理由：n=1 时没有方差可言，用 1（不做缩放）而不是 0。
        var scale = train.Length > 1 ? MathF.Sqrt(sumSquares / (train.Length - 1)) : 0f;
        return (mean, scale > MinScale ? scale : 1f);
    }

    // 训练集上的每列均值与尺度（标准差；为 0 时取 1，因为装载器要求尺度严格大于 0）。
    private static PlanFeatureNormalization FitNormalization(
        ReadOnlySpan<PlanTrainingExample> examples,
        int[] train)
    {
        var mean = new float[PlanFeatures.Count];
        var scale = new float[PlanFeatures.Count];

        for (var column = 0; column < PlanFeatures.Count; column++)
        {
            var sum = 0f;
            for (var index = 0; index < train.Length; index++)
                sum += examples[train[index]].Features![column];

            var columnMean = sum / train.Length;
            mean[column] = columnMean;

            var sumSquares = 0f;
            for (var index = 0; index < train.Length; index++)
            {
                var delta = examples[train[index]].Features![column] - columnMean;
                sumSquares += delta * delta;
            }

            // **除数是 n-1，且 n=1 时没有方差可言**：那时用 1（等于不做缩放），
            // 而不是把尺度写成 0——装载器会拒载尺度为 0 的产物，而那是正确反应。
            var variance = train.Length > 1 ? sumSquares / (train.Length - 1) : 0f;
            var standardDeviation = MathF.Sqrt(variance);
            scale[column] = standardDeviation > MinScale ? standardDeviation : 1f;
        }

        var normalization = new PlanFeatureNormalization(mean, scale);
        normalization.Validate();
        return normalization;
    }

    // 原始特征的取值界：训练集的最小/最大值，留一点余量。
    // 装载器会拒收落在界外的输入，所以界必须是"训练时见过的范围"而不是全集范围。
    private static (float Lower, float Upper) FeatureBounds(
        ReadOnlySpan<PlanTrainingExample> examples,
        int[] train)
    {
        var lower = float.PositiveInfinity;
        var upper = float.NegativeInfinity;
        for (var index = 0; index < train.Length; index++)
        {
            var row = examples[train[index]].Features!;
            for (var column = 0; column < row.Length; column++)
            {
                if (row[column] < lower)
                    lower = row[column];
                if (row[column] > upper)
                    upper = row[column];
            }
        }

        // 退化情形（训练集所有列都是同一个数）：给一个非空区间，否则界本身不合法。
        if (!(upper > lower))
        {
            lower -= 1f;
            upper += 1f;
        }

        // **0 必须落在界内**：`PlanFeatures` 对读不到的量写 0 并把掩码位置 1，所以
        // "全零行"是一个合法输入（它就是"什么都不知道"）。把它挡在界外会让装载后的
        // `Evaluate` 拒掉一条本来就该能估值的行，也会让 `Zero` 黄金向量自相矛盾。
        lower = MathF.Min(lower, 0f);
        upper = MathF.Max(upper, 0f);

        return (lower, upper);
    }

    // 初始化：Xavier 风格的均匀分布，尺度按扇入定。用自带 PRNG 而不是 `System.Random`
    // ——后者的算法没有跨版本稳定性承诺，而"同一 seed 得到同一权重"是验收判据。
    private static float[] InitializeWeights(DeterministicRandom rng)
    {
        var weights = new float[PlanMlp.WeightCountFor(HiddenCount)];
        var hiddenScale = MathF.Sqrt(6f / (PlanMlp.InputCount + HiddenCount));
        var outputScale = MathF.Sqrt(6f / (HiddenCount + 1));

        var hiddenWeights = HiddenCount * PlanMlp.InputCount;
        for (var index = 0; index < hiddenWeights; index++)
            weights[index] = (rng.NextFloat() * 2f - 1f) * hiddenScale;

        var biasStart = hiddenWeights;
        for (var index = 0; index < HiddenCount; index++)
            weights[biasStart + index] = 0f;

        var outputStart = biasStart + HiddenCount;
        for (var index = 0; index < HiddenCount; index++)
            weights[outputStart + index] = (rng.NextFloat() * 2f - 1f) * outputScale;

        weights[^1] = 0f;
        return weights;
    }

    // 取某个集合里的下标，保持原始顺序（顺序影响打乱，打乱影响结果，所以要确定）。
    private static int[] IndicesOf(PlanDatasetSplit.Bucket[] buckets, PlanDatasetSplit.Bucket bucket)
    {
        var count = 0;
        for (var index = 0; index < buckets.Length; index++)
        {
            if (buckets[index] == bucket)
                count++;
        }

        var indices = new int[count];
        var cursor = 0;
        for (var index = 0; index < buckets.Length; index++)
        {
            if (buckets[index] == bucket)
                indices[cursor++] = index;
        }

        return indices;
    }

    /// <summary>
    /// Adam + MSE 的训练循环。**单独一个类**只为把"每轮做什么"从训练器入口里分出来，
    /// 它不持有任何对外状态。
    /// </summary>
    private sealed class TrainingLoop
    {
        private readonly float[][] _features;
        private readonly float[] _targets;
        private readonly int[] _train;
        private readonly int[] _validation;
        private readonly float _lower;
        private readonly float _upper;

        internal TrainingLoop(
            float[][] features,
            float[] targets,
            int[] train,
            int[] validation,
            float lower,
            float upper)
        {
            _features = features;
            _targets = targets;
            _train = train;
            _validation = validation;
            _lower = lower;
            _upper = upper;
            EpochsRun = 0;
            BestEpoch = -1;
            BestTrainLoss = float.NaN;
            BestValidationLoss = float.NaN;
        }

        internal int EpochsRun { get; private set; }

        internal int BestEpoch { get; private set; }

        internal float BestTrainLoss { get; private set; }

        internal float BestValidationLoss { get; private set; }

        internal float[] Run(float[] initialWeights, DeterministicRandom rng)
        {
            var weights = (float[])initialWeights.Clone();
            var best = (float[])initialWeights.Clone();

            // Adam 的两个矩，与权重同形。
            var firstMoment = new float[weights.Length];
            var secondMoment = new float[weights.Length];
            var gradient = new float[weights.Length];
            var scratchHidden = new float[HiddenCount];
            var outputGradient = new float[HiddenCount];

            var step = 0;
            var sinceImprovement = 0;
            BestValidationLoss = float.PositiveInfinity;

            for (var epoch = 0; epoch < MaxEpochs; epoch++)
            {
                EpochsRun = epoch + 1;

                var order = Shuffled(_train, rng);
                var trainLoss = 0f;

                for (var offset = 0; offset < order.Length; offset += BatchSize)
                {
                    var size = Math.Min(BatchSize, order.Length - offset);
                    Array.Clear(gradient);

                    var batchLoss = 0f;
                    for (var index = 0; index < size; index++)
                    {
                        var sample = order[offset + index];
                        batchLoss += AccumulateGradient(
                            weights, _features[sample], TargetOf(sample),
                            gradient, scratchHidden, outputGradient);
                    }

                    trainLoss += batchLoss;

                    // **先平均再裁剪**：顺序反过来会让裁剪在"整批之和"上做，于是
                    // 范数几乎恒大于上限、每一批都被缩到 1，再除以 batch 大小后又小了一个
                    // 数量级——有效步长被压掉两个数量级，表面上就是"训练不收敛"。
                    for (var index = 0; index < gradient.Length; index++)
                        gradient[index] /= size;

                    // **梯度范数裁剪**：按全局 L2 范数缩，不是逐元素夹。
                    var norm = 0f;
                    for (var index = 0; index < gradient.Length; index++)
                        norm += gradient[index] * gradient[index];
                    norm = MathF.Sqrt(norm);
                    if (norm > GradientClip && norm > 0f)
                    {
                        var shrink = GradientClip / norm;
                        for (var index = 0; index < gradient.Length; index++)
                            gradient[index] *= shrink;
                    }

                    step++;
                    Adam(weights, gradient, firstMoment, secondMoment, step);
                }

                trainLoss /= order.Length;

                var validationLoss = EvaluationLoss(weights, _validation, scratchHidden);

                // **早停只看验证集**，且只在验证集非空时有意义。
                // 验证集为空（划分把它全给了训练）时退化成"按训练损失取最好的一轮"，
                // 并在报告里如实写明验证样本数是 0。
                var metric = float.IsNaN(validationLoss) ? trainLoss : validationLoss;
                if (metric < BestValidationLoss)
                {
                    BestValidationLoss = metric;
                    BestTrainLoss = trainLoss;
                    BestEpoch = epoch + 1;
                    Array.Copy(weights, best, weights.Length);
                    sinceImprovement = 0;
                }
                else
                {
                    sinceImprovement++;
                    if (Patience > 0 && sinceImprovement >= Patience)
                        break;
                }
            }

            return best;
        }

        // 累积一个样本的梯度，返回它的平方误差（供损失读数）。
        private float AccumulateGradient(
            float[] weights,
            float[] features,
            float target,
            float[] gradient,
            float[] hidden,
            float[] outputGradient)
        {
            var hiddenWeights = HiddenCount * PlanMlp.InputCount;
            var biasStart = hiddenWeights;
            var outputStart = biasStart + HiddenCount;

            for (var unit = 0; unit < HiddenCount; unit++)
            {
                var sum = weights[biasStart + unit];
                var row = unit * PlanMlp.InputCount;
                for (var input = 0; input < PlanMlp.InputCount; input++)
                    sum += weights[row + input] * features[input];
                hidden[unit] = PlanActivations.Apply(PlanActivation.Relu, sum);
            }

            var output = weights[^1];
            for (var unit = 0; unit < HiddenCount; unit++)
                output += weights[outputStart + unit] * hidden[unit];

            var error = output - target;
            var loss = error * error;

            // MSE 对输出的导数是 2·error。**这里不除 batch 大小**：整批的平均化在
            // 累积结束后统一做（除以 size），否则两处各除一次会让有效学习率小两个数量级，
            // 表面上看是"训练不收敛"。
            var dOutput = 2f * error;

            gradient[^1] += dOutput;
            for (var unit = 0; unit < HiddenCount; unit++)
            {
                outputGradient[unit] = dOutput * weights[outputStart + unit];
                gradient[outputStart + unit] += dOutput * hidden[unit];
            }

            for (var unit = 0; unit < HiddenCount; unit++)
            {
                if (hidden[unit] <= 0f)
                    continue;

                var row = unit * PlanMlp.InputCount;
                gradient[biasStart + unit] += outputGradient[unit];
                for (var input = 0; input < PlanMlp.InputCount; input++)
                    gradient[row + input] += outputGradient[unit] * features[input];
            }

            return loss;
        }

        private float EvaluationLoss(float[] weights, int[] indices, float[] hidden)
        {
            if (indices.Length == 0)
                return float.NaN;

            var sum = 0f;
            for (var index = 0; index < indices.Length; index++)
            {
                var sample = indices[index];
                var prediction = Predict(weights, _features[sample], hidden);
                var error = prediction - TargetOf(sample);
                sum += error * error;
            }

            return sum / indices.Length;
        }

        private static float Predict(float[] weights, float[] features, float[] hidden)
        {
            var hiddenWeights = HiddenCount * PlanMlp.InputCount;
            var biasStart = hiddenWeights;
            var outputStart = biasStart + HiddenCount;

            for (var unit = 0; unit < HiddenCount; unit++)
            {
                var sum = weights[biasStart + unit];
                var row = unit * PlanMlp.InputCount;
                for (var input = 0; input < PlanMlp.InputCount; input++)
                    sum += weights[row + input] * features[input];
                hidden[unit] = PlanActivations.Apply(PlanActivation.Relu, sum);
            }

            var output = weights[^1];
            for (var unit = 0; unit < HiddenCount; unit++)
                output += weights[outputStart + unit] * hidden[unit];
            return output;
        }

        private float TargetOf(int sample) => _targets[sample];

        // Adam 一步。偏差校正用它自己那套，别用手写的近似。
        private static void Adam(
            float[] weights,
            float[] gradient,
            float[] firstMoment,
            float[] secondMoment,
            int step)
        {
            var biasOne = 1f - MathF.Pow(BetaOne, step);
            var biasTwo = 1f - MathF.Pow(BetaTwo, step);

            for (var index = 0; index < weights.Length; index++)
            {
                firstMoment[index] = BetaOne * firstMoment[index] + (1f - BetaOne) * gradient[index];
                secondMoment[index] = BetaTwo * secondMoment[index] + (1f - BetaTwo) * gradient[index] * gradient[index];

                var correctedOne = firstMoment[index] / biasOne;
                var correctedTwo = secondMoment[index] / biasTwo;
                weights[index] -= LearningRate * correctedOne / (MathF.Sqrt(correctedTwo) + AdamEpsilon);
            }
        }

        // Fisher-Yates，用同一个种子流，于是"同一批数据 + 同一个 seed"逐位可复现。
        private static int[] Shuffled(int[] source, DeterministicRandom rng)
        {
            var copy = (int[])source.Clone();
            for (var index = copy.Length - 1; index > 0; index--)
            {
                var swap = rng.NextInt(index + 1);
                (copy[index], copy[swap]) = (copy[swap], copy[index]);
            }

            return copy;
        }
    }
}

/// <summary>
/// 一条训练样本：**已经是原始（未归一化）特征**的 68 维行、目标值、以及 episode 身份。
///
/// <para>
/// 为什么特征存成 <c>float[]</c> 而不是 <c>ReadOnlySpan</c>：样本要进
/// <see cref="ReadOnlySpan{T}"/> 参数并被按 episode 分组，跨帧持有的切片没法保证寿命。
/// </para>
/// <para>
/// 它刻意是**命名空间级**的公开类型而不是嵌套类型：训练器是一个 static 类，
/// 把样本类型塞进去会让下游每处都得写 <c>PlanMlpTrainer.PlanTrainingExample</c>，
/// 而它是一个独立的值载体，不是训练器的内部细节。
/// </para>
/// </summary>
/// <param name="Features">原始特征行（宽 = <see cref="PlanFeatures.Count"/>）。</param>
/// <param name="Target">目标值（完整回报；截断样本**不该出现在这里**）。</param>
/// <param name="EpisodeKey">这条样本属于哪条轨迹（划分按它分组）。</param>
public sealed record PlanTrainingExample(float[] Features, float Target, string EpisodeKey);

/// <summary>
/// **训练结果**：模型、归一化、界、以及一组如实区分的读数。
///
/// <para>
/// <see cref="IsCertified"/> 恒为 <c>false</c>，且它是**计算属性**而不是可传字段：
/// 开发训练器没有能力把结果标成已认证。计划 §4.2 要求报告显式标注未认证，
/// 把这句话做成类型上的事实比写在文档里可靠。
/// </para>
/// </summary>
/// <param name="Model">训练出的模型。</param>
/// <param name="Normalization">只拟合训练集的归一统计。</param>
/// <param name="InputLowerBound">原始特征的合法下界（训练集最小值）。</param>
/// <param name="InputUpperBound">原始特征的合法上界（训练集最大值）。</param>
/// <param name="TargetMean">训练集标签均值（把前向结果还原成原始单位用）。</param>
/// <param name="TargetScale">训练集标签标准差（同上）。</param>
/// <param name="BestEpoch">取得最好验证损失的那一轮（从 1 数）。</param>
/// <param name="EpochsRun">实际跑了多少轮（早停可能提前结束）。</param>
/// <param name="TrainLoss">最好那一轮的训练 MSE。</param>
/// <param name="ValidationLoss">最好那一轮的验证 MSE；验证集为空时是训练 MSE。</param>
/// <param name="TrainCount">训练样本数。</param>
/// <param name="ValidationCount">验证样本数（可能为 0）。</param>
/// <param name="SealedCount">封存样本数（开发阶段不参与任何拟合）。</param>
/// <param name="TotalCount">样本总数。</param>
public sealed record PlanTrainingReport(
    PlanMlp Model,
    PlanFeatureNormalization Normalization,
    float InputLowerBound,
    float InputUpperBound,
    float TargetMean,
    float TargetScale,
    int BestEpoch,
    int EpochsRun,
    float TrainLoss,
    float ValidationLoss,
    int TrainCount,
    int ValidationCount,
    int SealedCount,
    int TotalCount)
{
    /// <summary>**恒为 false**：开发阶段的结果不是外部认证过的模型。</summary>
    public bool IsCertified => false;

    /// <summary>一行可读摘要（进报告用）。</summary>
    public string Describe() =>
        $"uncertified hidden={PlanMlpTrainer.HiddenCount} epochs={EpochsRun} best={BestEpoch} "
        + $"train={TrainLoss:G6} validation={ValidationLoss:G6} "
        + $"n={TrainCount}/{ValidationCount}/{SealedCount} of {TotalCount}";

    /// <summary>
    /// 用模型预测一条**原始**特征行（自动做特征归一化，并把标签还原成原始单位）。
    ///
    /// <para>
    /// 生产路径不该用这个，它走 <see cref="LoadedPlanModel.Evaluate"/>；这里只是给
    /// 开发者一个与训练时完全一致的读数口径，避免"训练器算的"与"报告说的"是两条路。
    /// </para>
    /// </summary>
    public float Predict(ReadOnlySpan<float> features)
    {
        if (features.Length != PlanFeatures.Count)
            throw new ArgumentException($"expected {PlanFeatures.Count} features", nameof(features));

        var row = features.ToArray();
        Normalization.Apply(row);

        // 输出层已折过标签尺度，`Forward` 直接是原始单位。
        return Model.Forward(row);
    }
}

/// <summary>
/// **自带的分隔线性随机源**：初始化与打乱都用它。
///
/// <para>
/// 为什么不用 <see cref="Random"/>：它的算法没有跨 .NET 版本的稳定性承诺，而验收 7 要求
/// "固定 seed 得到同一份模型"。这里用 splitmix64 ——它的输出只由种子的算术决定，
/// 于是同一宿主、同一版本、同一份数据必然逐位复现。
/// </para>
/// </summary>
internal sealed class DeterministicRandom
{
    private ulong _state;

    internal DeterministicRandom(ulong seed)
    {
        // 种子 0 会让 splitmix64 退化成常量序列，这里把它推到一个非零起点。
        _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
    }

    // [0, 1) 上的均匀分布，24 位精度（float 的尾数宽度）。
    internal float NextFloat() => (NextULong() >> 40) * (1f / (1 << 24));

    // [0, bound) 上的整数。
    internal int NextInt(int bound)
    {
        if (bound <= 1)
            return 0;
        return (int)(NextULong() % (ulong)bound);
    }

    private ulong NextULong()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
