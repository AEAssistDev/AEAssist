using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **排序读数与第二臂损失**（计划 §7b.2 第 5 条）。
///
/// <para>
/// 计划要在两条损失臂之间选一条，而它们的损失**单位不同**（MSE 是威力²，
/// 成对 logistic 是 nats）。把两列数并排挑小的，比的是两个不同的量；
/// 唯一可比的读数是"在同一个验证集上排对了多少对"。下面先钉读数本身
/// （它必须能识别完美、反向、打平、无标签四种情形），再钉第二臂真的按排序训练。
/// </para>
/// <para>
/// 每条都配反向对照：一个"恒返回 1.0"的实现能通过完美预测那条，所以必须有
/// 一条要求它给出 0.0 的用例。
/// </para>
/// </summary>
public sealed class PlanRankingMetricTests
{
    private static float[][] Rows(params float[] values) =>
        [.. values.Select(value => new[] { value })];

    /// <summary>
    /// **完美的估值器得到 1.0。** 目标与预测同序，每一对都排对。
    /// </summary>
    [Fact]
    public void APerfectPredictorAgreesOnEveryComparablePair()
    {
        var features = Rows(1f, 2f, 3f, 4f);
        var targets = new[] { 10f, 20f, 30f, 40f };

        var metric = PlanRankingEvaluator.Measure(features, targets, static row => row[0]);

        Assert.Equal(4 * 3 / 2, metric.Comparable);
        Assert.Equal(metric.Comparable, metric.Agreed);
        Assert.Equal(1f, metric.Agreement);
    }

    /// <summary>
    /// **反向的估值器得到 0.0。** 这是"恒返回 1.0"的实现通不过的那一条。
    /// </summary>
    [Fact]
    public void AReversedPredictorAgreesOnNothing()
    {
        var features = Rows(1f, 2f, 3f, 4f);
        var targets = new[] { 10f, 20f, 30f, 40f };

        var metric = PlanRankingEvaluator.Measure(features, targets, static row => -row[0]);

        Assert.Equal(6, metric.Comparable);
        Assert.Equal(0, metric.Agreed);
        Assert.Equal(0f, metric.Agreement);
    }

    /// <summary>
    /// **分不出顺序的估值器算排错，不算打平。**
    ///
    /// <para>
    /// 一个恒返回常数的估值器对前沿毫无用处——它让搜索随机挑。若把"预测打平"
    /// 记成 0.5，它就会拿到与"随机猜"相同的分数，读起来像"还有一半对"。
    /// 这里钉住它是 0。
    /// </para>
    /// </summary>
    [Fact]
    public void AConstantPredictorScoresZeroRatherThanOneHalf()
    {
        var features = Rows(1f, 2f, 3f);
        var targets = new[] { 5f, 15f, 25f };

        var metric = PlanRankingEvaluator.Measure(features, targets, static _ => 0f);

        Assert.Equal(3, metric.Comparable);
        Assert.Equal(0, metric.Agreed);
        Assert.Equal(0f, metric.Agreement);
    }

    /// <summary>
    /// **目标相差不到 <see cref="PlanRankingMetric.MinimumTargetGap"/> 的一对不算可比。**
    ///
    /// <para>
    /// 标签单位是"剩余威力的期望"，一次 GCD 的威力量级在 100 以上，差 1 分可互换。
    /// 把这种对记成可比会让读数向 0.5 收敛，从而掩盖真实差异。
    /// </para>
    /// <para>
    /// 反向对照：把同样的两行拉开到超过阈值，可比对数必须变成 1——否则这条断言
    /// 也可能被"永远返回 0 对"的实现满足。
    /// </para>
    /// </summary>
    [Fact]
    public void PairsInsideTheTargetGapAreNotComparable()
    {
        var features = Rows(1f, 2f);

        var inside = PlanRankingEvaluator.Measure(
            features,
            new[] { 100f, 100f + (PlanRankingMetric.MinimumTargetGap * 0.5f) },
            static row => row[0]);
        Assert.Equal(0, inside.Comparable);

        var outside = PlanRankingEvaluator.Measure(
            features,
            new[] { 100f, 100f + (PlanRankingMetric.MinimumTargetGap * 2f) },
            static row => row[0]);
        Assert.Equal(1, outside.Comparable);
        Assert.Equal(1, outside.Agreed);
    }

