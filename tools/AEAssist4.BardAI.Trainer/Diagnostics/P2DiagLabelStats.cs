using AEAssist4.BardAI.Trainer.Pi0;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>Q2 标签质量统计：最优候选分布、参考占比、最优 regret 的中位与 p90。只读标签，不进训练。</summary>
public static class P2DiagLabelStats
{
    /// <summary>汇总一个集的标签（<paramref name="all"/> 为全部行，<paramref name="kept"/> 为括号保留行）。</summary>
    public static P2DiagLabelSummary Summarize(string set, IReadOnlyList<LearnedLabelRow> all, IReadOnlyList<LearnedLabelRow> kept)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(kept);
        var rows = all.Count;
        var referenceBest = all.Count(IsReferenceBest);
        var keptReference = kept.Count(IsReferenceBest);
        var kinds = all
            .GroupBy(r => r.Candidates[r.BestIndex].Kind)
            .OrderByDescending(g => g.Count())
            .Select(g => new P2DiagKindShare(g.Key.ToString(), g.Count(), rows == 0 ? 0d : (double)g.Count() / rows))
            .ToList();
        var bestRegret = all.Select(r => r.Regret[r.BestIndex]).ToList();
        var zero = bestRegret.Count(v => Math.Abs(v) <= 1e-12);
        return new P2DiagLabelSummary(
            set,
            rows,
            kept.Count,
            rows == 0 ? double.NaN : (double)referenceBest / rows,
            kept.Count == 0 ? double.NaN : (double)keptReference / kept.Count,
            kinds,
            P2DiagStats.Percentile(bestRegret, 0.5),
            P2DiagStats.Percentile(bestRegret, 0.9),
            rows == 0 ? double.NaN : (double)zero / rows);
    }

    /// <summary>行的最优候选是否为参考（Reference 类）。</summary>
    public static bool IsReferenceBest(LearnedLabelRow row) =>
        row.Candidates[row.BestIndex].Kind == LearnedCeilingCandidateKind.Reference;

    /// <summary>候选的可读标签：<c>Kind:动作名[@目标][+时机ms]</c>；动作不在表内时用 <c>id:</c> 前缀。</summary>
    public static string Label(LearnedLabelCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        string name;
        if (candidate.Kind == LearnedCeilingCandidateKind.None)
            name = "NONE";
        else if (Pi0Candidates.TryActionOf(candidate.ActionId, out var action))
            name = action.ToString();
        else
            name = "id:" + candidate.ActionId;
        var target = candidate.Target is null ? string.Empty : "@" + candidate.Target;
        var timing = candidate.TimingOffsetMs > 0 ? "+" + candidate.TimingOffsetMs + "ms" : string.Empty;
        return $"{candidate.Kind}:{name}{target}{timing}";
    }
}

