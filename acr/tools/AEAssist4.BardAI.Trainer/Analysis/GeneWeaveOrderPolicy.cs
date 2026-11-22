using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `weave-order` 基因的注入点：包住生产贪心，只在 oGCD 车道、且贪心已经选出一个属于"被覆盖族/动作"
/// 的候选时才改口，其余每一次都原样交给内层。
///
/// <para>
/// 与生产贪心的差别（报告「已知残留」里同样写明）：
/// <list type="bullet">
/// <item>只在 oGCD 车道生效，GCD 车道一个字节不动；</item>
/// <item>只在**贪心成功出手**后覆盖（贪心判收益 ≤ 0 不织时，本包装器照样不出手）；</item>
/// <item>偏好项必须收益为正；多条偏好项按 `收益降序 → 目录序` 取一条，与贪心的并列规则同一口径；</item>
/// <item>覆盖后不重新检查织入预算——候选域已经由 `GreedyCandidates` 按容量过滤过，这里只用同一份域。</item>
/// </list>
/// 它不改生产策略：只在 analyze 研究路径的 episode 装配里替换 `BardPolicyOptions.Policy`。
/// </para>
/// </summary>
internal sealed class GeneWeaveOrderPolicy : IPolicyProvider
{
    private readonly IPolicyProvider _inner;
    private readonly GeneWeaveOrder _gene;

    /// <summary>按参数造包装器。</summary>
    /// <param name="inner">内层策略（生产贪心）。</param>
    /// <param name="gene">先后偏好。</param>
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
