using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `weave-order` 基因的注入点：包住生产贪心，只在 oGCD 车道、且贪心已选出属于「被覆盖族/动作」的候选时改口，
/// 其余原样交给内层。偏好项必须收益为正，多条按 `收益降序 → 目录序` 取一条；候选域与织入预算沿用内层，
/// 覆盖后不再重查。只用于 analyze 研究路径（替换 `BardPolicyOptions.Policy`），不改生产策略。
/// </summary>
internal sealed class GeneWeaveOrderPolicy : IPolicyProvider
{
    private readonly IPolicyProvider _inner;
    private readonly GeneWeaveOrder _gene;

    public GeneWeaveOrderPolicy(IPolicyProvider inner, GeneWeaveOrder gene)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _gene = gene;
    }

    /// <summary>oGCD 车道递进来的决策点个数（诊断读数）。</summary>
    public int OgcdDecisions { get; private set; }

    /// <summary>其中真的改口的次数。</summary>
    public int Applied { get; private set; }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        if (!_inner.TrySelect(in state, candidates, lane, in weave, out choice))
            return false;
        if (lane != PlanActionKind.Ogcd)
            return true;

        OgcdDecisions++;
        if (!_gene.MatchesOver(in choice))
            return true;

        var best = -1;
        for (var at = 0; at < candidates.Length; at++)
        {
            var candidate = candidates[at];
            if (!_gene.IsPreferred(in candidate) || candidate.Gain <= 0f)
                continue;
            if (best < 0
                || candidate.Gain > candidates[best].Gain
                || (candidate.Gain == candidates[best].Gain && candidate.Ordinal < candidates[best].Ordinal))
                best = at;
        }

        if (best < 0)
            return true;

        choice = candidates[best];
        Applied++;
        return true;
    }
}
