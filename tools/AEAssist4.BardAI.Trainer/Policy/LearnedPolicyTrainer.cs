using AEAssist4.BardAI.Trainer.Learned;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// P2-c 学习策略的小批量 Adam 训练（纯 C#，无 System.Random）。
/// 目标：regret 加权的 softmax 交叉熵（在状态的合法候选子集上）。批损失 = Σ w·CE / Σ w + L2·‖W‖²/2 的梯度项（L2 只作用于 W）。
/// 同种子、同样本顺序 → 参数逐位一致（初始化与打乱均由 <see cref="LearnedScenarioRandom"/> 出数，累加顺序固定）。
/// </summary>
public static class LearnedPolicyTrainer
{
    /// <summary>训练一个策略。<paramref name="candidateCount"/> 为词表大小。</summary>
    public static LearnedPolicyTrainingResult Train(
        IReadOnlyList<LearnedPolicySample> samples,
        int candidateCount,
        LearnedPolicyTrainingConfig config)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        if (samples.Count == 0)
            throw new ArgumentException("no training samples", nameof(samples));

        var model = new LearnedPolicyModel(candidateCount, config.Seed);
        var gradW = new double[model.Weights.Length];
        var gradB = new double[candidateCount];
        var adamW = new LearnedPolicyAdam(model.Weights.Length);
        var adamB = new LearnedPolicyAdam(candidateCount);
        var scores = new double[candidateCount];
        var order = new int[samples.Count];
        for (var i = 0; i < order.Length; i++)
            order[i] = i;
        var rng = new LearnedScenarioRandom(config.Seed ^ LearnedPolicyConstants.ShuffleSalt);
        var epochLoss = new List<double>(config.Epochs);

        for (var epoch = 0; epoch < config.Epochs; epoch++)
        {
            Shuffle(order, rng);
            var lossSum = 0d;
            var weightSum = 0d;
            for (var start = 0; start < order.Length; start += config.BatchSize)
            {
                var end = Math.Min(order.Length, start + config.BatchSize);
                Array.Clear(gradW);
                Array.Clear(gradB);
                var batchWeight = 0d;
                for (var k = start; k < end; k++)
                {
                    var sample = samples[order[k]];
                    var nll = Accumulate(model, sample, sample.Weight, scores, gradW, gradB);
                    batchWeight += sample.Weight;
                    lossSum += sample.Weight * nll;
                }

                weightSum += batchWeight;
                var scale = 1d / batchWeight;
                for (var i = 0; i < gradW.Length; i++)
                    gradW[i] = gradW[i] * scale + config.L2 * model.Weights[i];
                for (var c = 0; c < candidateCount; c++)
                    gradB[c] *= scale;
                adamW.Step(model.Weights, gradW, config.LearningRate);
                adamB.Step(model.Bias, gradB, config.LearningRate);
            }

            epochLoss.Add(lossSum / weightSum);
        }

        return new LearnedPolicyTrainingResult(model, epochLoss);
    }

    /// <summary>
    /// 单样本的梯度累加（已乘 <paramref name="weight"/>）：合法候选上 softmax，标签位 g = p − 1，其余 g = p；
    /// gradB[k] += w·g_k，gradW[k,j] += w·g_k·x_j。返回该样本的未加权 NLL（自然对数）。
    /// 未读指示样本中数值维为 0 时，其对应梯度为 0（由 x_j = 0 直接给出）。
    /// </summary>
    public static double Accumulate(
        LearnedPolicyModel model,
        LearnedPolicySample sample,
        double weight,
        double[] scores,
        double[] gradW,
        double[] gradB)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(sample);
        var x = sample.Features;
        var candidates = sample.Candidates;
        var max = double.NegativeInfinity;
        foreach (var candidate in candidates)
        {
            scores[candidate] = model.Score(x, candidate);
            max = Math.Max(max, scores[candidate]);
        }

        var sum = 0d;
        foreach (var candidate in candidates)
        {
            scores[candidate] = Math.Exp(scores[candidate] - max);
            sum += scores[candidate];
        }

        var nll = Math.Log(sum) - Math.Log(scores[sample.Label]);
        var features = model.Features;
        foreach (var candidate in candidates)
        {
            var g = scores[candidate] / sum - (candidate == sample.Label ? 1d : 0d);
            var wg = weight * g;
            gradB[candidate] += wg;
            var row = candidate * features;
            for (var j = 0; j < features; j++)
                gradW[row + j] += wg * x[j];
        }

        return nll;
    }

    // Fisher–Yates 洗牌，随机源为确定性 LearnedScenarioRandom。
    private static void Shuffle(int[] order, LearnedScenarioRandom rng)
    {
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
    }
}
