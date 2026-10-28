namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **按截止时刻搜索，并始终持有一个可交的 incumbent。**
///
/// <para>
/// 它与 <see cref="PlanValueInducedSearch"/> 的分工是刻意的：
/// </para>
/// <list type="bullet">
/// <item><description>`PlanValueInducedSearch` 按**节点数**停，用于离线对照与门禁读数；</description></item>
/// <item><description>本类型按**时间**停，用于线上每帧——实测节点数与耗时是**非线性**的
/// （20/60/200 节点 ⇒ 1.1/3.8/19.8 倍耗时），所以"还剩 3 毫秒"换不成节点数。</description></item>
/// </list>
/// <para>
/// <b>incumbent 的意义。</b> 到点必须停，但停下时**不能空手**：
/// 一个"到视界的完整方案"哪怕不是最好的，也比"没有方案"可用——
/// 前者能执行，后者只能退化成等待。所以搜索每次产出一个完整方案就立刻记下来，
/// 到点就把**目前最好的那个**交出去，并如实标注它是"有界的"。
/// </para>
/// <para>
/// **不许把 incumbent 说成最优。** 这是本仓反复禁止的形状，所以
/// <see cref="Result.StopReason"/> 必须随结果一起返回，
/// 而 `StopReason == Exhausted` 是唯一能当完整结论的档。
/// </para>
/// </summary>
public static class PlanDeadlineSearch
{
    /// <summary>一次按截止时刻搜索的结果。</summary>
    public readonly record struct Result(
        // incumbent 的分数；**一个完整方案都没找到**时为 `NaN`。
        float Score,
        // 展开的节点数。
        int ExpandedNodes,
        // 方案步数（0 = 没有可交的方案）。
        int StepCount,
        // 找到的方案（空 = 没有）。
        PlanStep[] Steps,
        // **为什么停**：这是"能不能当结论"的唯一依据。
        PlanSearchStopReason StopReason,
        // 用掉的微秒数。
        long ElapsedMicroseconds,
        // `true` = 交出的是**中途**最好的方案，而不是搜完的结论。
        bool IsIncumbent = false)
    {
        /// <summary>有没有可交的方案。</summary>
        public readonly bool HasPlan => StepCount > 0 && !float.IsNaN(Score);

        /// <summary>这个结果能不能被当作**完整**结论（只有穷尽时能）。</summary>
        public readonly bool IsComplete => StopReason.IsComplete();
    }

    /// <summary>没有可交方案。</summary>
    public static Result None(int expandedNodes, PlanSearchStopReason reason, long elapsedMicroseconds) =>
        new(float.NaN, expandedNodes, 0, [], reason, elapsedMicroseconds);

