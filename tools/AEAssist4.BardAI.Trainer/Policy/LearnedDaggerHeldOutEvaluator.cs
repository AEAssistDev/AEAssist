using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>闭环复评结果：逐副本读数与 R 分布摘要、违规合计、完赛数。</summary>
/// <param name="Replicas">逐副本读数。</param>
/// <param name="Ratio">R 的分布摘要（口径同 P2-c：bootstrap 中位数的 5% / 95% 分位）。</param>
/// <param name="ControlViolations">违规合计（应为 0）。</param>
/// <param name="Completed">完赛副本数（应为 parse 数）。</param>
public sealed record LearnedDaggerClosedLoopResult(
    IReadOnlyList<LearnedPolicyReplicaReading> Replicas,
    Pi0RatioSummary Ratio,
    int ControlViolations,
    int Completed);

/// <summary>闭环复评：对给定 parse 逐个跑 <see cref="LearnedPolicyClosedLoop.RunReplica"/>，汇总 R 与违规。与 P2-c 同一口径（BootstrapSeed / BootstrapResamples 同值）。</summary>
public static class LearnedDaggerHeldOutEvaluator
{
    /// <summary>闭环复评一组 parse。</summary>
    public static LearnedDaggerClosedLoopResult Evaluate(
        IReadOnlyList<FflogsReferenceSequence> parses,
        string set,
        LearnedPolicyModel model,
        LearnedPolicyCandidateVocabulary vocabulary)
    {
        ArgumentNullException.ThrowIfNull(parses);
        var replicas = new List<LearnedPolicyReplicaReading>(parses.Count);
        foreach (var parse in parses)
            replicas.Add(LearnedPolicyClosedLoop.RunReplica(parse, set, model, vocabulary));

        var ratios = replicas.Where(r => r.Error is null && !double.IsNaN(r.Ratio)).Select(r => r.Ratio).ToList();
        var ratio = Pi0Bootstrap.Summarize(ratios, LearnedPolicyConstants.BootstrapSeed, LearnedPolicyConstants.BootstrapResamples);
        var violations = replicas.Sum(r => r.ControlViolations);
        var completed = replicas.Count(r => r.Completed && r.Error is null);
        return new LearnedDaggerClosedLoopResult(replicas, ratio, violations, completed);
    }
}
