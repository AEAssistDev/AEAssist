namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **开发用训练器**：把带完整回报标签的样本拟合成一个 <see cref="PlanMlp"/>。
///
/// <para>
/// 配置是**写死的开发起点**，不是调优结果：<c>165 → 64 ReLU → 64 ReLU → 1</c>（输入宽 = <see cref="PlanFeatures.Count"/>）、MSE、Adam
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
    /// <summary>
    /// 隐层宽度（固定配置，不随数据变）。**按计划 §7.2 第 5 条写死 64**，
    /// 两层都用这个宽度；它不是从数据里选的，于是"验证误差比线性好多少"不能靠调宽度解释。
    /// </summary>
    public const int HiddenCount = PlanMlp.HiddenCount;

    /// <summary>Adam 学习率。</summary>
    public const float LearningRate = 1e-3f;

    /// <summary>每批样本数。</summary>
    public const int BatchSize = 128;

    /// <summary>
    /// 最多训练多少轮。
    ///
    /// <para>
    /// **不是调参旋钮，是安全阀**：真正的停止条件是 <see cref="Patience"/>（验证损失连续不降）。
    /// 2026-11-03 实测到它被撞到：加了 DoT 预铺之后训练集难度变大，`bestEpoch` 正好等于
    /// 100（`bestEpoch=100 epochs=100`），也就是**验证损失还在降的时候被这一行截断**，
    /// 于是那一轮训练的读数比上一轮差，看上去像"预铺让模型变差了"。
    /// 抬到 400 让 `Patience` 决定什么时候停——它才是"拟合够了"的判据。
    /// </para>
    /// <para>
    /// 单调性仍然有保证：`Patience = 10` 意味着连续十轮不降就退出，
    /// 所以最坏情况是 400 轮 × 每轮一次全量验证（248 行 × <see cref="PlanFeatures.Count"/> 维，实测每轮约 0.3 秒）。
    /// </para>
    /// </summary>
    public const int MaxEpochs = 400;

    /// <summary>验证损失连续多少轮不降就停。</summary>
    public const int Patience = 10;

    /// <summary>梯度**全局范数**的裁剪上限。</summary>
    public const float GradientClip = 1f;

    /// <summary>
    /// Huber 的 δ，单位是**标准化之后的标签**（训练期目标被除以训练集标准差）。
    ///
    /// <para>
    /// 取 1 的意思是"误差超过一个标准差之后改按线性计"：在这个数据上残差的标准差本身就是
    /// "正常样本的偏差"，比它更大的偏差按定义是少数派。δ 取得更小会让绝大多数样本走线性段，
    /// 那等于悄悄换成了一个绝对误差损失（L1 在原点的导数不连续，Adam 在原点会抖）；
    /// 取得更大则退化回 MSE，白加一个参数。
    /// </para>
    /// </summary>
    public const float HuberDelta = 1f;

    /// <summary>
    /// <see cref="PlanTrainingLoss.HuberRanking"/> 里排序辅助项的权重 λ。
    ///
    /// <para>
    /// 两项各自除以自己的贡献数（样本数 / 对数）后再相加，所以 λ 是"一个对数 vs 一个样本"
    /// 的兑换比，不是"总量比"。取 0.5 是因为排序项在这条路线上是**辅助**：残差标签的数值口径
    /// 由 Huber 项守住，排序项只负责同一父状态下的相对顺序——它判错时的代价由搜索的备选兜底，
    /// 而数值口径判错时模型会整体偏移。λ &gt; 1 会让验证损失被对数主导，早停也就跟着只看排序。
    /// </para>
    /// </summary>
    public const float HuberRankingWeight = 0.5f;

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
    /// <param name="loss">
    /// 用哪一种损失拟合。**默认 MSE 是基线**；<see cref="PlanTrainingLoss.PairwiseLogistic"/>
    /// 是计划 §7b.2 第 5 条要求的第二臂。两条臂的 `TrainLoss`/`ValidationLoss` 单位不同，
    /// 只能通过 <see cref="PlanRankingEvaluator"/> 在同一个验证集上比。
    /// </param>
    /// <exception cref="ArgumentException">样本为空、宽不符、或标签不是有限值。</exception>
    public static PlanTrainingReport Train(
        ReadOnlySpan<PlanTrainingExample> examples,
        int validationPercent = 30,
        int sealedPercent = 30,
        PlanTrainingLoss loss = PlanTrainingLoss.MeanSquaredError)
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

        // **组键**：同一个 episode 里的样本是兄弟候选（同一次游走散出、共享父路径），
        // `PairwiseWithinGroup` 臂只在组内配对。这里把字符串键折成稠密下标，
        // 因为训练循环每批都要查它，而字符串比较会在 `O(size²)` 的内层里做。
        var groupIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var groups = new int[examples.Length];
        for (var index = 0; index < examples.Length; index++)
        {
            var key = examples[index].EpisodeKey!;
            if (!groupIds.TryGetValue(key, out var id))
            {
                id = groupIds.Count;
                groupIds.Add(key, id);
            }

            groups[index] = id;
        }

        var epoch = new TrainingLoop(features, targets, groups, train, validation, lower, upper, loss);

        var best = epoch.Run(weights, rng);

        // **把标签尺度折进输出层**，而不是留在外面。
        //
        // 训练时目标被标准化成 `(y - mean) / scale`，于是网络的输出也是标准化的；
        // 若把还原放在模型之外，装载器（它只知道"归一化特征 → 前向 → 原始单位"这一条路）
        // 会按未还原的读数对账黄金向量，于是每一条都差一个 `scale` —— 那不是模型坏了，
        // 是"还原"这件事被放错了地方。折进权重之后，`PlanMlp.Forward` 直接给出原始单位，
        // 与 `LoadedPlanModel.Evaluate` 的口径一致。
        FoldTargetScale(best, targetMean, targetScale);

        var model = new PlanMlp(best);

        // **回归口径的两臂需要还原量纲**。训练期间目标被标准化成 `(y - mean) / scale`，
        // 于是 MSE 是"标准化单位²"、Huber 是"标准化单位的混合幂"，两者都乘 `scale²`
        // 才回到原始单位（Huber 的还原是近似的：超过 δ 的那一段本该乘 `scale`，这里统一乘
        // `scale²` 让它与 MSE 臂共用同一个读数刻度，见 `PlanTrainingLoss.Huber`）。
        // 成对 logistic 损失是**无量纲的 nats**（它只吃差值的符号与大小），乘 `scale²`
        // 会把一个概率量印成"误差 26000"，看上去像 MSE 的二臂比较，实际是两套单位相乘。
        var measureScale = loss is PlanTrainingLoss.MeanSquaredError or PlanTrainingLoss.Huber or PlanTrainingLoss.HuberRanking
            ? targetScale * targetScale
            : 1f;

        return new PlanTrainingReport(
            model,
            normalization,
            lower,
            upper,
            targetMean,
            targetScale,
            BestEpoch: epoch.BestEpoch,
            EpochsRun: epoch.EpochsRun,
            TrainLoss: epoch.BestTrainLoss * measureScale,
            ValidationLoss: epoch.BestValidationLoss * measureScale,
            TrainCount: train.Length,
            ValidationCount: validation.Length,
            SealedCount: sealedCount,
            TotalCount: examples.Length,
            Loss: loss);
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
    /// <param name="certification">
    /// 产物被允许用在哪里。**默认 <see cref="PlanModelCertification.Development"/>，而且这条默认值
    /// 不该被 `train-model` 改掉**：训练只产出开发证据，认证是另一条命令对"训练 + 端到端读数"的复核
    /// （计划 §7b.1 的 dev/cert 两层）。这个参数存在是为了让 `PlanModelPromotion` 与测试能造出认证产物，
    /// 不是为了给训练入口一个"顺手也认证一下"的开关——那会把两道门合成一道。
    /// </param>
    /// <param name="labelUnit">
    /// 产物输出代表什么，**进哈希**。默认 <c>"return-to-go"</c>（回归整份回报）；
    /// P3 的残差臂传 <see cref="PlanResidualLabel.LabelUnit"/>，装载方据此把输出与闭式相加。
    /// 两个口径的权重**不可互换**：把残差当回报用会低估几千，把回报当残差用会高估几千，
    /// 而两者都不会在装载期报错——所以单位必须是产物的一部分，而不是调用方的口头约定。
    /// </param>
    public static PlanModelBundle ToBundle(
        PlanTrainingReport report,
        string factsHash,
        string mechanicsHash,
        string source = "dev-uncertified",
        PlanModelCertification certification = PlanModelCertification.Development,
        string labelUnit = "return-to-go")
    {
        ArgumentNullException.ThrowIfNull(report);

        if (string.IsNullOrWhiteSpace(labelUnit))
            throw new ArgumentException("label unit must be declared; it is what tells a loader how to read the output", nameof(labelUnit));

        var golden = BuildGoldenVectors(report);
        return new PlanModelBundle(
            PlanModelBundle.CurrentVersion,
            createdUtc: null,
            source: source,
            dirtySnapshot: true,
            hiddenCount: PlanMlpTrainer.HiddenCount,
            activation: PlanMlp.TopologyActivation,
            weights: report.Model.ToWeights(),
            normalization: report.Normalization,
            inputLowerBound: report.InputLowerBound,
            inputUpperBound: report.InputUpperBound,
            labelUnit,
            computeBudgetMicroseconds: 0,
            nodeBudget: 0,
            factsHash,
            mechanicsHash,
            PlanModelBundle.DefaultGoldenTolerance,
            golden,
            certification);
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
        // 输出层在**末尾**：`… 64×64 + 64 + 64 + 1`，所以它紧邻最后那个偏置。
        var outputStart = weights.Length - HiddenCount - 1;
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
        var weights = new float[PlanMlp.WeightCount];
        // 两层各自按自己的扇入定尺度：第一层扇入是输入宽，第二层扇入是隐层宽。
        var firstScale = MathF.Sqrt(6f / (PlanMlp.InputCount + HiddenCount));
        var secondScale = MathF.Sqrt(6f / (HiddenCount + HiddenCount));
        var outputScale = MathF.Sqrt(6f / (HiddenCount + 1));

        var c1 = 0;
        Fill(ref c1, HiddenCount * PlanMlp.InputCount, firstScale, rng, weights);
        Fill(ref c1, HiddenCount, 0f, rng, weights, zero: true);
        Fill(ref c1, HiddenCount * HiddenCount, secondScale, rng, weights);
        Fill(ref c1, HiddenCount, 0f, rng, weights, zero: true);
        Fill(ref c1, HiddenCount, outputScale, rng, weights);
        weights[c1] = 0f;
        return weights;

        // 一段连续权重的填充。零填充用于偏置：**偏置从 0 起步**，因为 Xavier 只约束权重。
        static void Fill(ref int cursor, int count, float scale, DeterministicRandom rng, float[] destination, bool zero = false)
        {
            for (var index = 0; index < count; index++)
                destination[cursor + index] = zero ? 0f : (rng.NextFloat() * 2f - 1f) * scale;
            cursor += count;
        }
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
    /// Adam + 可选损失（MSE 或成对 logistic）的训练循环。**单独一个类**只为把
    /// "每轮做什么"从训练器入口里分出来，它不持有任何对外状态。
    ///
    /// <para>
    /// 两种损失的**前向完全相同**，差别只在梯度与损失标量（见 <c>AccumulateMeanSquared</c>
    /// 与 <c>AccumulatePairwise</c>）。于是"排序臂比回归臂好多少"不会被前向实现的差异污染。
    /// </para>
    /// </summary>
    private sealed class TrainingLoop
    {
        private readonly float[][] _features;
        private readonly float[] _targets;
        private readonly int[] _groups;
        private readonly int[] _train;
        private readonly int[] _validation;
        private readonly float _lower;
        private readonly float _upper;
        private readonly PlanTrainingLoss _loss;

        // 成对臂的每批激活缓存与反传暂存。按 `BatchSize` 一次开好：
        // 每对都重算前向会让这一步贵三倍以上，而它已经是 `O(size²)`。
        private readonly float[] _batchOutput = new float[BatchSize];
        private readonly float[] _batchHidden = new float[BatchSize * HiddenCount];
        private readonly float[] _batchHiddenTwo = new float[BatchSize * HiddenCount];
        private readonly float[] _scratchHidden = new float[HiddenCount];
        private readonly float[] _scratchHiddenTwo = new float[HiddenCount];

        internal TrainingLoop(
            float[][] features,
            float[] targets,
            int[] groups,
            int[] train,
            int[] validation,
            float lower,
            float upper,
            PlanTrainingLoss loss)
        {
            _features = features;
            _targets = targets;
            _groups = groups;
            _train = train;
            _validation = validation;
            _lower = lower;
            _upper = upper;
            _loss = loss;
            EpochsRun = 0;
            BestEpoch = -1;
            BestTrainLoss = float.NaN;
            BestValidationLoss = float.NaN;
        }

        internal int EpochsRun { get; private set; }

        internal int BestEpoch { get; private set; }

        internal float BestTrainLoss { get; private set; }

        internal float BestValidationLoss { get; private set; }

        // **哪些臂只在组内配对**：组内成对臂自己，加上 HuberRanking 的辅助项。
        // 写在一处而不是每处各写一遍"== PairwiseWithinGroup"：漏改一处会让混合臂的
        // 排序项悄悄变成全局对，而那正是这条路线已经量过的反序（见 `PlanTrainingLoss`）。
        private bool WithinGroupPairs => _loss is PlanTrainingLoss.PairwiseWithinGroup or PlanTrainingLoss.HuberRanking;

        internal float[] Run(float[] initialWeights, DeterministicRandom rng)
        {
            var weights = (float[])initialWeights.Clone();
            var best = (float[])initialWeights.Clone();

            // Adam 的两个矩，与权重同形。
            var firstMoment = new float[weights.Length];
            var secondMoment = new float[weights.Length];
            var gradient = new float[weights.Length];

            // 混合臂的第二条梯度：排序项单独累积，然后按 λ 加到 `gradient` 上。
            // 其它臂不分配（`null`），于是"多出来的一条缓冲"只在真的用它的那一臂存在。
            var pairGradient = _loss == PlanTrainingLoss.HuberRanking ? new float[weights.Length] : null;
            var scratchHidden = new float[HiddenCount];
            var scratchHiddenTwo = new float[HiddenCount];
            var secondGradient = new float[HiddenCount];
            var outputGradient = new float[HiddenCount];

            var step = 0;
            var sinceImprovement = 0;
            BestValidationLoss = float.PositiveInfinity;

            for (var epoch = 0; epoch < MaxEpochs; epoch++)
            {
                EpochsRun = epoch + 1;

                var order = Shuffled(_train, rng);
                var trainLoss = 0f;
                var trainContributions = 0;

                for (var offset = 0; offset < order.Length; offset += BatchSize)
                {
                    var size = Math.Min(BatchSize, order.Length - offset);
                    Array.Clear(gradient);

                    float batchLoss;
                    var squaredCount = 1;

                    // **已经按各项自己的贡献数归一过**。
                    //
                    // 只有混合臂（HuberRanking）走这一支：它要把"回归项/样本数"与
                    // "λ·排序项/对数"加起来，两项分母不同，所以不能在累积完只除一次
                    // ——那样除的是谁的分母都说不清。这面旗子让下面那段统一的除法跳过它。
                    var normalized = false;

                    if (_loss == PlanTrainingLoss.HuberRanking)
                    {
                        // 两条梯度分开累积、各自归一、再按 λ 相加：共用一份缓冲会让
                        // "先累积回归再累积排序"变成"排序项按回归项的分母缩放"。
                        var regressionLoss = AccumulateRegression(
                            weights, order, offset, size, gradient,
                            scratchHidden, scratchHiddenTwo, secondGradient, outputGradient,
                            huber: true, out var regressionCount);
                        var pairLoss = AccumulatePairwise(
                            weights, order, offset, size, pairGradient!,
                            scratchHidden, scratchHiddenTwo, secondGradient, outputGradient,
                            out var pairCount);

                        var regressionScale = regressionCount > 0 ? 1f / regressionCount : 0f;
                        var pairScale = pairCount > 0 ? HuberRankingWeight / pairCount : 0f;
                        for (var index = 0; index < gradient.Length; index++)
                        {
                            gradient[index] = (gradient[index] * regressionScale)
                                + (pairGradient![index] * pairScale);
                        }

                        batchLoss = (regressionCount > 0 ? regressionLoss * regressionScale : 0f)
                            + (pairCount > 0 ? pairLoss * pairScale : 0f);
                        normalized = true;
                    }
                    else if (_loss is PlanTrainingLoss.MeanSquaredError or PlanTrainingLoss.Huber)
                    {
                        batchLoss = AccumulateRegression(
                            weights, order, offset, size, gradient,
                            scratchHidden, scratchHiddenTwo, secondGradient, outputGradient,
                            huber: _loss == PlanTrainingLoss.Huber, out squaredCount);
                    }
                    else
                    {
                        batchLoss = AccumulatePairwise(
                            weights, order, offset, size, gradient,
                            scratchHidden, scratchHiddenTwo, secondGradient, outputGradient,
                            out squaredCount);
                    }

                    trainLoss += batchLoss;
                    trainContributions += normalized ? 1 : squaredCount;

                    // **先平均再裁剪**：顺序反过来会让裁剪在"整批之和"上做，于是
                    // 范数几乎恒大于上限、每一批都被缩到 1，再除以 batch 大小后又小了一个
                    // 数量级——有效步长被压掉两个数量级，表面上就是"训练不收敛"。
                    //
                    // 分母是**实际贡献数**：MSE 臂是样本数，成对臂是配对数。两臂的梯度
                    // 之和本来就在不同量级上（一对要改两个输出），各用各的分母才是同一个
                    // "每单位贡献的梯度"口径。
                    if (!normalized && squaredCount > 0)
                    {
                        for (var index = 0; index < gradient.Length; index++)
                            gradient[index] /= squaredCount;
                    }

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

                trainLoss = trainContributions == 0 ? float.NaN : trainLoss / trainContributions;

                var validationLoss = EvaluationLoss(weights, _validation, scratchHidden, scratchHiddenTwo);

                // **早停只看验证集**，且只在验证集非空时有意义。
                // 验证集为空（划分把它全给了训练）时退化成"按训练损失取最好的一轮"，
                // 并在报告里如实写明验证样本数是 0。
                var metric = float.IsNaN(validationLoss) ? trainLoss : validationLoss;
                if (metric < BestValidationLoss)
                {
                    BestValidationLoss = metric;

                    // **训练损失要在同一组权重上量**：上面那个 `trainLoss` 是该轮各批次
                    // *更新之前* 的权重的平均，而 `validationLoss` 是本轮结束后的权重。
                    // 两个数差着一整轮的更新量时，报告会读成"训练集拟合得比验证集差"
                    // （实测两层 64 时是 0.409 对 0.0287，14 倍），于是任何以训练损失为
                    // 分母的判据都在度量一个不存在的现象。单隐层收敛慢，这个差小到没人注意。
                    BestTrainLoss = EvaluationLoss(weights, _train, scratchHidden, scratchHiddenTwo);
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

        // **回归臂**：MSE 与 Huber 共用这一支。两者的前向完全相同，只有"误差怎么变成梯度的
        // 系数"与"损失标量怎么算"不同：MSE 是 e²、导数 2e；Huber 在 |e| ≤ δ 时也是 e²/2、导数 e，
        // 超过 δ 时是 δ(|e| − δ/2)、导数 δ·sign(e)。
        //
        // 两段在 |e| = δ 处值与导数都连续，所以"越过 δ 之后梯度突然变小"不是断点，是设计：
        // 这正是离群样本不该继续主导方向的意思。δ 用的是**标准化单位**
        // （见 `PlanMlpTrainer.HuberDelta`），所以它相对标签尺度自动缩放。
        private float AccumulateRegression(
            float[] weights,
            int[] order,
            int offset,
            int size,
            float[] gradient,
            float[] hidden,
            float[] hiddenTwo,
            float[] secondGradient,
            float[] outputGradient,
            bool huber,
            out int contributions)
        {
            var loss = 0f;
            for (var index = 0; index < size; index++)
            {
                var sample = order[offset + index];
                var features = _features[sample];

                Forward(weights, features, hidden, hiddenTwo);
                var output = OutputOf(weights, hiddenTwo);
                var error = output - TargetOf(sample);

                float slope;
                if (!huber)
                {
                    loss += error * error;

                    // MSE 对输出的导数是 2·error。**这里不除 batch 大小**：整批的平均化在
                    // 累积结束后统一做（除以 size），否则两处各除一次会让有效学习率小两个数量级，
                    // 表面上看是"训练不收敛"。
                    slope = 2f * error;
                }
                else
                {
                    var magnitude = MathF.Abs(error);
                    if (magnitude <= HuberDelta)
                    {
                        loss += 0.5f * error * error;
                        slope = error;
                    }
                    else
                    {
                        loss += HuberDelta * (magnitude - (0.5f * HuberDelta));
                        slope = error > 0f ? HuberDelta : -HuberDelta;
                    }
                }

                Backpropagate(weights, features, slope, hidden, hiddenTwo, gradient, secondGradient, outputGradient);
            }

            contributions = size;
            return loss;
        }

        // **成对排序臂**：把同一批里的两两组合按"谁的标签更大"做 logistic 排序损失。
        //
        // 为什么这是搜索消费者要的量：前沿上只需要知道 A 比 B 好。回归臂会为了
        // "两个候选都偏 200" 去改权重，而那对排序毫无影响；这一支只看差值的符号。
        //
        // 前向一次算完整批（存下两层的激活），再在所有对上累积梯度——每对都重算前向
        // 会让这一步贵三倍以上，而它已经是 <c>O(size²)</c>。
        private float AccumulatePairwise(
            float[] weights,
            int[] order,
            int offset,
            int size,
            float[] gradient,
            float[] hidden,
            float[] hiddenTwo,
            float[] secondGradient,
            float[] outputGradient,
            out int contributions)
        {
            // 每样本的激活与输出。数组在 `Run` 里按 `BatchSize` 开好，这里只按下标切片。
            for (var index = 0; index < size; index++)
            {
                var sample = order[offset + index];
                Forward(weights, _features[sample], hidden, hiddenTwo);
                _batchOutput[index] = OutputOf(weights, hiddenTwo);
                Array.Copy(hidden, 0, _batchHidden, index * HiddenCount, HiddenCount);
                Array.Copy(hiddenTwo, 0, _batchHiddenTwo, index * HiddenCount, HiddenCount);
            }

            var loss = 0f;
            var pairs = 0;
            var withinGroup = WithinGroupPairs;
            for (var first = 0; first < size; first++)
            {
                for (var second = first + 1; second < size; second++)
                {
                    // **组内臂只认同一条轨迹里的对**。批次是随机打散的，一条轨迹的
                    // 兄弟候选只占其中一小部分，所以这一支每批能用的对照数远少于全局臂
                    // ——它不是"更省的全局臂"，是一个**不同的量**（见
                    // `PlanTrainingLoss.PairwiseWithinGroup` 的实测反序）。
                    var firstSample = order[offset + first];
                    var secondSample = order[offset + second];
                    if (withinGroup && _groups[firstSample] != _groups[secondSample])
                        continue;

                    var gap = TargetOf(firstSample) - TargetOf(secondSample);
                    if (gap == 0f)
                        continue;

                    // `margin > 0` 表示这一对已经排对。log(1+exp(-margin)) 在 margin
                    // 很负时会溢出成 `Infinity`，所以按符号分两支写稳定的等价形式。
                    var margin = gap * (_batchOutput[first] - _batchOutput[second]);
                    loss += margin > 0f
                        ? MathF.Log(1f + MathF.Exp(-margin))
                        : -margin + MathF.Log(1f + MathF.Exp(margin));

                    // dL/dmargin = -sigmoid(-margin)；再对两个输出各求一次链式。
                    var slope = Sigmoid(-margin) * gap;
                    AccumulatePairOutputGradient(weights, firstSample, -slope, first, gradient, secondGradient, outputGradient);
                    AccumulatePairOutputGradient(weights, secondSample, slope, second, gradient, secondGradient, outputGradient);
                    pairs++;
                }
            }

            contributions = pairs;
            return loss;
        }

        // 把"对某个样本输出的偏导"经该样本存下的激活反传进梯度。
        private void AccumulatePairOutputGradient(
            float[] weights,
            int sample,
            float dOutput,
            int slot,
            float[] gradient,
            float[] secondGradient,
            float[] outputGradient)
        {
            if (dOutput == 0f)
                return;

            Array.Copy(_batchHidden, slot * HiddenCount, _scratchHidden, 0, HiddenCount);
            Array.Copy(_batchHiddenTwo, slot * HiddenCount, _scratchHiddenTwo, 0, HiddenCount);
            Backpropagate(weights, _features[sample], dOutput, _scratchHidden, _scratchHiddenTwo, gradient, secondGradient, outputGradient);
        }

        // 输出层的值（**不含** relu，输出层是线性的）。
        private static float OutputOf(float[] weights, float[] hiddenTwo)
        {
            var output = weights[^1];
            var outputStart = OutputStart;
            for (var unit = 0; unit < HiddenCount; unit++)
                output += weights[outputStart + unit] * hiddenTwo[unit];
            return output;
        }

        private static float Sigmoid(float value) => 1f / (1f + MathF.Exp(-value));

        // 从"对输出的偏导"往回累积到所有两层参数。前向的激活由调用方给（它可能来自
        // 刚才那次前向，也可能来自成对臂存下的那一份）。
        private void Backpropagate(
            float[] weights,
            float[] features,
            float dOutput,
            float[] hidden,
            float[] hiddenTwo,
            float[] gradient,
            float[] secondGradient,
            float[] outputGradient)
        {
            var firstBias = FirstBiasStart;
            var secondWeights = SecondWeightStart;
            var secondBias = SecondBiasStart;
            var outputStart = OutputStart;

            gradient[^1] += dOutput;
            for (var unit = 0; unit < HiddenCount; unit++)
            {
                gradient[outputStart + unit] += dOutput * hiddenTwo[unit];
                // 第二隐层的 dL/dz = dOutput · w₃ · 1[z>0]（relu 的导数）。
                secondGradient[unit] = hiddenTwo[unit] > 0f ? dOutput * weights[outputStart + unit] : 0f;
            }

            // 第二层的权重与偏置。
            for (var unit = 0; unit < HiddenCount; unit++)
            {
                var dUnit = secondGradient[unit];
                if (dUnit == 0f)
                    continue;

                gradient[secondBias + unit] += dUnit;
                var row = secondWeights + (unit * HiddenCount);
                for (var input = 0; input < HiddenCount; input++)
                    gradient[row + input] += dUnit * hidden[input];
            }

            // 往下传到第一层：dL/dz₁ = Σ_unit dL/dz₂ · w₂ · 1[z₁>0]。
            for (var unit = 0; unit < HiddenCount; unit++)
            {
                var sum = 0f;
                for (var next = 0; next < HiddenCount; next++)
                {
                    var dNext = secondGradient[next];
                    if (dNext == 0f)
                        continue;
                    sum += dNext * weights[secondWeights + (next * HiddenCount) + unit];
                }
                outputGradient[unit] = hidden[unit] > 0f ? sum : 0f;
            }

            for (var unit = 0; unit < HiddenCount; unit++)
            {
                var dUnit = outputGradient[unit];
                if (dUnit == 0f)
                    continue;

                var row = unit * PlanMlp.InputCount;
                gradient[firstBias + unit] += dUnit;
                for (var input = 0; input < PlanMlp.InputCount; input++)
                    gradient[row + input] += dUnit * features[input];
            }
        }

        private float EvaluationLoss(float[] weights, int[] indices, float[] hidden, float[] hiddenTwo)
        {
            if (indices.Length == 0)
                return float.NaN;

            // **混合臂的验证损失只看回归那一段。** 早停问的是"数值口径还准不准"；
            // 排序项是辅助，它的可读口径是 `PlanRankingEvaluator` 的一致率（报告里另算），
            // 把两项按 λ 加起来当验证损失会让"验证损失"变成两套单位的混合物——
            // 那正是 `PlanTrainingLoss` 的 doc 反复警告的那种比较。
            if (_loss is PlanTrainingLoss.MeanSquaredError or PlanTrainingLoss.Huber or PlanTrainingLoss.HuberRanking)
            {
                var squared = _loss == PlanTrainingLoss.MeanSquaredError;
                var sum = 0f;
                for (var index = 0; index < indices.Length; index++)
                {
                    var sample = indices[index];
                    var prediction = Predict(weights, _features[sample], hidden, hiddenTwo);
                    var error = prediction - TargetOf(sample);
                    if (squared)
                    {
                        sum += error * error;
                    }
                    else
                    {
                        var magnitude = MathF.Abs(error);
                        sum += magnitude <= HuberDelta
                            ? 0.5f * error * error
                            : HuberDelta * (magnitude - (0.5f * HuberDelta));
                    }
                }

                return sum / indices.Length;
            }

            // 排序臂的验证损失：这个集合里所有有序对的平均 logistic 损失。
            // 它与 MSE 不同量纲，**不能与 MSE 臂的数比较**——可比的量是
            // `PlanRankingEvaluator` 在同一个集合上算出的排序一致率。
            // 组内臂的分母是组内对，所以它与全局臂的损失也不可互比（分母不同）。
            var predictions = new float[indices.Length];
            for (var index = 0; index < indices.Length; index++)
                predictions[index] = Predict(weights, _features[indices[index]], hidden, hiddenTwo);

            var total = 0f;
            var pairs = 0;
            var withinGroup = WithinGroupPairs;
            for (var first = 0; first < indices.Length; first++)
            {
                for (var second = first + 1; second < indices.Length; second++)
                {
                    if (withinGroup && _groups[indices[first]] != _groups[indices[second]])
                        continue;

                    var gap = TargetOf(indices[first]) - TargetOf(indices[second]);
                    if (gap == 0f)
                        continue;

                    var margin = gap * (predictions[first] - predictions[second]);
                    total += margin > 0f
                        ? MathF.Log(1f + MathF.Exp(-margin))
                        : -margin + MathF.Log(1f + MathF.Exp(margin));
                    pairs++;
                }
            }

            return pairs == 0 ? float.NaN : total / pairs;
        }

        private static float Predict(float[] weights, float[] features, float[] hidden, float[] hiddenTwo)
        {
            Forward(weights, features, hidden, hiddenTwo);
            var output = weights[^1];
            var outputStart = OutputStart;
            for (var unit = 0; unit < HiddenCount; unit++)
                output += weights[outputStart + unit] * hiddenTwo[unit];
            return output;
        }

        // 两层的规范布局偏移。**一处定义**，前向、反向、初始化都从这里取，
        // 否则三个地方各写一遍就是三套可能对不上的口径。
        private static int FirstBiasStart => HiddenCount * PlanMlp.InputCount;

        private static int SecondWeightStart => FirstBiasStart + HiddenCount;

        private static int SecondBiasStart => SecondWeightStart + (HiddenCount * HiddenCount);

        private static int OutputStart => SecondBiasStart + HiddenCount;

        // 两层前向，结果分别写进 hidden / hiddenTwo（调用方持有，避免每样本分配）。
        private static void Forward(float[] weights, float[] features, float[] hidden, float[] hiddenTwo)
        {
            var firstBias = FirstBiasStart;
            for (var unit = 0; unit < HiddenCount; unit++)
            {
                var sum = weights[firstBias + unit];
                var row = unit * PlanMlp.InputCount;
                for (var input = 0; input < PlanMlp.InputCount; input++)
                    sum += weights[row + input] * features[input];
                hidden[unit] = PlanActivations.Apply(PlanActivation.Relu, sum);
            }

            var secondWeights = SecondWeightStart;
            var secondBias = SecondBiasStart;
            for (var unit = 0; unit < HiddenCount; unit++)
            {
                var sum = weights[secondBias + unit];
                var row = secondWeights + (unit * HiddenCount);
                for (var input = 0; input < HiddenCount; input++)
                    sum += weights[row + input] * hidden[input];
                hiddenTwo[unit] = PlanActivations.Apply(PlanActivation.Relu, sum);
            }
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
/// 一条训练样本：**已经是原始（未归一化）特征**的行（宽 = <see cref="PlanFeatures.Count"/>，165 维）、目标值、以及 episode 身份。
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
/// <param name="TrainLoss">最好那一轮在训练集上的损失（单位由 <paramref name="Loss"/> 决定，见下）。</param>
/// <param name="ValidationLoss">最好那一轮在验证集上的损失；验证集为空时是训练损失。</param>
/// <param name="TrainCount">训练样本数。</param>
/// <param name="ValidationCount">验证样本数（可能为 0）。</param>
/// <param name="SealedCount">封存样本数（开发阶段不参与任何拟合）。</param>
/// <param name="TotalCount">样本总数。</param>
/// <param name="Loss">用哪一种损失拟合出来的这份结果（见 <see cref="PlanTrainingLoss"/>）。</param>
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
    int TotalCount,
    PlanTrainingLoss Loss = PlanTrainingLoss.MeanSquaredError)
{
    /// <summary>**恒为 false**：开发阶段的结果不是外部认证过的模型。</summary>
    public bool IsCertified => false;

    /// <summary>一行可读摘要（进报告用）。</summary>
    public string Describe() =>
        $"uncertified hidden={PlanMlpTrainer.HiddenCount} loss={Loss} epochs={EpochsRun} best={BestEpoch} "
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
