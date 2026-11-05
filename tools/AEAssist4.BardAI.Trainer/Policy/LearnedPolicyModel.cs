using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-c 线性 softmax 策略：score(k,s) = bias[k] + W[k]·f(s)，k 为全局候选词表下标，f(s) 为 <see cref="LearnedFeatureVector.FeatureCount"/>（55）维。
/// 参数量 = 词表大小 × 55 + 词表大小。每个状态只在其合法候选下标子集上做 softmax / argmax。
/// 初始化：W 为 (u − 0.5)·0.02 的确定性小值（<see cref="LearnedScenarioRandom"/>，同种子逐位一致），bias 为 0。
/// </summary>
public sealed class LearnedPolicyModel
{
    /// <summary>以候选数与种子初始化。</summary>
    public LearnedPolicyModel(int candidateCount, ulong seed)
    {
        if (candidateCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(candidateCount), candidateCount, "candidate vocabulary must be non-empty.");
        CandidateCount = candidateCount;
        Weights = new double[candidateCount * LearnedFeatureVector.FeatureCount];
        Bias = new double[candidateCount];
        var rng = new LearnedScenarioRandom(seed);
        for (var index = 0; index < Weights.Length; index++)
            Weights[index] = (rng.Next(1_000_000) / 1_000_000d - 0.5d) * 0.02d;
    }

    /// <summary>复制（不改原模型）。</summary>
    public LearnedPolicyModel(LearnedPolicyModel source)
    {
        ArgumentNullException.ThrowIfNull(source);
        CandidateCount = source.CandidateCount;
        Weights = (double[])source.Weights.Clone();
        Bias = (double[])source.Bias.Clone();
    }

    /// <summary>候选（类）数。</summary>
    public int CandidateCount { get; }

    /// <summary>特征维数。</summary>
    public int Features => LearnedFeatureVector.FeatureCount;

    /// <summary>参数总数（W + bias）。</summary>
    public int ParameterCount => Weights.Length + Bias.Length;

    /// <summary>权重 W，形状 [CandidateCount, Features]，行主序。</summary>
    public double[] Weights { get; }

    /// <summary>偏置，形状 [CandidateCount]。</summary>
    public double[] Bias { get; }

    /// <summary>候选 <paramref name="candidate"/> 在特征 <paramref name="x"/> 上的未归一化分数。</summary>
    public double Score(float[] x, int candidate)
    {
        var sum = Bias[candidate];
        var row = candidate * Features;
        for (var j = 0; j < Features; j++)
            sum += Weights[row + j] * x[j];
        return sum;
    }

    /// <summary>合法候选内 argmax（并列取列表中靠前者）；候选为空抛错。</summary>
    public int Argmax(float[] x, int[] candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Length == 0)
            throw new InvalidOperationException("empty candidate set");
        var best = candidates[0];
        var bestScore = double.NegativeInfinity;
        foreach (var candidate in candidates)
        {
            var score = Score(x, candidate);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>合法候选内 softmax 的标签负对数似然（自然对数，数值稳定写法）。</summary>
    public double Nll(float[] x, int[] candidates, int label)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (Array.IndexOf(candidates, label) < 0)
            throw new ArgumentException("label is not in the candidate set", nameof(label));
        var max = double.NegativeInfinity;
        foreach (var candidate in candidates)
            max = Math.Max(max, Score(x, candidate));
        var sum = 0d;
        foreach (var candidate in candidates)
            sum += Math.Exp(Score(x, candidate) - max);
        return Math.Log(sum) + max - Score(x, label);
    }
}