    /// <summary>
    /// **没有可比对时一致率是 <c>NaN</c>**，不是 0 也不是 1。
    ///
    /// <para>
    /// 一张空表或只有一行的验证集"排对了 100 %"与"一行都没排"在 0/1 上无法区分，
    /// 而它们是完全不同的事实。
    /// </para>
    /// </summary>
    [Fact]
    public void AnEmptyComparisonHasNoAgreementRatherThanZero()
    {
        var metric = PlanRankingEvaluator.Measure([], [], static _ => 0f);
        Assert.True(float.IsNaN(metric.Agreement));
        Assert.Contains("NaN", metric.Describe(), StringComparison.Ordinal);

        // 只有一行：没有任何一对。
        var single = PlanRankingEvaluator.Measure(Rows(1f), new[] { 5f }, static row => row[0]);
        Assert.Equal(0, single.Comparable);
        Assert.True(float.IsNaN(single.Agreement));
    }

    /// <summary>
    /// **目标是 <c>NaN</c> 的行整行跳过**：它没有真值，不是"打平"。
    /// 反向对照是与它配对的那一行仍要能与别的行比较。
    /// </summary>
    [Fact]
    public void RowsWithoutATargetAreSkippedEntirely()
    {
        var features = Rows(1f, 2f, 3f);
        var withHole = new[] { 10f, float.NaN, 30f };

        var metric = PlanRankingEvaluator.Measure(features, withHole, static row => row[0]);

        // 只剩 (0,2) 这一对可比。
        Assert.Equal(1, metric.Comparable);
        Assert.Equal(1, metric.Agreed);
    }

    /// <summary>
    /// **第二臂报告的损失不乘标签尺度的平方。**
    ///
    /// <para>
    /// 这条钉的是一个具体的记账错误：训练把目标标准化成 <c>(y - mean) / scale</c>，
    /// MSE 臂报告时要乘回 <c>scale²</c>，而成对 logistic 损失是**无量纲的 nats**。
    /// 两处若共用同一个乘数，成对臂会印出"验证损失 2.6e4"那种数——单位是
    /// "nats × 威力²"，与 MSE 并排看就是假的可比读数。
    /// </para>
    /// <para>
    /// 夹具的标签量级在 1e4，于是 <c>scale²</c> 在 1e8 量级：正确实现给出的
    /// 验证损失是个位到几十，错误实现会大六个数量级，两者不可能混淆。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePairwiseLossIsNotScaledIntoPowerSquared()
    {
        var examples = Separable(episodes: 15);
        var report = PlanMlpTrainer.Train(examples, loss: PlanTrainingLoss.PairwiseLogistic);

        Assert.Equal(PlanTrainingLoss.PairwiseLogistic, report.Loss);
        Assert.True(report.TargetScale > 1_000f, $"fixture scale too small: {report.TargetScale}");
        Assert.True(
            report.ValidationLoss < 1_000f,
            $"the pairwise validation loss came out {report.ValidationLoss:G6}; a logistic loss in nats "
            + "cannot carry the label scale, so this is the label scale² leaking into the report");

        // 反向对照：同一批数据走 MSE 臂时，报告**必须**是威力²量级。两条臂的差
        // 不是精度问题，而是单位不同——这正是"不可互比"的证据。
        var squared = PlanMlpTrainer.Train(examples);
        Assert.Equal(PlanTrainingLoss.MeanSquaredError, squared.Loss);
        Assert.True(
            squared.ValidationLoss > report.ValidationLoss * 100f,
            $"MSE {squared.ValidationLoss:G6} vs pairwise {report.ValidationLoss:G6}: "
            + "the two arms are expected to differ by orders of magnitude because their units differ");
    }

    /// <summary>
    /// **第二臂真的按排序训练**：在一个目标完全由第一维决定的可分数据上，
    /// 它必须把绝大多数对排对。
    ///
    /// <para>
    /// 判据是排序一致率而不是损失值：损失值可以靠整体缩放变小而不改变排序，
    /// 一致率不会。这里同时钉住"两条臂在同一批留出样本上算"，用的是同一个
    /// <see cref="PlanRankingEvaluator"/>。
    /// </para>
    /// </summary>
    [Fact]
    public void ThePairwiseArmLearnsTheOrderingItIsTrainedOn()
    {
        var examples = Separable(episodes: 15);
        var report = PlanMlpTrainer.Train(examples, loss: PlanTrainingLoss.PairwiseLogistic);

        var features = new float[examples.Length][];
        var targets = new float[examples.Length];
        for (var index = 0; index < examples.Length; index++)
        {
            features[index] = examples[index].Features;
            targets[index] = examples[index].Target;
        }

        var metric = PlanRankingEvaluator.Measure(features, targets, report.Predict);
        Assert.True(
            metric.Agreement > 0.9f,
            $"the pairwise arm agreed on {metric.Describe()} of a separable ordering");

        // 反向对照：盲搜（恒 0）在同一批数据上必须接近 0——否则上一条的阈值
        // 也可能被"数据集里本来就几乎没可比对"满足。
        var blind = PlanRankingEvaluator.Measure(features, targets, static _ => 0f);
        Assert.Equal(0, blind.Agreed);
        Assert.True(blind.Comparable > 100, $"too few comparable pairs: {blind.Comparable}");
    }

