using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests.Planning;

/// <summary>
/// P3 的两条新损失臂：Huber 与 Huber+同父排序。
///
/// <para>
/// 这里只钉"这条路真的走通了"与"它确实与 MSE 不同"，不钉精度数字：
/// 精度由报告里的验证读数回答，而门禁要防的是"臂名写了、实际跑的还是 MSE"。
/// </para>
/// </summary>
public sealed class PlanMlpTrainerHuberTests
{
    private const int StepsPerEpisode = 6;

    private static float TargetOf(float[] features) => 0.5f * features[0] - 0.25f * features[1] + 3f;

    private static string[] EpisodeKeys(int wanted = 15)
    {
        var keys = new List<string>(wanted);
        var seen = new bool[3];
        for (var candidate = 0; candidate < 4_000 && keys.Count < wanted; candidate++)
        {
            var key = $"huber-episode-{candidate:0000}";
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

    private static float[] FeaturesOf(int episode, int step)
    {
        var features = new float[PlanFeatures.Count];
        for (var index = 0; index < features.Length; index++)
            features[index] = episode * 5f + step * 0.25f + index * 0.5f + 1f;
        return features;
    }

    private static PlanTrainingExample[] Synthetic(string[] keys, float outlierOffset = 0f, int outlierStride = 0)
    {
        var examples = new PlanTrainingExample[keys.Length * StepsPerEpisode];
        var cursor = 0;
        for (var episode = 0; episode < keys.Length; episode++)
        {
            for (var step = 0; step < StepsPerEpisode; step++)
            {
                var features = FeaturesOf(episode, step);
                var target = TargetOf(features);
                if (outlierStride > 0 && cursor % outlierStride == 0)
                    target += outlierOffset;

                examples[cursor++] = new PlanTrainingExample(features, target, keys[episode]);
            }
        }

        return examples;
    }

    [Fact]
    public void TheHuberArmFitsACleanLinearTarget()
    {
        var examples = Synthetic(EpisodeKeys());
        var report = PlanMlpTrainer.Train(examples, loss: PlanTrainingLoss.Huber);

        Assert.Equal(PlanTrainingLoss.Huber, report.Loss);
        Assert.True(report.BestEpoch > 0, "no epoch improved on the initial weights");

        // 干净数据上 Huber 与 MSE 应当同样拟合得好：δ 之外才走线性。
        var probe = FeaturesOf(3, 2);
        var predicted = report.Predict(probe);
        Assert.True(
            MathF.Abs(predicted - TargetOf(probe)) < 1f,
            $"predicted {predicted:G6} against {TargetOf(probe):G6} on a clean linear target");
    }

    [Fact]
    public void TheHuberArmIsPulledLessByOutliersThanMeanSquared()
    {
        var keys = EpisodeKeys();
        var polluted = Synthetic(keys, outlierOffset: 800f, outlierStride: 23);

        var mse = PlanMlpTrainer.Train(polluted, loss: PlanTrainingLoss.MeanSquaredError);
        var huber = PlanMlpTrainer.Train(polluted, loss: PlanTrainingLoss.Huber);

        // 在**干净的**目标上比泛化误差：扰动让 MSE 去追那几个离群点，Huber 该追得少。
        var mseError = 0f;
        var huberError = 0f;
        var probes = 0;
        for (var episode = 0; episode < keys.Length; episode++)
        {
            for (var step = 0; step < StepsPerEpisode; step++)
            {
                var features = FeaturesOf(episode, step);
                var expected = TargetOf(features);
                mseError += MathF.Abs(mse.Predict(features) - expected);
                huberError += MathF.Abs(huber.Predict(features) - expected);
                probes++;
            }
        }

        mseError /= probes;
        huberError /= probes;

        // 方向是硬要求（离群点该被压住）；倍数留 10 % 的余量，避免把浮点噪声写成结论。
        Assert.True(
            huberError < mseError * 0.9f,
            $"huber mean abs error {huberError:G6} vs mse {mseError:G6} on a polluted fixture");
    }

    [Fact]
    public void TheRankingArmTrainsAndStaysDeterministic()
    {
        var examples = Synthetic(EpisodeKeys());

        var first = PlanMlpTrainer.Train(examples, loss: PlanTrainingLoss.HuberRanking);
        var second = PlanMlpTrainer.Train(examples, loss: PlanTrainingLoss.HuberRanking);

        Assert.Equal(PlanTrainingLoss.HuberRanking, first.Loss);
        Assert.True(first.EpochsRun > 0);

        // 同一个种子必须逐位可复现：这条路线要跑 4 轮 DAgger，读数不可复现就没法归因。
        Assert.Equal(first.Model.ToWeights(), second.Model.ToWeights());

        // 辅助项必须**真的改变**了优化结果，否则它只是一行没人读的枚举值。
        var huberOnly = PlanMlpTrainer.Train(examples, loss: PlanTrainingLoss.Huber);
        Assert.NotEqual(huberOnly.Model.ToWeights(), first.Model.ToWeights());
    }

    [Fact]
    public void ToBundleCarriesTheLabelUnitIntoTheHash()
    {
        var report = PlanMlpTrainer.Train(Synthetic(EpisodeKeys()), loss: PlanTrainingLoss.Huber);

        var asReturn = PlanMlpTrainer.ToBundle(report, new string('a', 64), new string('b', 64));
        var asResidual = PlanMlpTrainer.ToBundle(
            report,
            new string('a', 64),
            new string('b', 64),
            labelUnit: PlanResidualLabel.LabelUnit);

        Assert.Equal("return-to-go", asReturn.LabelUnit);
        Assert.Equal(PlanResidualLabel.LabelUnit, asResidual.LabelUnit);

        // 单位进哈希：否则"按残差读"与"按回报读"会是同一个产物身份。
        Assert.NotEqual(asReturn.Hash, asResidual.Hash);

        Assert.Throws<ArgumentException>(() =>
            PlanMlpTrainer.ToBundle(report, new string('a', 64), new string('b', 64), labelUnit: " "));
    }
}