    /// <summary>
    /// **一条确定性的贪心下潜路径**，用来在搜索开始前就拿到一个可交的完整方案。
    ///
    /// <para>
    /// 它只做一件事：反复"选即时收益最好的动作，然后推进到下一个事件"，
    /// 直到到达视界或步数用尽。**不追求好，只追求完整**——
    /// 因为"没有方案"是不可执行的，"有一个次优方案"是可执行的。
    /// </para>
    /// <para>
    /// 为什么需要它：推进边的 f 天然低于动作边（推进不产生收益），
    /// 所以纯最佳优先搜索会在动作上耗光预算而走不到视界。
    /// 用一个明确的下潜保证"手里先有东西"，与"逐步把它改好"是两件可以分开的事。
    /// </para>
    /// </summary>
    internal static PlanStep[] GreedyDiveForSeed(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        int maxDepth,
        Span<PlanAction> candidateBuffer,
        in PlanDeadline deadline = default)
    {
        var steps = new List<PlanStep>(maxDepth);
        var state = start;

        // **按真实步数循环**：一轮可能加两步（动作 + 推进），所以不能用轮数当深度。
        while (steps.Count < maxDepth && state.NowMs < horizonMs)
        {
            // **下潜也必须能在预算用完时停下。** 否则它就是一段不可中断的最坏情况延迟：
            // 实测 h=1800 要 14.3ms，而一帧只有几毫秒。停下时手里已有部分轨迹，
            // 但那不是完整方案——所以返回空而不是把半条轨迹交出去。
            if (deadline.IsExpired)
                return [];
            var count = kernel.CandidateActions(state, candidateBuffer, out _);
            var bestReward = float.NegativeInfinity;
            var bestAction = default(PlanAction);
            var found = false;

            for (var index = 0; index < count; index++)
            {
                var action = candidateBuffer[index];

                // **必须先过 `IsLegal`，不能只看 `Apply` 成不成功。**
                // 重放器会先查 `IsLegal`；实测我漏了这一步，下潜产出的轨迹在第 13 步
                // 被重放拒绝（原因 "no charge left in the recast group"）——
                // 也就是说 `Apply` 对某些非法动作仍然会返回 true（它更宽松），
                // 而"能 Apply"不等于"合法"。候选域与合法性是两个判据，必须都过。
                if (!kernel.IsLegal(state, action, out _))
                    continue;

                if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                    continue;

                var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                if (float.IsNaN(reward))
                    continue;

                // 等待永远是最差的即时收益，但它让时间前进——只在没有别的选择时才用。
                if (!found || reward > bestReward)
                {
                    bestReward = reward;
                    bestAction = action;
                    found = true;
                }
            }

            // **先赚收益，但必须留够步数到达视界。**
            //
            // 两难是实测出来的：
            // - 只做动作不推进 ⇒ 时间停在原地，`maxDepth` 用完也到不了视界（`steps = 0`）；
            // - 一上来就"直接跳到视界" ⇒ 合法但分数 0，等于放弃收益。
            //
            // 正确的取舍是：**只有当剩余步数不足以"再做一轮动作+推进"时才直接跳**。
            // 一次"动作+推进"约覆盖 600ms，所以用剩余时间/步数粗估够不够；
            // 不够就直接推进到视界收工，够就继续赚。
            var remainingDepth = maxDepth - steps.Count;
            var reachableWithActions = remainingDepth >= 2;
            if (!reachableWithActions
                && kernel.AdvanceToNextEvent(state, horizonMs, out var directHop, out var directDue)
                && directHop.NowMs >= horizonMs)
            {
                steps.Add(PlanStep.Advance(directDue.DueAtMs));
                return steps.ToArray();
            }

            // 否则做一个正收益动作（若有）。
            if (found && bestReward > 0f && steps.Count < maxDepth)
            {
                if (!kernel.Apply(state, bestAction, out var applied, out _))
                    return [];

                steps.Add(PlanStep.FromAction(bestAction));
                state = applied;
            }

            // **然后必须推进。**
            //
            // 上一版把这两件事写成了 `continue` 互斥的两支，于是当动作一直有正收益时
            // 它连做 `maxDepth` 个动作、时间停在 0、始终到不了视界，最后返回空
            // （实测 `greedyDive steps=0`）。诗人动作全是瞬发，不推进就永远不走时间——
            // 所以"动作 → 推进"必须是**同一个迭代里的一对**，不能是二选一。
            if (state.NowMs >= horizonMs)
                break;

            // **优先用"等待"这个一等动作推进时间，而不是裸 Advance 步。**
            //
            // 实测对照：oracle 的最优轨迹是 `[动作, 等待, 动作, 等待, ...]`，
            // 只在最后有一个 `Advance to 12000`；而我的下潜是 `[动作, Advance, 动作, Advance, ...]`。
            // 后者**不可重放**：`PlanIndependentReplay` 对 Advance 步只做 `state.AdvanceTo(...)`，
            // 而它明确只"动时间与必然变化的剩余量"、**不结算被动事件**；
            // `AdvanceToNextEvent` 则会结算。于是同一个时刻（实测 3700）
            // 两条路径产出**不同的状态键**（1475… vs 2422…），第 13 步 `IsLegal` 就报
            // "no charge left in the recast group"。
            //
            // 用等待动作推进则没有这个问题：等待走 `Apply`，重放也走 `Apply`，两边同一套语义。
            var waitIndex = -1;
            for (var index = 0; index < count; index++)
            {
                if (candidateBuffer[index].IsWait)
                {
                    waitIndex = index;
                    break;
                }
            }

            if (steps.Count < maxDepth && waitIndex >= 0
                && kernel.IsLegal(state, candidateBuffer[waitIndex], out _)
                && kernel.Apply(state, candidateBuffer[waitIndex], out var waited, out _)
                && waited.NowMs > state.NowMs)
            {
                steps.Add(PlanStep.FromAction(candidateBuffer[waitIndex]));
                state = waited;
                continue;
            }

            // 没有等待可用时才退回裸 Advance（此时轨迹可能不可重放，调用方会用重放校验）。
            if (steps.Count < maxDepth
                && kernel.AdvanceToNextEvent(state, horizonMs, out var advanced, out var dueAt)
                && advanced.NowMs > state.NowMs)
            {
                steps.Add(PlanStep.Advance(dueAt.DueAtMs));
                state = advanced;
                continue;
            }

            // 连推进都做不到 ⇒ 这条路走不到视界。
            return [];
        }

        return state.NowMs >= horizonMs ? steps.ToArray() : [];
    }

