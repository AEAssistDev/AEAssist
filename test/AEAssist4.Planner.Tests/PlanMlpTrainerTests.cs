using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **开发训练器的可复现性与交付边界**（计划 §4.2 第 5–6 条 / §6 验收 7）。
///
/// <para>
/// 验收 7 要的不是"训练 loss 降了"，而是六件可执行的事：tiny 完整回报数据能被拟合；
/// 同一份数据 + 同一个 seed 逐位复现；划分按 episode 分组且归一化/标签尺度只拟合训练集；
/// 导出/重载预测一致、黄金向量一致；非有限目标被拒；报告标明未认证。
/// 下面每条钉一件，且每件都配一条**反向对照**——否则"恒返回同一个数"的实现也能全绿。
/// </para>
/// <para>
/// 数据是合成的：目标是一个只看前两维的线性函数，其余 66 维是噪声。这样"拟合成功"
/// 有明确含义（模型必须找到那两维），而"拟合失败"也不会被更简单的原因掩盖。
/// </para>
/// <para>
/// <b>episode 键是扫出来的，不是编出来的。</b> 划分用 FNV-1a 哈希分桶，随手写的
/// <c>"episode-00" … "episode-11"</c> 恰好全落在同一两个桶里，于是"训练集为空"
/// 或者"夹具分不出训练侧与全集"。这里扫一组候选键、取前若干个**三个桶都占**的，
/// 并把这件事本身做成断言——否则夹具会悄悄退化。
/// </para>
/// </summary>
public sealed class PlanMlpTrainerTests
{
    private const int StepsPerEpisode = 6;

    private static string Hash(char c) => new(c, 64);

    /// <summary>目标只由前两维决定，其余 66 维是噪声——模型必须自己挑出有信息的那两维。</summary>
    private static float TargetOf(float[] features) => 0.5f * features[0] - 0.25f * features[1] + 3f;

    /// <summary>
    /// 扫出一组**三个桶都占**的 episode 键。
    ///
    /// <para>
    /// 用生产同一个纯函数 <see cref="PlanDatasetSplit.BucketOf"/> 判定，所以夹具与实现
    /// 不会各说各话。返回的键按扫描顺序，确定性。
    /// </para>
    /// </summary>
    private static string[] EpisodeKeys(int wanted = 15)
    {
        var keys = new List<string>(wanted);
        var seen = new bool[3];
        for (var candidate = 0; candidate < 4_000 && keys.Count < wanted; candidate++)
        {
            var key = $"fixture-episode-{candidate:0000}";
            var bucket = PlanDatasetSplit.BucketOf(key, 30, 30);
            if (keys.Count < 3 && seen[(int)bucket])
                continue;

            seen[(int)bucket] = true;
            keys.Add(key);
        }

        if (keys.Count < wanted || !seen[0] || !seen[1] || !seen[2])
            throw new InvalidOperationException("the fixture could not find episode keys covering all three buckets");

        return [.. keys];
    }

    // 每条 episode 的特征整体平移一点，于是"同 episode 相邻帧"在特征空间里相邻——
    // 若划分把相邻帧拆到两侧，验证损失会明显偏乐观，这正是分组要防的事。
    //
    // episode 之间按 5 递增地平移：这样"训练侧均值"与"全集均值"必然差出量级，
    // 那条"归一化只拟合训练集"的断言才不会退化成浮点噪声比较。
    private static PlanTrainingExample[] Synthetic(string[] keys)
    {
        var examples = new PlanTrainingExample[keys.Length * StepsPerEpisode];
        var cursor = 0;
        for (var episode = 0; episode < keys.Length; episode++)
        {
            for (var step = 0; step < StepsPerEpisode; step++)
            {
                var features = new float[PlanFeatures.Count];
                for (var index = 0; index < features.Length; index++)
                {
                    // 不同列给不同量级，避免"全列同尺度"让归一化看起来像恒等。
                    features[index] = episode * 5f + step * 0.25f + index * 0.5f + 1f;
                }

                examples[cursor++] = new PlanTrainingExample(features, TargetOf(features), keys[episode]);
            }
        }

        return examples;
    }

