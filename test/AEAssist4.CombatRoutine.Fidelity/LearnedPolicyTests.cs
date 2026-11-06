using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Policy;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// P2-c 学习策略的单元门禁：(a) 同种子训练逐位一致；(b) softmax 交叉熵梯度方向（一步 Adam 后损失下降）；
/// (c) 未读指示维为 1 的样本，其数值维（写 0）对梯度与得分无贡献。
/// </summary>
public sealed class LearnedPolicyTests
{
    // (a) 同种子两次训练，参数逐位相等（不是近似相等）。
    [Fact]
    public void SameSeedTwiceGivesBitIdenticalParameters()
    {
        var samples = SyntheticSamples(candidateCount: 4, count: 40, seed: 7);
        var config = new LearnedPolicyTrainingConfig { Epochs = 3, BatchSize = 8, Seed = 0x5EED_0042UL };

        var first = LearnedPolicyTrainer.Train(samples, candidateCount: 4, config).Model;
        var second = LearnedPolicyTrainer.Train(samples, candidateCount: 4, config).Model;

        Assert.Equal(first.Weights.Length, second.Weights.Length);
        for (var i = 0; i < first.Weights.Length; i++)
            Assert.True(BitConverter.DoubleToInt64Bits(first.Weights[i]) == BitConverter.DoubleToInt64Bits(second.Weights[i]), $"weight {i} differs");
        for (var c = 0; c < first.Bias.Length; c++)
            Assert.True(BitConverter.DoubleToInt64Bits(first.Bias[c]) == BitConverter.DoubleToInt64Bits(second.Bias[c]), $"bias {c} differs");

        // 不同种子应给出不同参数（否则种子没有生效）。
        var other = LearnedPolicyTrainer.Train(samples, candidateCount: 4, config with { Seed = 0x5EED_0043UL }).Model;
        Assert.NotEqual(first.Weights[0], other.Weights[0]);
    }

    // (b) 手算小例子：W=0、bias=0 时两候选各得 p=0.5，标签 0 的梯度 g = (-0.5, +0.5)，CE = ln 2。
    // 对梯度做一次 Adam 步（学习率 lr，首步 m̂/√v̂ = sign(g)）后，同一样本的 NLL 必须下降。
    [Fact]
    public void OneAdamStepOnSoftmaxCrossEntropyLowersLossInGradientDirection()
    {
        var x = new float[LearnedFeatureVector.FeatureCount];
        x[0] = 1f;
        x[3] = 0.5f;
        var sample = new LearnedPolicySample("unit", 1, 0, x, [0, 1], Label: 0, Weight: 1d, HasUnread: false);

        var zero = new LearnedPolicyModel(candidateCount: 2, seed: 1UL);
        Array.Clear(zero.Weights);
        Array.Clear(zero.Bias);
        Assert.Equal(Math.Log(2d), zero.Nll(x, [0, 1], 0), precision: 12);

        // 手算梯度：gradB[0] = w(p0 - 1) = -0.5，gradB[1] = w p1 = 0.5；gradW[0,j] = -0.5 x_j，gradW[1,j] = 0.5 x_j。
        var gradW = new double[zero.Weights.Length];
        var gradB = new double[2];
        var nll = LearnedPolicyTrainer.Accumulate(zero, sample, 1d, new double[2], gradW, gradB);
        Assert.Equal(Math.Log(2d), nll, precision: 12);
        Assert.Equal(-0.5d, gradB[0], precision: 12);
        Assert.Equal(0.5d, gradB[1], precision: 12);
        Assert.Equal(-0.5d * x[0], gradW[0], precision: 12);
        Assert.Equal(0.5d * x[0], gradW[LearnedFeatureVector.FeatureCount], precision: 12);

        // 一步训练（batch=1、单样本、1 轮）：先记下初始 NLL，再训练后取同一样本 NLL。
        var before = new LearnedPolicyModel(candidateCount: 2, seed: 99UL);
        var lossBefore = before.Nll(x, [0, 1], 0);
        var config = new LearnedPolicyTrainingConfig { Epochs = 1, BatchSize = 1, LearningRate = 0.01d, L2 = 0d, Seed = 99UL };
        var after = LearnedPolicyTrainer.Train([sample], candidateCount: 2, config).Model;
        var lossAfter = after.Nll(x, [0, 1], 0);
        Assert.True(lossAfter < lossBefore, $"loss did not decrease: before={lossBefore:G17} after={lossAfter:G17}");
    }