    /// <summary>
    /// **同数据同种子两条臂都逐位复现**：固定 seed 的承诺不能因为换了损失就失效。
    ///
    /// <para>
    /// 成对臂引入了新的随机访问顺序（整批前向再两两组合），而"打乱"用的是
    /// 同一个 <see cref="DeterministicRandom"/>。若某处偷用了 <c>Random</c> 或
    /// 依赖字典枚举顺序，这里会立刻分叉。
    /// </para>
    /// </summary>
    [Fact]
    public void BothArmsReproduceBitForBit()
    {
        var examples = Separable(episodes: 15);

        foreach (var loss in new[] { PlanTrainingLoss.MeanSquaredError, PlanTrainingLoss.PairwiseLogistic })
        {
            var first = PlanMlpTrainer.Train(examples, loss: loss);
            var second = PlanMlpTrainer.Train(examples, loss: loss);

            Assert.Equal(first.Model.ToWeights(), second.Model.ToWeights());
            Assert.Equal(first.Loss, second.Loss);
            Assert.Equal(first.BestEpoch, second.BestEpoch);
        }
    }

    /// <summary>
    /// **两条臂走的是同一条前向**：同一个初始化权重下，两条臂导出的模型在
    /// 同一行特征上的预测必须都来自 <see cref="PlanTrainingReport.Predict"/> 的同一口径。
    ///
    /// <para>
    /// 这条防的是"给成对臂另写一套前向"——那样两臂的差里会混进实现差异，
    /// 而计划 §7b.2 要回答的是"损失函数值不值得换"。
    /// </para>
    /// </summary>
    [Fact]
    public void BothArmsExportTheSameForwardPath()
    {
        var examples = Separable(episodes: 15);

        foreach (var loss in new[] { PlanTrainingLoss.MeanSquaredError, PlanTrainingLoss.PairwiseLogistic })
        {
            var report = PlanMlpTrainer.Train(examples, loss: loss);
            var bundle = PlanMlpTrainer.ToBundle(report, new string('a', 64), new string('b', 64));
            var model = PlanModelBundleLoader.Load(
                bundle,
                new PlanModelLoadEnvironment(new string('a', 64), new string('b', 64)));

            foreach (var vector in bundle.Golden!)
                Assert.Equal(vector.Expected, model.Evaluate(vector.Features), 4);
        }
    }

    /// <summary>
    /// **目标完全由第一维决定的可分数据**：第一维负/正两半的目标相差 1e4，
    /// 中间量级差就是为了让 <c>scale²</c> 记账错误无处隐藏。
    /// </summary>
    private static PlanTrainingExample[] Separable(int episodes)
    {
        var keys = EpisodeKeys(episodes);
        const int perEpisode = 6;
        var examples = new PlanTrainingExample[keys.Length * perEpisode];
        var cursor = 0;
        for (var episode = 0; episode < keys.Length; episode++)
        {
            for (var step = 0; step < perEpisode; step++)
            {
                var features = new float[PlanFeatures.Count];
                // 第一维在 -1 与 +1 之间交替；其余维是同一个常数（不携带信息）。
                var sign = ((episode + step) % 2 == 0) ? 1f : -1f;
                features[0] = sign;
                for (var index = 1; index < features.Length; index++)
                    features[index] = 0.5f;

                examples[cursor++] = new PlanTrainingExample(
                    features,
                    sign > 0f ? 10_000f : 0f,
                    keys[episode]);
            }
        }

        return examples;
    }

    // 与 `PlanMlpTrainerTests` 同一个扫描策略：用手写的键名会全部落进同一两个桶。
    private static string[] EpisodeKeys(int wanted)
    {
        var keys = new List<string>(wanted);
        var seen = new bool[3];
        for (var candidate = 0; candidate < 4_000 && keys.Count < wanted; candidate++)
        {
            var key = $"ranking-episode-{candidate:0000}";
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
}