    private static PlanTrainingExample[] Synthetic() => Synthetic(EpisodeKeys());

    private static PlanTrainingReport Trained() => PlanMlpTrainer.Train(Synthetic());

    /// <summary>目标值在训练侧上的样本方差——用来把误差阈值表达成"学到了多少比例"。</summary>
    private static double TargetVariance(ReadOnlySpan<PlanTrainingExample> examples)
    {
        var sum = 0d;
        var sumSquares = 0d;
        foreach (var example in examples)
        {
            sum += example.Target;
            sumSquares += (double)example.Target * example.Target;
        }

        var n = examples.Length;
        var mean = sum / n;
        return Math.Max(0d, (sumSquares - n * mean * mean) / (n - 1));
    }

    /// <summary>
    /// **tiny 完整回报数据必须真的被拟合**：训练 MSE 要小到远低于目标自身方差。
    ///
    /// <para>
    /// 判据是**相对量**（MSE / 方差 &lt; 1 %）而不是绝对数：绝对阈值会随夹具的量级走，
    /// 换个目标尺度就失去意义。相对量直接回答"模型解释了数据里多少变化"。
    /// </para>
    /// </summary>
    [Fact]
    public void AFullReturnPayloadIsActuallyFitted()
    {
        var examples = Synthetic();
        var report = PlanMlpTrainer.Train(examples);

        Assert.True(report.TrainCount > 0, "the split left no training episode");
        Assert.True(report.ValidationCount > 0, "the split left no validation episode");
        Assert.True(report.SealedCount > 0, "the split left no sealed episode");
        Assert.True(report.BestEpoch > 0, "no epoch improved on the initial weights");

        var variance = (float)TargetVariance(examples);
        var explained = report.TrainLoss / variance;
        Assert.True(
            explained < 0.01f,
            $"train MSE {report.TrainLoss:G6} is {explained:P2} of the target variance {variance:G6}; "
            + "a linear target on a tiny fixture must be explained to well under one percent");

        // 反向对照：**同一批数据换一个噪声目标**必须拟不出来。
        // 否则上面那条度量的是"模型能输出任意常数"而不是"模型学到了函数"。
        var scrambled = Synthetic();
        var worst = 0f;
        for (var index = 0; index < scrambled.Length; index++)
        {
            worst = index % 2 == 0 ? 1e3f : -1e3f;
            scrambled[index] = scrambled[index] with { Target = worst };
        }

        var hopeless = PlanMlpTrainer.Train(scrambled);
        Assert.True(
            hopeless.TrainLoss > 1e5f,
            $"an alternating ±1e3 target cannot be fitted, yet the reported MSE is {hopeless.TrainLoss:G6}; "
            + "if this passes, the error metric is not measuring the model");
    }

    /// <summary>
    /// **固定 seed 逐位复现**：两次训练必须给出**每一个权重都相同**的模型。
    ///
    /// <para>
    /// 用逐位比较而不是"损失接近"：后者的宽容度刚好能把"某处用了 <c>Random</c> 而不是自带 PRNG"
    /// 这类错误藏起来，而那种错误正是验收 7 要挡的（同一份数据在不同运行里得到不同模型，
    /// 于是任何读数都无法复核）。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSameSeedReproducesEveryWeightBitForBit()
    {
        var first = Trained();
        var second = Trained();

        Assert.Equal(first.BestEpoch, second.BestEpoch);
        Assert.Equal(first.EpochsRun, second.EpochsRun);
        Assert.Equal(first.TrainLoss, second.TrainLoss);
        Assert.Equal(first.Normalization.Mean, second.Normalization.Mean);
        Assert.Equal(first.Normalization.Scale, second.Normalization.Scale);
        Assert.Equal(first.TargetMean, second.TargetMean);
        Assert.Equal(first.TargetScale, second.TargetScale);

        var left = first.Model.ToWeights();
        var right = second.Model.ToWeights();
        Assert.Equal(left.Length, right.Length);
        for (var index = 0; index < left.Length; index++)
        {
            Assert.Equal(
                BitConverter.SingleToInt32Bits(left[index]),
                BitConverter.SingleToInt32Bits(right[index]));
        }

        // 反向对照：**改动一个样本就必须得到不同的模型**——否则上面那条可能只是"恒等"。
        var perturbed = Synthetic();
        perturbed[0] = perturbed[0] with { Target = perturbed[0].Target + 50f };
        var different = PlanMlpTrainer.Train(perturbed);
        Assert.NotEqual(first.TrainLoss, different.TrainLoss);
    }

