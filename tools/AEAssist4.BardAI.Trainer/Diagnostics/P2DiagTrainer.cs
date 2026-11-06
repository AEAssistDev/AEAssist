using AEAssist4.BardAI.Trainer.Policy;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>诊断训练：与 P2-c 同配置（<see cref="LearnedPolicyTrainingConfig"/> 默认值，种子 <see cref="LearnedPolicyConstants.InitSeed"/>），仅按变体改特征与权重。</summary>
public static class P2DiagTrainer
{
    /// <summary>用变体训练一次，并给出训练/留出的开环读数。</summary>
    public static P2DiagTrainingRun Run(
        P2DiagVariant variant,
        IReadOnlyList<LearnedPolicySample> trainSamples,
        IReadOnlyList<LearnedPolicySample> heldSamples,
        LearnedPolicyCandidateVocabulary vocabulary)
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(vocabulary);
        var config = new LearnedPolicyTrainingConfig();
        var train = trainSamples.Select(variant.Apply).ToList();
        var held = heldSamples.Select(variant.Apply).ToList();
        var trained = LearnedPolicyTrainer.Train(train, vocabulary.Count, config);
        return new P2DiagTrainingRun(
            trained.Model,
            trained.EpochLoss.LastOrDefault(),
            LearnedPolicyMetrics.Evaluate(trained.Model, train),
            LearnedPolicyMetrics.Evaluate(trained.Model, held));
    }
}
