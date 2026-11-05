extern alias bardai;
using AEAssist4.BardAI.Trainer;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.Simulation;
using Xunit;
using BardAction = bardai::AEAssist.ACR.BardAI.Ai.BardAction;
using BardActions = bardai::AEAssist.ACR.BardAI.Ai.BardActions;
using FflogsRow = AEAssist4.BardAI.Trainer.FflogsReferenceSequence.ActionRow;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>
/// P1 π₀ 行为克隆的确定性与标签门禁（计划 §6 P1）。
/// 手算小例子钉死标签窗口语义；同种子训练两次必须逐位一致；softmax NLL 的零权重解析值为 ln(掩码类数)。
/// </summary>
public sealed class LearnedPi0Tests
{
    /// <summary>同种子两次训练得到的权重与偏置逐位一致（位级比较，不用容差）。</summary>
    [Fact]
    public void SameSeedTrainingProducesBitwiseIdenticalWeights()
    {
        var points = SyntheticPoints(seed: 17UL, count: 96);
        var first = Pi0Trainer.Train(points, seed: 42UL, epochs: 2);
        var second = Pi0Trainer.Train(points, seed: 42UL, epochs: 2);

        AssertBitwiseEqual(first.Weights, second.Weights);
        AssertBitwiseEqual(first.Bias, second.Bias);
    }

    /// <summary>不同种子应当给出不同权重（否则种子没有进入训练，逐位一致是空话）。</summary>
    [Fact]
    public void DifferentSeedChangesWeights()
    {
        var points = SyntheticPoints(seed: 17UL, count: 96);
        var first = Pi0Trainer.Train(points, seed: 42UL, epochs: 2);
        var other = Pi0Trainer.Train(points, seed: 43UL, epochs: 2);

        Assert.NotEqual(BitsOf(first.Weights), BitsOf(other.Weights));
    }

    /// <summary>
    /// 标签手算例：GCD 在 t=1000，oGCD 在 t=1500 与 t=2400。
    /// N=1 窗口 (1000, 1700]：只含 1500 → 标签为 RagingStrikes；N=1 时 2400 不计。
    /// 把 oGCD 挪到 t=3100（窗外于 N=1、在 N=3 的 (1000, 3100] 内）：N=1 → NONE，N=3 → RagingStrikes。
    /// </summary>
    [Fact]
    public void OgcdLabelWindowMatchesHandComputedExample()
    {
        var gcd = Row(1000, "gcd", BardAction.BurstShot);
        var inWindow = Row(1500, "ogcd", BardAction.RagingStrikes);
        var outOfN1 = Row(2400, "ogcd", BardAction.BattleVoice);
        var sorted = new List<FflogsRow> { gcd, inWindow, outOfN1 };

        Assert.Equal((int)BardAction.RagingStrikes, Pi0Labels.OgcdLabelAt(sorted, 0, labelN: 1));
        Assert.Equal((int)BardAction.RagingStrikes, Pi0Labels.OgcdLabelAt(sorted, 0, labelN: 3));

        var late = Row(3100, "ogcd", BardAction.BattleVoice);
        var lateSorted = new List<FflogsRow> { gcd, late };
        Assert.Equal(Pi0Candidates.NoneIndex, Pi0Labels.OgcdLabelAt(lateSorted, 0, labelN: 1));
        Assert.Equal((int)BardAction.BattleVoice, Pi0Labels.OgcdLabelAt(lateSorted, 0, labelN: 3));
    }

    /// <summary>零权重、零偏置的模型对掩码内 k 个类的 NLL 恰为 ln k（解析值），且 argmax 取并列的小下标。</summary>
    [Fact]
    public void ZeroWeightNllIsLogOfMaskedClassCount()
    {
        var model = new Pi0Model(seed: 5UL);
        Array.Clear(model.Weights);
        Array.Clear(model.Bias);
        var x = new float[model.Features];
        ulong mask = Pi0Candidates.Bit(3) | Pi0Candidates.Bit(7) | Pi0Candidates.NoneBit;

        Assert.Equal(Math.Log(3), model.Nll(x, mask, label: 7), precision: 12);
        Assert.Equal(3, model.Argmax(x, mask));
    }

    private static FflogsRow Row(long t, string kind, BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        Assert.True(SimulatedActionSpecs.TryGetBardActionId(def.Key.Value, out var id));
        return new FflogsRow { T = t, Id = id, Kind = kind, Mapped = true, Name = def.Key.Value, Target = "self" };
    }

    private static List<Pi0DecisionPoint> SyntheticPoints(ulong seed, int count)
    {
        var rng = new LearnedScenarioRandom(seed);
        var points = new List<Pi0DecisionPoint>(count);
        for (var i = 0; i < count; i++)
        {
            var features = new float[Pi0Features.Count];
            for (var j = 0; j < features.Length; j++)
                features[j] = rng.Next(1000) / 1000f;
            var label = rng.Next(Pi0Candidates.ClassCount);
            ulong mask = Pi0Candidates.Bit(label) | Pi0Candidates.Bit(rng.Next(Pi0Candidates.ClassCount));
            points.Add(new Pi0DecisionPoint("synthetic", i, Pi0Lane.Ogcd, i * 100L, features, mask, label, false));
        }

        return points;
    }

    private static long[] BitsOf(double[] values)
    {
        var bits = new long[values.Length];
        for (var i = 0; i < values.Length; i++)
            bits[i] = BitConverter.DoubleToInt64Bits(values[i]);
        return bits;
    }

    private static void AssertBitwiseEqual(double[] expected, double[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        Assert.Equal(BitsOf(expected), BitsOf(actual));
    }
}