    /// <summary>
    /// **划分按 episode 分组，特征归一化与标签尺度都只拟合训练集。**
    ///
    /// <para>
    /// 三条判据分别对应一条真实的假泛化路径：同 episode 跨集合 = 相邻帧泄漏；
    /// 用全集拟合特征均值/尺度 = 把验证集的分布带进模型；用全集拟合标签尺度 =
    /// "验证损失"其实带着答案。后两条在读数上完全看不出来，所以必须直接比数值。
    /// </para>
    /// </summary>
    [Fact]
    public void TheSplitGroupsEpisodesAndFitsNormalizationOnTheTrainSideOnly()
    {
        var examples = Synthetic();
        var report = PlanMlpTrainer.Train(examples);

        Assert.Equal(examples.Length, report.TrainCount + report.ValidationCount + report.SealedCount);

        // 用**同一个**纯函数复算归属，而不是读训练器的内部状态。
        var trainRows = 0;
        var mean = new double[PlanFeatures.Count];
        var targetSum = 0d;
        foreach (var example in examples)
        {
            if (PlanDatasetSplit.BucketOf(example.EpisodeKey, 30, 30) != PlanDatasetSplit.Bucket.Train)
                continue;

            trainRows++;
            targetSum += example.Target;
            for (var index = 0; index < mean.Length; index++)
                mean[index] += example.Features[index];
        }

        Assert.Equal(report.TrainCount, trainRows);

        for (var index = 0; index < PlanFeatures.Count; index++)
            Assert.Equal((float)(mean[index] / trainRows), report.Normalization.Mean[index], 3);

        Assert.Equal((float)(targetSum / trainRows), report.TargetMean, 3);

        // 全集均值与训练侧均值在这份夹具上必须不同，否则上面那条比的是同一个数。
        var allMean = new double[PlanFeatures.Count];
        foreach (var example in examples)
        {
            for (var index = 0; index < allMean.Length; index++)
                allMean[index] += example.Features[index];
        }

        var differs = false;
        for (var index = 0; index < PlanFeatures.Count; index++)
        {
            if (Math.Abs((float)(allMean[index] / examples.Length) - report.Normalization.Mean[index]) > 1e-3f)
                differs = true;
        }

        Assert.True(differs, "the fixture cannot tell a train-only fit from an all-samples fit");

        // 标签侧同理：训练侧均值与全集均值必须有可辨差别。
        var allTargetMean = 0d;
        foreach (var example in examples)
            allTargetMean += example.Target;
        allTargetMean /= examples.Length;

        Assert.True(
            Math.Abs((float)allTargetMean - report.TargetMean) > 1e-3f,
            "the fixture cannot tell a train-only target scale from an all-samples one");

        // **分组是真分组**：每个 episode 的样本必须整体落在同一个集合里。
        // 这条用逐键复算与报告里的计数交叉验，而不是信任 `Assign`。
        var perKey = new Dictionary<string, PlanDatasetSplit.Bucket>(StringComparer.Ordinal);
        foreach (var example in examples)
        {
            var bucket = PlanDatasetSplit.BucketOf(example.EpisodeKey, 30, 30);
            if (perKey.TryGetValue(example.EpisodeKey, out var previous))
                Assert.Equal(previous, bucket);
            perKey[example.EpisodeKey] = bucket;
        }

        var trainKeys = 0;
        foreach (var pair in perKey)
        {
            if (pair.Value == PlanDatasetSplit.Bucket.Train)
                trainKeys++;
        }

        Assert.True(trainKeys > 0, "the scanned fixture keys left no training episode");
        Assert.Equal(trainKeys * StepsPerEpisode, report.TrainCount);
    }

