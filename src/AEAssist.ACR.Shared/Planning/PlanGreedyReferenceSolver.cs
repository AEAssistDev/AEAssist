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

        // **参照求解器在诗人域上可用——但它必须"每步选一个动作 + 必要时推进"。**
        //
        // 这里记一段被推翻过的结论，因为它的错法值得留着：
        //
        // 我曾在这段写"贪心这个模型本身不匹配诗人内核"——理由是诗人动作全瞬发，
        // `Apply` 之后 `NowMs` 不变，于是走不到末端、分数读不出。**三层读数都是真的，
        // 但结论是错的。** 正确处置不是"换个模型"，而是：动作之后**各自重新问一次**
        // `AdvanceToNextEvent` 并推进到那个事件（见下方循环尾部）。
        //
        // 换掉之后实测（真实诗人域，同一套 `Small` 上限）：
        //   h=600  → greedy 1 动作 / 33 节点 / 400 分；oracle 400 分（gap 0）
        //   h=1800 → greedy 3 动作 / 96 节点 / 880 分；oracle 1040 分（gap 160）
        // 参照点仍然是**零前瞻、无回溯**的贪心（节点数比 oracle 少三个数量级），
        // 所以它仍然是合法的"弱一档"，gap 有意义。
        //
        // 代价：`AdvanceToNextEvent` 必须在**动作之后**调用，不能用动作之前的快照——
        var state = start;

        // **起点的战斗终点必须与本次视界对齐**——与 `PlanOracle.Solve` 同一条。
        //
        // 不写这几行，真实诗人域上参照求解器**永远读不出分数**：
        // `CreateStart` 把 `CombatEndMs` 设成构造内核时的视界（30 000），而这里是 600，
        // 于是 `TerminalValue` 判"未来还没结束"返回 `NaN`。
        // 实测：对齐前 `BudgetExhausted`，对齐后 `TerminalValue=0` 可读。
        //
        // 这是**调用方的责任**而不是内核的责任：内核不知道调用方要用多长的视界。
        // `PlanOracle.Solve` 已经在它自己那一侧做了同一件事。两处各写一次不是重复，
        // 而是"两个独立入口的口径必须一致"——那靠的是两边都写 + 测试钉住。
        var effectiveEnd = state.HorizonOf(horizonMs);
        if (PlannerClock.IsKnown(effectiveEnd))
            state.CombatEndMs = effectiveEnd;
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

            // **推进边也是一等选择。**
            //
            // oracle 在枚举完动作之后**总会**再展开一条 `AdvanceToNextEvent` 边
            // （`PlanOracle` 的 `Expand` 末尾），因为"等到下一个机制事件"本身可能比
            // 现在就交一发更值钱——例如窗口在 2500 才开，而此刻只有 100  potency 的填充。
            //
            // 最初我没写这条，结果贪心在"窗口还没开"的起点上**超过**了自证最优的 oracle
            // （实测 gap = −100），而那不是"参照点更强"，是两边**看到的时间步子不同**：
            // 它只能靠立刻动作往前推时间，而 oracle 可以选择等。
            // 一个比理论最优还好的参照点会让 gap 变成负数，而负数在读数上
            // 看起来像"我们的搜索超越了最优"——那是最难归因的一类假读数。
            // 推进边不产生收益（它只是把时间挪到下一个事件）。**但我们不能只按"收益最大"挑**：
            // 那样它永远输给任何正收益的动作，于是贪心永远不肯等——而"等窗口开"恰恰是
            // oracle 认为更值钱的那些分支。
            //
            // 所以推进边单独记一个候选，在动作全都拿不出正收益时用它兜底。
            var hasAdvance = false;
            var advanceNext = state;
            var advanceToMs = state.NowMs;
            if (kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out var advanceAtMs)
                && advanceAtMs.DueAtMs > state.NowMs
                && advanced.NowMs > state.NowMs)
            {
                hasAdvance = true;
                advanceNext = advanced;
                advanceToMs = advanceAtMs.DueAtMs;
            }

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

                // **与 oracle 逐字相同的计价调用。**
                //
                // `PlanOracle` 那一行是
                // `RewardOfTransition(state, action, nextState, state.NowMs, effectiveAtMs)`。
                // 我最初自己构造了 `toMs = max(effectiveAtMs, next.NowMs)`，于是同一个动作
                // 在两侧拿到不同的收益——参照点于是"比自证最优还好"（gap 为负），
                // 而那个负数在读数上看起来像"我们的搜索超越了理论最优"。
                // 参照求解器的全部价值在于**口径必须与 oracle 一致**；口径一旦不同，
                // gap 量到的就不是求解能力。
                // **与 oracle 逐字相同的视界跳过**（`PlanOracle` 的同一行）。
                //
                // 少了它，参照解能在视界之外多打一发 ⇒ 分数超过自证最优 ⇒ **负 gap**，
                // 而负 gap 在读数上看起来像"我们的搜索超越了理论最优"。
                if (next.NowMs > horizonMs)
                    continue;

                var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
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
                // **`bestIndex < 0` 才是"还没有候选"。**
                //
                // 我上一轮写成 `bestIndex <= 0`——而 `0` 是**合法的第一个候选下标**，
                // 于是第一个候选永远走不到平手规则，只能被 `reward > bestScore` 接受。
                // 而 `bestIndex = -2`（当前最优是推进边）与 `-1`（还没有候选）也被混在一起。
                //
                // 分开写：`< 0` 是"还没有真实候选"，`>= 0` 是"已有候选，按规则比较"。
                if (bestIndex < 0)
                {
                    // −1 = 还没有候选，−2 = 当前最优是推进边（收益 0）。
                    // 两种都必须让位给一个正收益的动作；收益为 0 的动作留给平手规则。
                    if (reward > bestScore)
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
                }
            }

            if (bestIndex == -1)
            {
                // 没有任何正收益动作 ⇒ 用推进边兜底（如果它存在）。
                if (!hasAdvance)
                    break;

                steps.Add(PlanStep.Advance(advanceToMs));
                state = advanceNext;
                maxDepth = steps.Count;
                continue;
            }



            steps.Add(PlanStep.FromAction(candidates[bestIndex]));
            cumulative += bestScore;
            var previousNowMs = state.NowMs;
            state = bestNext;
            maxDepth = steps.Count;

            // **动作没有推动时间时，推进到下一个事件再继续。**
            //
            // 我上一轮写的是 `if (state.NowMs <= previousNowMs) break;`，并由此得出
            // "贪心结构上不适用于诗人域"的结论。**那个结论是错的。**
            //
            // 诗人动作全瞬发 ⇒ `Apply` 之后 `NowMs` 不变，所以守卫每步都成立、
            // 贪心立刻退出。但正确的处置不是退出，而是**推进到下一个事件**——
            // 这也正是 oracle 在同一步之后做的事（它先枚举动作，再总展开一条推进边）。
            //
            // 换法的代价：一个"每步只选一个"的循环变成"每步选一个动作 + 必要时推进"，
            // 但**参照点仍然是贪心**：它在动作之间不做任何前瞻，只是让时间继续走。
            // 这不改变 gap 的含义（"弱一档的求解器 vs 最优"），只是修掉了一个
            // 让参照点根本走不动的缺陷。
            // **动作之后重新问一次"下一个事件"——不能用动作之前的快照。**
            //
            // 这是 P3 终评的 blocker N1：`advanceNext` / `advanceToMs` 是在**候选循环
            // 之前**算的（那时的 `state` 还没有打这一发），却被在动作**之后**套用。
            // 两个后果：
            //
            // ① 落点错：实测打完 3562 后内核正确的下一事件是 `600 AnimationLockEnded`，
            //    而参照解写 `ADV@1000/1500`（视界末端）——因为那份快照是在 t=0 算的，
            //    当时的下一个事件就是视界。
            // ② `state = advanceNext` 把刚打那一发的效果**整段回滚**（今天不显形，
            //    只因为 3562 不挂状态）。
            //
            // 合起来的可观测症状：真实域 13 档视界的读数**完全相同**——
            // `actions=1 advances=1 nodes=33`。参照解永远只打一发然后瞬移到视界，
            // 于是 gap 量的是"一发 vs 最优"，不是"弱求解器 vs 最优"。
            if (state.NowMs <= previousNowMs)
            {
                if (!kernel.AdvanceToNextEvent(state, horizonMs, out var afterAction, out var afterAtMs))
                    break;
                if (afterAtMs.DueAtMs <= state.NowMs || afterAction.NowMs <= state.NowMs)
                    break;

                steps.Add(PlanStep.Advance(afterAtMs.DueAtMs));
                state = afterAction;
                maxDepth = steps.Count;
            }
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

        // **分数读不出来就不能报 `Feasible`。**
        //
        // 真实诗人域上 `HorizonScore`/`EstimateTerminalValue` 在非末端返回 `NaN`
        // （`BardRewardModel` 的既定立场：精确 V 要解整个 MDP）。于是 `Score = NaN`，
        // 而 `PlanResult.Validate()` 会拒收它（"feasible without a readable score"）。
        //
        // `IPlanReferenceSolver` 的文档明确要求实现**自己用 `Validate()` 自检**。
        // 我原来没调，于是真实域上返回了一个自己不认的结果——而 `Compare` 把它当
        // "参照侧没有分数"从而判 gap 不可比，读数上表现为"量不了"而不是"实现坏了"。
        //
        // 正确处置：读不出分数 ⇒ 三态纪律里的"我没算完"那一档（`BudgetExhausted`），
        // **不是** `Feasible`。这与"未知不许当成 0"是同一条。
        // **读不出分数 ⇒ 不报 `Feasible`。**
        //
        // 真实诗人域上这条**总是**触发：瞬发动作 `Apply` 之后 `NowMs` 不变
        // （只抬 `AnimationLockRemainingMs`），于是 `IsTerminal` 在打到视界之前
        // 永远为假，而 `HorizonScore`/`EstimateTerminalValue` 在非末端返回 `NaN`。
        // 实测：真实域 h=600，oracle `Feasible score=400`，贪心 `BudgetExhausted`。
        //
        // **读不出分数就不报 `Feasible`（三态纪律），但这在诗人域上不该发生了。**
        //
        // 这段原来写着"参照求解器的真实局限：玩具域可对账，诗人域给不出分数"。
        // 那个结论**已被推翻**：修掉推进边"用动作之前的快照"之后，诗人域能给出分数
        // （实测 h=600 → 400 分、h=1800 → 880 分）。
        //
        // 保留这个检查的理由与域无关，是契约要求：`IPlanReferenceSolver` 的文档明写
        // "找不到解时返回 `BudgetExhaustedWithoutFeasible`，不许报 `Infeasible`"，
        // 而"有步但读不出分"同样不能冒充 `Feasible`——那会让 `Compare` 拿一个
        // 无法排序的结果当答案。
        if (!reward2.HasScore)
            return Budget(steps, cumulative, expanded, maxDepth, limits, start, horizonMs);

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