    /// <summary>把一条轨迹重放出分数；重放失败为 `NaN`。</summary>
    internal static float ScoreOfSteps(
        IPlanningKernel kernel,
        in PlannerState start,
        PlanStep[] steps,
        long horizonMs) =>
        PlanIndependentReplay.TryReplay(kernel, start, steps, horizonMs, out var replay)
            ? replay.Score
            : float.NaN;

    /// <summary>
    /// 在 <paramref name="deadline"/> 之前，用 <c>f = accumulated + (V(state) − V(start))</c> 做最佳优先搜索，
    /// 并**始终**持有目前最好的完整方案。
    ///
    /// <para>
    /// 与 `PlanValueInducedSearch` 相同的三点要求：估值必须便宜（不能用 oracle）、
    /// `NaN` 估值排到队尾但不剪掉、推进也是一条边（诗人动作全瞬发）。
    /// 额外一条：**每展开一个节点都要问一次时间**，因为停下来的判据是时间而不是节点数。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核。</param>
    /// <param name="start">起点。</param>
    /// <param name="horizonMs">绝对视界。</param>
    /// <param name="deadline">截止预算（由 <see cref="PlanDeadline.After"/> 构造）。</param>
    /// <param name="maxDepth">最大步数（防止深度不收敛）。</param>
    /// <param name="valueOf">状态估值；`NaN` 表示估不出来。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    public static Result Run(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        in PlanDeadline deadline,
        int maxDepth,
        Func<PlannerState, long, float> valueOf,
        Span<PlanAction> candidateBuffer)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(valueOf);

        if (maxDepth <= 0 || candidateBuffer.IsEmpty)
            return None(0, PlanSearchStopReason.None, deadline.ElapsedMicroseconds);

        // **一开始就问时间**：零预算必须立刻返回，不能先跑一轮再说。
        if (deadline.IsExpired)
            return None(0, PlanSearchStopReason.Deadline, deadline.ElapsedMicroseconds);

        // **用堆而不是线性扫描前沿。** 旧实现在每轮扫一遍找最大 f，而每个节点新增约 34 个子节点
        // ⇒ 前沿指数增长 ⇒ O(n²)：实测 200 个节点 22ms，其中纯内核只占约 12ms。
        var frontier = new PlanFrontierHeap();
        frontier.Push(new PlanFrontierHeap.Entry(start, [], 0f, 0f));

        var baselineValue = valueOf(start, horizonMs);
        if (float.IsNaN(baselineValue))
            baselineValue = 0f;

        var expanded = 0;
        var incumbentScore = float.NaN;
        PlanStep[] incumbentSteps = [];
        var stopReason = PlanSearchStopReason.None;

        // ---- **先把 incumbent 拿到手，再谈改进。** ----
        //
        // 这是本轮最重要的修正。原设计里"推进边"是**唯一能到达视界的边**，
        // 但它的 f = accumulated + (V(advanced) − V(start))；而 V 是对同一批目标拟合出来的，
        // 在起点附近近似常数 ⇒ `f_advance ≈ accumulated`，而动作边是 `accumulated + reward`
        // ⇒ **推进边永远排在所有动作边之后**。
        //
        // 实测（FullCycle，V 退化成常数时）：`f_advance = 0.00`、最好的动作边 `f = 400.00`。
        // 于是搜索会一直做动作、永远不走那一步，60 个节点耗尽仍然 `steps = 0`。
        // 旧实现"能出方案"其实是**靠全局最深的平局处理侥幸**——换成堆以后那个侥幸消失，
        // 缺陷才露出来。所以这里不是"恢复侥幸"，而是**让到达视界成为第一优先级**：
        // 先用一次确定性的贪心下潜拿到一条完整方案，再让最佳优先去改进它。
        //
        // 这也正是 anytime 搜索该有的形状：**先有可交的，再求更好**。
        //
        // **但播种本身也要受预算约束。** 实测这个下潜不是免费的：
        // h=1800 时 14.3ms、h=12000 时 0.98ms（真实墙钟）。
        // 上一版在任何时间检查之前无条件跑完它，于是**预算 1us 也会付 1ms**，
        // 而返回的 `ElapsedMicroseconds` 只统计了循环、把播种的代价整个漏掉——
        // 报出去的数字是"2us"，实际花了 0.917ms。那是一个**超预算却报称没超**的实现，
        // 而"实时性"那一整行都建立在"报出来的耗时是真的"之上。
        //
        // 现在：**先看有没有预算，再决定要不要播种**；播种后立刻复核——
        // 若它自己就把预算用光了，就带着 incumbent 收工，并如实报 `Deadline`。
        if (deadline.HasBudget)
        {
            incumbentSteps = GreedyDiveForSeed(kernel, start, horizonMs, maxDepth, candidateBuffer, deadline);
            if (incumbentSteps.Length > 0)
            {
                incumbentScore = ScoreOfSteps(kernel, start, incumbentSteps, horizonMs);
                if (float.IsNaN(incumbentScore))
                    incumbentSteps = [];
            }
        }

        while (frontier.Count > 0)
        {
            // **每次展开前都查时间。** 到点就带着 incumbent 退出——
            // 这是本类型存在的全部理由：停下时手里有东西。
            if (deadline.IsExpired)
            {
                stopReason = PlanSearchStopReason.Deadline;
                break;
            }

            var node = frontier.Pop();
            expanded++;

            // 到视界：一个完整方案 ⇒ **立刻记成 incumbent**，不管后面还能不能更好。
            if (node.State.NowMs >= horizonMs)
            {
                if (float.IsNaN(incumbentScore) || node.Accumulated > incumbentScore)
                {
                    incumbentScore = node.Accumulated;
                    incumbentSteps = node.Steps;
                }

                continue;
            }

            if (node.Steps.Length >= maxDepth)
                continue;

            if (kernel.AdvanceToNextEvent(node.State, horizonMs, out var advanced, out var dueAt)
                && advanced.NowMs > node.State.NowMs)
            {
                var advanceSteps = new PlanStep[node.Steps.Length + 1];
                node.Steps.CopyTo(advanceSteps, 0);
                advanceSteps[^1] = PlanStep.Advance(dueAt.DueAtMs);

                var advancedRemaining = valueOf(advanced, horizonMs);
                var advancedScore = float.IsNaN(advancedRemaining)
                    ? node.Accumulated
                    : node.Accumulated + advancedRemaining;

                frontier.Push(new PlanFrontierHeap.Entry(advanced, advanceSteps, node.Accumulated, advancedScore));
            }

            var count = kernel.CandidateActions(node.State, candidateBuffer, out _);
            for (var index = 0; index < count; index++)
            {
                var action = candidateBuffer[index];
                if (!kernel.Apply(node.State, action, out var next, out var effectiveAtMs))
                    continue;

                var reward = kernel.RewardOfTransition(node.State, action, next, node.State.NowMs, effectiveAtMs);
                if (float.IsNaN(reward))
                    continue;

                var accumulated = node.Accumulated + reward;
                var remaining = valueOf(next, horizonMs);
                var score = float.IsNaN(remaining)
                    ? float.NaN
                    : accumulated + (remaining - baselineValue);

                var steps = new PlanStep[node.Steps.Length + 1];
                node.Steps.CopyTo(steps, 0);
                steps[^1] = PlanStep.FromAction(action);

                frontier.Push(new PlanFrontierHeap.Entry(next, steps, accumulated, score));
            }
        }

        // 循环自然结束（前沿空了）⇒ 搜索空间穷尽，这才是完整结论。
        if (stopReason == PlanSearchStopReason.None && frontier.Count == 0)
            stopReason = PlanSearchStopReason.Exhausted;

        var elapsed = deadline.ElapsedMicroseconds;
        if (incumbentSteps.Length == 0)
            return None(expanded, stopReason, elapsed);

        return new Result(
            Score: incumbentScore,
            ExpandedNodes: expanded,
            StepCount: incumbentSteps.Length,
            Steps: incumbentSteps,
            StopReason: stopReason,
            ElapsedMicroseconds: elapsed,
            // **只有非穷尽时才叫 incumbent**：穷尽时"目前最好"就是结论本身。
            IsIncumbent: stopReason != PlanSearchStopReason.Exhausted);
    }
}
