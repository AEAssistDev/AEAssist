namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **贪心参照求解器**：每一步只挑"当期奖励最高"的动作，不做任何前瞻。
///
/// <para>
/// 它存在的理由是 gap 的分母。契约要求"只用 oracle 找到最优"这句话没有信息，
/// 必须有一个**实际会被部署的求解器**与它对比，才知道差距是 0 还是 30%
/// （<see cref="IPlanReferenceSolver"/> 的文档原话）。
/// 而在 P2 结束时，全仓的 <see cref="IPlanReferenceSolver"/> 实现**只在测试里**
/// （`SingleActionReferenceSolver` / `GreedyReferenceSolver`）——于是
/// `PlanOracle.Compare` 这条对账在生产上从未跑过。
/// </para>
/// <para>
/// <b>为什么选贪心而不是束搜索</b>：参照点的作用是"下界"。它要
/// ① 简单到结果可解释（差距大时能直接说"因为贪心看不见下一步"）；
/// ② 足够快，能在**同一批起点**上跑很多次（P3 的跨周期高预算对账需要这个）。
/// 束搜索是"我们真正在用的"，把它当参照点会得到一个偏小的 gap，
/// 而那个数会掩盖 oracle 的真实优势。
/// </para>
/// <para>
/// <b>三态纪律</b>：本实现**永不**返回 <see cref="PlanResultStatus.Infeasible"/>。
/// 找不到方案时返回 <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>
/// ——"我没找到"不是"不存在"，而后者是只有 oracle 有资格说的话。
/// </para>
/// <para>
/// <b>它与 oracle 共用同一个域</b>（<see cref="IPlanningKernel.CandidateActions"/>），
/// 否则 gap 比的就不是求解能力，而是"谁看到更多动作"。这一点由
/// <see cref="PlanOracle.Compare"/> 的既有契约保证（它把同一个 kernel 传给两边）。
/// </para>
/// </summary>
public sealed class PlanGreedyReferenceSolver : IPlanReferenceSolver
{
    /// <summary>共享实例（无状态，可安全复用）。</summary>
    public static PlanGreedyReferenceSolver Instance { get; } = new();

    /// <inheritdoc />
    public PlanResult Solve(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        PlanOracleLimits limits)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        limits.Validate();

        var state = start;
        var steps = new List<PlanStep>();
        var cumulative = 0f;
        var expanded = 0;
        var maxDepth = 0;

        // 候选缓冲只开一次：这条路径每帧可能被跑很多次，逐节点分配会把它变成分配热点。
        var candidates = new PlanAction[PlanCapacity.CandidateActions];

        while (steps.Count < limits.MaxActions)
        {
            if (kernel.IsTerminal(state, horizonMs))
                break;

            var count = kernel.CandidateActions(state, candidates, out var domainTruncated);

            // 域被截断 ⇒ "我没看到全部候选"。按三态纪律返回预算耗尽，不报不可行。
            if (domainTruncated)
                return Budget(steps, cumulative, expanded, maxDepth, limits, start, horizonMs);

            var bestIndex = -1;
            var bestScore = float.NegativeInfinity;
            var bestNext = state;
            var bestFromMs = state.NowMs;
            var bestToMs = state.NowMs;

            for (var index = 0; index < count; index++)
            {
                expanded++;
                if (expanded > limits.NodeBudget)
                    return Budget(steps, cumulative, expanded, maxDepth, limits, start, horizonMs);

                var action = candidates[index];
                if (!kernel.IsLegal(state, action, out _))
                    continue;

                if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                    continue;

                // 推进到那个动作的生效时刻之后：与 oracle 用同一条奖励口径
                // （`RewardOfTransition` 的区间是 [from, to)）。
                var fromMs = state.NowMs;
                var toMs = effectiveAtMs > fromMs ? effectiveAtMs : next.NowMs;
                if (toMs <= fromMs)
                    continue;

                var reward = kernel.RewardOfTransition(state, action, next, fromMs, toMs);
                if (float.IsNaN(reward))
                    continue;

                // **平手时优先非等待。**
                //
                // 等待只是推进时间、不产生任何效果；收益相同时让它盖过真实动作，
                // 会让贪心"什么都不做"——而那在 gap 上表现为"参照点极差"，
                // 掩盖了它其实是平手处理错了。这条与测试里那份 `GreedyPairSolver`
                // 的口径一致（同一个基线不能有两套平手规则）。
                //
                // 先判"还没有候选"再判胜出：`bestIndex < 0` 时**不能**读
                // `candidates[bestIndex]`（越界），所以两种情形必须分开写。
                if (bestIndex < 0)
                {
                    Accept();
                    continue;
                }

                if (reward > bestScore || (reward == bestScore && candidates[bestIndex].IsWait && !action.IsWait))
                    Accept();

                continue;

                void Accept()
                {
                    bestScore = reward;
                    bestIndex = index;
                    bestNext = next;
                    bestFromMs = fromMs;
                    bestToMs = toMs;
                }
            }

            if (bestIndex < 0)
                break;

            steps.Add(PlanStep.FromAction(candidates[bestIndex]));
            cumulative += bestScore;
            state = bestNext;
            maxDepth = steps.Count;

            // 贪心不推进时间就不会前进：那会让循环永远转下去。
            if (bestToMs <= bestFromMs)
                break;
        }

        // 视界末端补偿：与 oracle 用同一份口径（`Score = 区间收益 + V(末端)`）。
        var terminalValue = kernel.EstimateTerminalValue(state, horizonMs);
        var horizonScore = kernel.HorizonScore(state, horizonMs);
        var reward2 = new PlanRewardBreakdown(
            cumulative,
            horizonScore,
            terminalValue,
            kernel.EstimateReturnToGo(state, horizonMs));

        var statistics = new PlanSearchStatistics(
            ExpandedNodes: expanded,
            NodeBudget: limits.NodeBudget,
            BudgetReached: false,
            DepthLimit: limits.MaxActions,
            MaxDepthReached: maxDepth);

        return PlanResult.Feasible(steps.ToArray(), reward2, statistics, optimalityProven: false);
    }

    private static PlanResult Budget(
        List<PlanStep> steps,
        float cumulative,
        int expanded,
        int maxDepth,
        PlanOracleLimits limits,
        in PlannerState start,
        long horizonMs)
    {
        _ = steps;
        _ = cumulative;
        _ = start;
        _ = horizonMs;

        // 预算耗尽但**已经攒出的那几步仍然是真实收益**——不过契约把"预算耗尽"定义成
        // "没找到方案"，所以这里不返回部分解（那会让 gap 把"半条路"当"一条路"）。
        var statistics = new PlanSearchStatistics(
            ExpandedNodes: expanded,
            NodeBudget: limits.NodeBudget,
            BudgetReached: true,
            DepthLimit: limits.MaxActions,
            MaxDepthReached: maxDepth);

        return PlanResult.BudgetExhausted(statistics);
    }
}
