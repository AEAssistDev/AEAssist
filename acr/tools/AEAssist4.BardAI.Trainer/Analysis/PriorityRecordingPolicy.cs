using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 学习期的一个决策点：桶、车道、候选域的动作 id（去重、保序）与内层选中的动作。
/// 它不记状态快照：桶已经把这些压成了键。
/// </summary>
/// <param name="Bucket">当帧状态桶。</param>
/// <param name="IsGcd">是否 GCD 车道。</param>
/// <param name="AtMs">这一帧的时刻（报告里当样本时刻，不参与排序）。</param>
/// <param name="Candidates">候选域的动作 id（去重、保序）。</param>
/// <param name="SelectedActionId">内层选中的动作 id；内层没选（返回 false）时为 0。</param>
internal sealed record PriorityDecision(
    PriorityBucket Bucket,
    bool IsGcd,
    long AtMs,
    uint[] Candidates,
    uint SelectedActionId)
{
    /// <summary>内层是否给出了选择。</summary>
    public bool HasSelection => SelectedActionId != 0;
}

/// <summary>
/// 只观察不改行为的策略装饰器：学习期包在"当前表策略"外面，记下每一格的桶与候选域，选择结果原样透传。
/// 包一层之后决策序列必须与不包时逐位相同，否则每个提议的 Δ 都混进了记录器的效应。
/// </summary>
internal sealed class PriorityRecordingPolicy : IPolicyProvider
{
    private readonly IPolicyProvider _inner;
    private readonly List<PriorityDecision> _decisions;

    /// <param name="inner">真正的选择规则（当前表策略，内含贪心退路）。</param>
    /// <param name="decisions">记录落点（调用方持有，便于一次回放后立刻分析）。</param>
    public PriorityRecordingPolicy(IPolicyProvider inner, List<PriorityDecision> decisions)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _decisions = decisions ?? throw new ArgumentNullException(nameof(decisions));
    }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        var accepted = _inner.TrySelect(in state, candidates, lane, in weave, out choice);

        // 空域调用不是决策点：GCD 未就绪时宿主每帧都问一次，记进去只会把"热点桶"按帧率加权。
        if (candidates.Length == 0)
            return accepted;

        var ids = new List<uint>(candidates.Length);
        for (var index = 0; index < candidates.Length; index++)
        {
            var actionId = (uint)candidates[index].Action.ActionId;
            if (!ids.Contains(actionId))
                ids.Add(actionId);
        }

        _decisions.Add(new PriorityDecision(
            PriorityBucket.Of(in state),
            lane == PlanActionKind.Gcd,
            state.NowMs,
            [.. ids],
            accepted ? (uint)choice.Action.ActionId : 0u));
        return accepted;
    }
}