    /// <summary>
    /// **导出 → 落盘 → 读回 → 装载**：预测与黄金向量逐位一致。
    ///
    /// <para>
    /// 这条同时钉住两件事：黄金向量是**用导出的那组权重现算的**（不是手写表），
    /// 以及重载之后的模型与导出时的模型是同一条前向。反向对照把归一化的一个尺度改掉：
    /// 权重没变，但预测变了 ⇒ 装载器必须拒——证明对账的确实是"预测"而不是"权重条数"。
    /// </para>
    /// <para>
    /// 它也钉住<b>标签尺度被折进输出层</b>这件事：若把还原留在模型之外，装载器按
    /// 未还原的读数对账，每一条黄金向量都会差一个标签尺度而被判 `GoldenMismatch`。
    /// </para>
    /// </summary>
    [Fact]
    public void TheExportedBundleReloadsAndPredictsTheSameNumbers()
    {
        var report = Trained();
        var bundle = PlanMlpTrainer.ToBundle(report, Hash('a'), Hash('b'));

        Assert.True(bundle.DirtySnapshot, "a development bundle must admit it is not a frozen snapshot");
        Assert.Equal("dev-uncertified", bundle.Source);

        var environment = new PlanModelLoadEnvironment(Hash('a'), Hash('b'));
        var restored = PlanModelBundleSerializer.FromJson(PlanModelBundleSerializer.ToJson(bundle));
        Assert.Equal(bundle.Hash, restored.Hash);

        var model = PlanModelBundleLoader.Load(restored, environment);

        Assert.NotNull(bundle.Golden);
        foreach (var vector in bundle.Golden)
            Assert.Equal(vector.Expected, model.Evaluate(vector.Features), 5);

        // 导出的预测与训练器的预测必须是同一个数（同一条前向、同一个单位）。
        var sample = Synthetic()[0].Features;
        Assert.Equal(report.Predict(sample), model.Evaluate(sample), 4);

        // 反向对照：只改一个归一秒度，权重不变，预测就会变 ⇒ 必须被拒。
        var scale = (float[])report.Normalization.Scale.Clone();
        scale[0] *= 2f;
        var tampered = new PlanModelBundle(
            bundle.Version,
            bundle.CreatedUtc,
            bundle.Source,
            bundle.DirtySnapshot,
            bundle.HiddenCount,
            bundle.Activation,
            bundle.Weights,
            new PlanFeatureNormalization(report.Normalization.Mean, scale),
            bundle.InputLowerBound,
            bundle.InputUpperBound,
            bundle.LabelUnit,
            bundle.ComputeBudgetMicroseconds,
            bundle.NodeBudget,
            bundle.FactsHash,
            bundle.MechanicsHash,
            bundle.GoldenTolerance,
            bundle.Golden);

        Assert.Equal(
            PlanBundleRejection.GoldenMismatch,
            PlanModelBundleLoader.Inspect(tampered, environment).Rejection);
    }

