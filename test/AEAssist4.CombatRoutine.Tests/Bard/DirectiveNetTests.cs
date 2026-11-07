using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.BardAI.Trainer.TwoLayer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// L2 位策略的模型面：得分的符号决定位、序列化往返、拒绝外来文档、训练能把线性可分样本学出来。
/// 都是纯函数，不需要战斗世界。
/// </summary>
public sealed class DirectiveNetTests
{
    [Fact]
    public void ZeroModelTurnsEveryBitOff()
    {
        var features = new float[DirectiveFeatures.Length];
        features[0] = 1f;
        features[3] = 0.5f;

        var directive = DirectiveNet.Zero.Decide(features);

        Assert.Equal(BardDirective.Empty.Bits, directive.Bits);
    }

    [Fact]
    public void PositiveScoreLightsTheBitAndNegativeLeavesItOff()
    {
        var weights = new float[DirectiveNet.OutputCount * DirectiveNet.InputCount];
        var bias = new float[DirectiveNet.OutputCount];
        // 第 0 位只看特征 2：特征 2 = 1 时得分 0.5，特征 2 = 0 时得分 -0.5。
        weights[2] = 1f;
        bias[0] = -0.5f;
        var net = new DirectiveNet(weights, bias);

        var on = new float[DirectiveFeatures.Length];
        on[2] = 1f;
        var off = new float[DirectiveFeatures.Length];

        Assert.True(net.Decide(on).Has(BardDirectiveGroup.Party));
        Assert.False(net.Decide(off).Has(BardDirectiveGroup.Party));
    }

    [Fact]
    public void SerializationRoundTripsEveryWeight()
    {
        var weights = new float[DirectiveNet.OutputCount * DirectiveNet.InputCount];
        var bias = new float[DirectiveNet.OutputCount];
        for (var index = 0; index < weights.Length; index++)
            weights[index] = (index % 7 - 3) * 0.125f;
        for (var index = 0; index < bias.Length; index++)
            bias[index] = (index % 5 - 2) * 0.25f;

        var original = new DirectiveNet(weights, bias);
        var text = original.Serialize();

        Assert.True(DirectiveNet.TryParse(text, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal(original.WeightsCopy(), parsed.WeightsCopy());
        Assert.Equal(original.BiasCopy(), parsed.BiasCopy());
        Assert.Equal(text, parsed.Serialize());
    }

    [Fact]
    public void ParsingRejectsForeignOrTruncatedDocuments()
    {
        var text = DirectiveNet.Zero.Serialize();

        Assert.False(DirectiveNet.TryParse(string.Empty, out _));
        Assert.False(DirectiveNet.TryParse(
            $"other-net-v1\n{DirectiveNet.InputCount} {DirectiveNet.OutputCount}\n", out _));
        var header = $"{DirectiveNet.InputCount} {DirectiveNet.OutputCount}";
        Assert.False(DirectiveNet.TryParse(
            text.Replace(header, $"{DirectiveNet.InputCount} {DirectiveNet.OutputCount - 1}", StringComparison.Ordinal), out _));
        // 截掉最后一行：维度行还在，权重行不够。
        var lines = text.Split('\n');
        var truncated = string.Join('\n', lines.Take(lines.Length - 2));
        Assert.False(DirectiveNet.TryParse(truncated, out _));
    }

    [Fact]
    public void TrainerLearnsALinearlySeparableBit()
    {
        var samples = new List<DirectiveSample>();
        for (var index = 0; index < 40; index++)
        {
            var features = new float[DirectiveFeatures.Length];
            var fire = index % 2 == 0;
            features[0] = fire ? 1f : -1f;
            samples.Add(new DirectiveSample(PlanActionKind.Gcd, BardDirectiveGroup.BarragePotion, fire, 1f, index, features));
        }

        var net = DirectiveTrainer.Fit(samples, epochs: 60);

        var positive = new float[DirectiveFeatures.Length];
        positive[0] = 1f;
        var negative = new float[DirectiveFeatures.Length];
        negative[0] = -1f;
        Assert.True(net.Decide(positive).Has(BardDirectiveGroup.BarragePotion));
        Assert.False(net.Decide(negative).Has(BardDirectiveGroup.BarragePotion));
    }

    [Fact]
    public void TrainerOnEmptySamplesReturnsZeroModel()
    {
        var net = DirectiveTrainer.Fit([], epochs: 10);

        Assert.Equal(DirectiveNet.Zero.WeightsCopy(), net.WeightsCopy());
        Assert.Equal(DirectiveNet.Zero.BiasCopy(), net.BiasCopy());
    }
}




