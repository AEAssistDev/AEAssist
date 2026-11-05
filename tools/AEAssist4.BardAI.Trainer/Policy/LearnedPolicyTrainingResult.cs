namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>训练结果：模型与每轮的加权平均 CE（按 Σw 归一）。</summary>
/// <param name="Model">训练后的策略。</param>
/// <param name="EpochLoss">每轮的 regret 加权平均 NLL。</param>
public sealed record LearnedPolicyTrainingResult(LearnedPolicyModel Model, IReadOnlyList<double> EpochLoss);

/// <summary>策略在一组样本上的读数：样本数、top-1（合法候选内 argmax 命中标签）、未加权平均 NLL。只是读数，不是验收。</summary>
/// <param name="Count">样本数。</param>
/// <param name="Top1">top-1 命中率。</param>
/// <param name="MeanNll">未加权平均 NLL。</param>
public sealed record LearnedPolicyMetrics(int Count, double Top1, double MeanNll)
{
    /// <summary>在样本集上评估。</summary>
    public static LearnedPolicyMetrics Evaluate(LearnedPolicyModel model, IReadOnlyList<LearnedPolicySample> samples)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0)
            return new LearnedPolicyMetrics(0, double.NaN, double.NaN);
        var hits = 0;
        var nll = 0d;
        foreach (var sample in samples)
        {
            if (model.Argmax(sample.Features, sample.Candidates) == sample.Label)
                hits++;
            nll += model.Nll(sample.Features, sample.Candidates, sample.Label);
        }

        return new LearnedPolicyMetrics(samples.Count, hits / (double)samples.Count, nll / samples.Count);
    }
}
