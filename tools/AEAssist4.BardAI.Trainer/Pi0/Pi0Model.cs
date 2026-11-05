using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 线性 softmax 策略：score(a,s) = bias[a] + W[a]·f(s)，类 = 28 个 BardAction + NONE（共 29 类），
/// 特征 f(s) 维数 = <see cref="Pi0Features.Count"/>（59）。参数量 = 29·59 + 29 = 1740。
/// 掩码外的类不参与 softmax 与 argmax。权重以 double 存放，按类行主序。
/// </summary>
public sealed class Pi0Model
{
    /// <summary>类数（含 NONE）。</summary>
    public int Classes => Pi0Candidates.ClassCount;

    /// <summary>特征维数。</summary>
    public int Features => Pi0Features.Count;

    /// <summary>参数总数（W + bias）。</summary>
    public int ParameterCount => Classes * Features + Classes;

    /// <summary>权重 W，形状 [Classes, Features]，行主序。</summary>
    public double[] Weights { get; }

    /// <summary>偏置，形状 [Classes]。</summary>
    public double[] Bias { get; }

    /// <summary>以 seed 初始化：W 为 (u-0.5)·0.02 的均匀小值（LearnedScenarioRandom，确定性），bias 为 0。</summary>
    public Pi0Model(ulong seed)
    {
        Weights = new double[Classes * Features];
        Bias = new double[Classes];
        var rng = new LearnedScenarioRandom(seed);
        for (var index = 0; index < Weights.Length; index++)
            Weights[index] = (rng.Next(1_000_000) / 1_000_000d - 0.5d) * 0.02d;
    }

    /// <summary>复制（用于不改原模型的评估）。</summary>
    public Pi0Model(Pi0Model source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Weights = (double[])source.Weights.Clone();
        Bias = (double[])source.Bias.Clone();
    }

    /// <summary>类 <paramref name="c"/> 在特征 <paramref name="x"/> 上的未归一化分数。</summary>
    public double Score(float[] x, int c)
    {
        var sum = Bias[c];
        var row = c * Features;
        for (var j = 0; j < Features; j++)
            sum += Weights[row + j] * x[j];
        return sum;
    }

    /// <summary>掩码内 argmax（并列取下标小者）；掩码为 0 抛错。</summary>
    public int Argmax(float[] x, ulong mask)
    {
        if (mask == 0)
            throw new InvalidOperationException("empty candidate mask");
        var best = -1;
        var bestScore = double.NegativeInfinity;
        for (var c = 0; c < Classes; c++)
        {
            if ((mask & (1UL << c)) == 0)
                continue;
            var score = Score(x, c);
            if (score > bestScore)
            {
                bestScore = score;
                best = c;
            }
        }

        return best;
    }

    /// <summary>掩码内 softmax 的标签负对数似然（自然对数）。</summary>
    public double Nll(float[] x, ulong mask, int label)
    {
        if ((mask & (1UL << label)) == 0)
            throw new ArgumentException("label is not in the candidate mask", nameof(label));
        var max = double.NegativeInfinity;
        for (var c = 0; c < Classes; c++)
        {
            if ((mask & (1UL << c)) != 0)
                max = Math.Max(max, Score(x, c));
        }

        var sum = 0d;
        for (var c = 0; c < Classes; c++)
        {
            if ((mask & (1UL << c)) != 0)
                sum += Math.Exp(Score(x, c) - max);
        }

        return -(Score(x, label) - max - Math.Log(sum));
    }
}