    /// <summary>
    /// **非有限目标不许进训练**：一条 <c>NaN</c> 会让整个损失变成 <c>NaN</c>，
    /// 而 <c>NaN</c> 与任何数比较都为假——于是"早停"永远不触发、"最好一轮"永远停在初始权重，
    /// 表面上跑满 100 轮、实际上一个权重都没更新。
    /// </summary>
    [Fact]
    public void ANonFiniteTargetIsRejectedInsteadOfPoisoningTheLoss()
    {
        var examples = Synthetic();
        examples[3] = examples[3] with { Target = float.NaN };
        Assert.Throws<ArgumentException>(() => PlanMlpTrainer.Train(examples));

        var infinite = Synthetic();
        infinite[7] = infinite[7] with { Target = float.PositiveInfinity };
        Assert.Throws<ArgumentException>(() => PlanMlpTrainer.Train(infinite));

        // 反向对照：一个**有限**的偏离值必须照常训练——拒的是非有限性，不是"值大"。
        var outlier = Synthetic();
        outlier[3] = outlier[3] with { Target = outlier[3].Target + 20f };
        var report = PlanMlpTrainer.Train(outlier);
        Assert.True(report.EpochsRun > 0);
        Assert.False(float.IsNaN(report.TrainLoss));

        // 特征侧同样拒非有限：一条 `NaN` 会污染整个前向。
        var badFeature = Synthetic();
        var poisoned = (float[])badFeature[5].Features.Clone();
        poisoned[2] = float.NaN;
        badFeature[5] = badFeature[5] with { Features = poisoned };
        Assert.Throws<ArgumentException>(() => PlanMlpTrainer.Train(badFeature));

        // 反向对照：宽不对同样拒。
        var wrongWidth = Synthetic();
        wrongWidth[1] = wrongWidth[1] with { Features = new float[PlanFeatures.Count - 1] };
        Assert.Throws<ArgumentException>(() => PlanMlpTrainer.Train(wrongWidth));

        // 空 episode 键会让分组退化成"全一个组"。
        var noKey = Synthetic();
        noKey[2] = noKey[2] with { EpisodeKey = string.Empty };
        Assert.Throws<ArgumentException>(() => PlanMlpTrainer.Train(noKey));
    }

    /// <summary>
    /// **报告不可能自称已认证**：<see cref="PlanTrainingReport.IsCertified"/> 是恒假的类型事实，
    /// 且摘要行里明确写着未认证。
    ///
    /// <para>
    /// 计划 §4.1 划的界线是"开发结果不得替代正式分数"。把这句话做成类型事实比写在文档里可靠：
    /// 下游想写"已认证"得先改这个属性，而那是一次显眼的改动。
    /// </para>
    /// </summary>
    [Fact]
    public void TheReportNeverClaimsToBeCertified()
    {
        var report = Trained();
        Assert.False(report.IsCertified);

        var description = report.Describe();
        Assert.Contains("uncertified", description, StringComparison.Ordinal);
        Assert.Contains($"hidden={PlanMlpTrainer.HiddenCount}", description, StringComparison.Ordinal);

        // 固定开发配置本身也必须是常量：计划 §4.2 第 5 条把它们钉死。
        Assert.Equal(64, PlanMlpTrainer.HiddenCount);
        Assert.Equal(1e-3f, PlanMlpTrainer.LearningRate);
        Assert.Equal(128, PlanMlpTrainer.BatchSize);
        // `MaxEpochs` 是**安全阀**，不是"训练刚好这么久"的旋钮：真正的停止条件是 `Patience`。
        // 断言它 >= 100 而不是 == 某个常量，因为这个数被撞到过（2026-11-03：`bestEpoch=100
        // epochs=100` 意味着验证损失还在降就被截断），而改它的理由来自读数、不该由测试钉死具体值。
        // 仍然断言一个下界：小到会被正常训练撞上的值就是缺陷。
        Assert.True(PlanMlpTrainer.MaxEpochs >= 100, $"MaxEpochs is {PlanMlpTrainer.MaxEpochs}, too small to let patience decide");
        Assert.Equal(10, PlanMlpTrainer.Patience);
        Assert.Equal(1f, PlanMlpTrainer.GradientClip);
        Assert.Equal(7UL, PlanMlpTrainer.Seed);
    }
}
