using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist4.BardAI.Trainer.Policy;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>对 ref-102 的 20 副本跑诊断闭环，汇总 R 分布（口径同 P2-c）与按动作的施放/威力合计（Q1）。</summary>
public static class P2DiagClosedLoopEvaluator
{
    /// <summary>评估一个训练结果在 ref-102 上的闭环。<paramref name="parses"/> 与 <paramref name="references"/> 按下标一一对应。</summary>
    public static P2DiagVariantResult Evaluate(
        P2DiagVariant variant,
        P2DiagTrainingRun training,
        LearnedPolicyCandidateVocabulary vocabulary,
        IReadOnlyList<FflogsReferenceSequence> parses,
        IReadOnlyList<P2DiagReferenceParse> references)
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(training);
        ArgumentNullException.ThrowIfNull(parses);
        ArgumentNullException.ThrowIfNull(references);
        if (parses.Count != references.Count)
            throw new ArgumentException("parses and references must be aligned", nameof(references));

        var replicas = new List<LearnedPolicyReplicaReading>(parses.Count);
        var policyCasts = new Dictionary<BardAction, int>();
        var policyBySource = new Dictionary<uint, double>();
        var refCasts = new Dictionary<BardAction, int>();
        var refBySource = new Dictionary<uint, double>();
        long worldSubmissions = 0;
        long hostDecisions = 0;
        for (var i = 0; i < parses.Count; i++)
        {
            var result = P2DiagReplicaRunner.Run(parses[i], references[i], training.Model, vocabulary, variant.MaskDims.ToArray());
            replicas.Add(result.Reading);
            worldSubmissions += result.WorldSubmissions;
            hostDecisions += result.HostDecisions;
            foreach (var (action, count) in result.PolicyCasts)
                policyCasts[action] = policyCasts.GetValueOrDefault(action) + count;
            foreach (var (source, potency) in result.PolicyPotencyBySource)
                policyBySource[source] = policyBySource.GetValueOrDefault(source) + potency;

            foreach (var (action, count) in references[i].RefCasts)
                refCasts[action] = refCasts.GetValueOrDefault(action) + count;
            foreach (var (source, potency) in references[i].ReferenceBySource)
                refBySource[source] = refBySource.GetValueOrDefault(source) + potency;
        }

        var ratios = replicas.Where(r => r.Error is null && !double.IsNaN(r.Ratio)).Select(r => r.Ratio).ToList();
        var ratio = Pi0Bootstrap.Summarize(ratios, LearnedPolicyConstants.BootstrapSeed, LearnedPolicyConstants.BootstrapResamples);
        var violations = replicas.Sum(r => r.ControlViolations);
        var completed = replicas.Count(r => r.Completed && r.Error is null);
        var heldMetrics = training.HeldMetrics ?? new LearnedPolicyMetrics(0, double.NaN, double.NaN);

        return new P2DiagVariantResult(
            variant.Name,
            variant.Description,
            variant.MaskDims,
            variant.UniformWeight,
            training.FinalLoss,
            training.TrainMetrics,
            heldMetrics,
            ratio,
            replicas,
            violations,
            completed,
            P2DiagActionTable.Build(refCasts, policyCasts, refBySource, policyBySource),
            worldSubmissions,
            hostDecisions);
    }
}