    // (c) 未读指示维为 1 的样本：其数值维被写 0，因此它对 W 的梯度为 0、对得分无贡献。
    [Fact]
    public void UnreadIndicatorSampleGivesZeroGradientOnItsZeroedNumericDimension()
    {
        var snapshot = BuildSnapshotWithUnreadSoulVoiceOverflow();
        var x = LearnedFeatureVector.Build(snapshot);

        // 未读：SV 溢出数值维（18）写 0，指示维 51 = 1。
        Assert.Equal(0f, x[18]);
        Assert.Equal(1f, x[51]);

        var model = new LearnedPolicyModel(candidateCount: 3, seed: 5UL);
        var sample = new LearnedPolicySample("unit", 1, 0, x, [0, 1, 2], Label: 1, Weight: 1d, HasUnread: true);

        var gradW = new double[model.Weights.Length];
        var gradB = new double[3];
        LearnedPolicyTrainer.Accumulate(model, sample, 1d, new double[3], gradW, gradB);
        for (var c = 0; c < 3; c++)
            Assert.Equal(0d, gradW[c * LearnedFeatureVector.FeatureCount + 18]);

        // 改动该数值维对应的权重列，得分不变（该维输入为 0）。
        var scoreBefore = model.Score(x, 0);
        for (var c = 0; c < 3; c++)
            model.Weights[c * LearnedFeatureVector.FeatureCount + 18] += 123.0d;
        Assert.Equal(scoreBefore, model.Score(x, 0), precision: 12);
    }

    // 权重模式：Uniform1 下每个样本权重恒为 1；默认 MaxRegretFloor1 下权重 = max(regret 最大值, 1)（1 为下限）。
    // 词表只含 NONE 候选（闭环可实现），所有行标签都落在词表内，便于只检查权重。
    [Fact]
    public void WeightModeUniform1GivesEverySampleWeightOneAndDefaultIsMaxRegretFloor()
    {
        var noneCandidate = new LearnedLabelCandidate(LearnedCeilingCandidateKind.None, 0, null, 0);
        var rows = new[] { 2.5d, 0.4d, 0d }
            .Select(regretMax => new LearnedLabelRow(
                new LearnedLabelStateSample("reference", 1, 0, 0, LearnedLabelMoment.WindowStart, new float[LearnedFeatureVector.FeatureCount]),
                [noneCandidate],
                [0d],
                [0d],
                0,
                [regretMax],
                LearnedLabelBracketStatus.Kept,
                []))
            .ToList();
        var vocabulary = LearnedPolicyCandidateVocabulary.FromRows(rows);
        Assert.Equal(1, vocabulary.Count);

        // Uniform1：三行权重都是 1（包括 regret = 2.5 的行）。
        var uniform = LearnedPolicySampleBuilder.Build("reference", rows, vocabulary, 1d, WeightMode.Uniform1);
        Assert.Equal(3, uniform.Samples.Count);
        Assert.All(uniform.Samples, sample => Assert.Equal(1d, sample.Weight));

        // 默认：max(regret, 1) → 2.5、1、1。
        var defaults = LearnedPolicySampleBuilder.Build("reference", rows, vocabulary, weightFloor: 1d);
        Assert.Equal([2.5d, 1d, 1d], defaults.Samples.Select(sample => sample.Weight).ToArray());
        Assert.Equal(new LearnedPolicyTrainingConfig().WeightMode, WeightMode.MaxRegretFloor1);
    }

    // 合成样本：每行若干非零特征，标签随机但确定（SplitMix 种子），用于确定性测试。
    private static List<LearnedPolicySample> SyntheticSamples(int candidateCount, int count, ulong seed)
    {
        var rng = new LearnedScenarioRandom(seed);
        var samples = new List<LearnedPolicySample>(count);
        for (var i = 0; i < count; i++)
        {
            var x = new float[LearnedFeatureVector.FeatureCount];
            for (var j = 0; j < 6; j++)
                x[rng.Next(LearnedFeatureVector.FeatureCount)] = rng.Next(1000) / 1000f;
            var candidates = Enumerable.Range(0, candidateCount).ToArray();
            var label = rng.Next(candidateCount);
            samples.Add(new LearnedPolicySample("unit", i, i, x, candidates, label, Weight: 1d + rng.Next(5), HasUnread: false));
        }

        return samples;
    }

    // 构造一个 SV 溢出未读（NaN）的快照，其余量取普通值。
    private static LearnedDecisionSnapshot BuildSnapshotWithUnreadSoulVoiceOverflow() => new()
    {
        SoulVoice = 60,
        Repertoire = 2,
        CodaCount = 0,
        ActiveSong = 2,
        SongRemainingMs = 20_000,
        BloodletterCharge = new LearnedChargeReading(1, 3, 15_000),
        CausticBiteCharge = new LearnedChargeReading(0, 2, 20_000),
        MindWindCharge = new LearnedChargeReading(0, 0, double.NaN),
        DistToWindowStartMs = 8_000,
        DistToWindowEndMs = 28_000,
        GcdsRemainingInWindow = 4,
        SoulVoiceOverflowMs = double.NaN,
        RepertoireOverflowMs = double.PositiveInfinity,
        MsToNextGcd = 1_200,
        CausticBiteDot = new LearnedDotReading(5_000, 1.2),
        StormbiteDot = new LearnedDotReading(0, 1d),
        CurrentMultiplier = 1.25,
        TargetSelectable = true,
        TargetAliveMs = 60_000,
        MsToFightEnd = 300_000,
        FightEndKnown = true,
        NowMs = 0,
        PermitUntilMs = 30_000,
        NextForbiddenStartMs = double.PositiveInfinity,
        PartyBuffActive = false,
        PartyWindowPhaseMs = 10_000,
        UnreadFields = ["SoulVoiceOverflowMs:未读出（测试）"],
    };
}
