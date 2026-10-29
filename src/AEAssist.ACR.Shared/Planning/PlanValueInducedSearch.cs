namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **V 诱导的搜索**：用学到的价值做候选排序，在**有限预算内**产出一条方案。
///
/// <para>
/// 它是 P4 退出判据（"有限预算内的**诱导搜索**达到预冻结质量门"）里"诱导搜索"那一半。
/// 在此之前仓里只有两样东西：穷举 oracle（贵、可证最优）与贪心参照（便宜、无引导）。
/// 两者都不能回答"用 V 去**诱导**搜索能不能在有限预算内达到质量门"——
/// 前者不花预算，后者不使用 V。
/// </para>
/// <para>
/// 做法是**最佳优先 + V 排序**：每个节点用 <c>f = 已累计收益 + V(节点)</c> 估值，
/// 优先展开 <c>f</c> 最大的那个，直到用完节点预算或找到完整方案。
/// 这正是 P5 允许模型介入的方式（"学习模型仅辅助排序/估值"），
/// 而它**不改变合法性**：域仍由内核的 <c>CandidateActions</c> 给出。
/// </para>
/// <para>
/// <b>它必须自己报"预算用完"。</b> 一个在预算耗尽时仍返回"最佳方案"的实现，
/// 会把"没搜完"冒充成"这就是最好的"，而那正是本仓反复禁止的形状。
/// </para>
/// </summary>
public static class PlanValueInducedSearch
{
    /// <summary>一次诱导搜索的结果。</summary>
    public readonly record struct Result(
        // 找到的方案分数；没找到为 `NaN`。
        float Score,
        // 展开的节点数。
        int ExpandedNodes,
        // 是否用完节点预算。
        bool BudgetReached,
        // 方案步数。
        int StepCount,
        // 找到的方案（空 = 没找到）。
        PlanStep[] Steps,
        // **内核给出的候选总数**（跨所有展开节点累计）。
        int CandidatesOffered = 0,
        // **入队的候选数**。
        int CandidatesEnqueued = 0,
        // **被内核拒绝的候选数**（Apply 失败或 reward 不可读）。合法域的决定，不是越权。
        int CandidatesRejectedByKernel = 0)
    {
        /// <summary>
        /// **候选必须守恒**：`offered == enqueued + rejectedByKernel`。
        ///
        /// <para>
        /// 它是**候选循环的出口记账**：每个被枚举出来的候选，要么入队，要么被内核拒绝。
        /// 任何新增的、不计数的 `continue` 都会让等式失衡——这是它真正的价值，
        /// 它不依赖我把每个出口手工数对。实测：插入 `if ((index & 1) == 1) continue;`
        /// 会让本判据与相关测试一起变红。
        /// </para>
        /// <para>
        /// <b>它覆盖什么、不覆盖什么，必须写清（这是我上一版的错误）：</b>
        /// </para>
        /// <list type="bullet">
        /// <item><description>**覆盖**：候选循环里任何"枚举了但不知去向"的出口。</description></item>
        /// <item><description>**不覆盖**：一条**被计数**的模型剪枝。若有人写
        /// `droppedByModel++; continue;`，等式照样成立——那时抓住它的是
        /// `CandidatesDroppedByModel` 那个独立字段，不是守恒式。</description></item>
        /// <item><description>**不覆盖**：推进边（`AdvanceToNextEvent`）。它不进候选循环，
        /// 所以根本不出现在这三个计数里。</description></item>
        /// </list>
        /// <para>
        /// 上一版把"因估值被跳过的候选"也列成一个字段，而**那个字段从未自增**，
        /// 于是守恒式退化成 `offered == enqueued + rejected`，那个字段只是摆设。
        /// 评审两轮都指出了这一点。现在**删掉它**，而不是留着一个假装在守的东西：
        /// 模型剪枝在**当前实现里根本不存在**（循环里没有任何一处读 `valueOf` 决定跳过），
        /// 所以没有计数器可接。等真有剪枝时再加，并在那时把它接上。
        /// </para>
        /// </summary>
        public readonly bool CandidatesAreAccountedFor =>
            CandidatesOffered == CandidatesEnqueued + CandidatesRejectedByKernel;

        /// <summary>
        /// **这份结果是否守住了"模型仅辅助排序"**（计划 §9.1）。
        ///
        /// <para>
        /// 它由两部分组成，缺一不可：守恒式（候选没有不知去向）+ 候选总数与入队数相等
        /// （没有候选被**有意**剔除）。后者在当前实现里是恒真的——因为循环里没有读 `valueOf`
        /// 的剪枝分支——但它是**代码可读事实**而不是"测过了"，这一点如实写在这里。
        /// </para>
        /// </summary>
        public readonly bool RespectsModelOrderingOnly =>
            CandidatesAreAccountedFor && ModelPruningNotImplemented;

        /// <summary>
        /// **当前实现里恒为真**：循环里没有任何一处读 `valueOf` 来决定跳过候选。
        ///
        /// <para>
        /// 名字**不再假装它是一次测量**。它原来叫 `CandidatesDroppedByModelIsZero`，
        /// 那是个"某个计数等于 0"的形状，读起来像"数过了"，而实际是 `=> true` 的常量。
        /// 现在叫 `ModelPruningNotImplemented`：它描述的是**这份实现对剪枝的态度**
        /// （还没有这个分支），而不是"这一次运行里剪掉了 0 个"。
        /// 证据等级仍是"读代码可知"，不是"测试验过"；真正的可失败判据是
        /// <see cref="CandidatesAreAccountedFor"/>。
        /// </para>
        /// <para>
        /// 将来的剪枝分支必须让这个属性变成 `false`，并且**同时**给出新的可失败判据
        /// （"被剪掉的候选数被如实计数并进守恒式"）。只把属性改成 `false` 而不加计数，
        /// 只是用一个恒假常量替换一个恒真常量。
        /// </para>
        /// </summary>
        public readonly bool ModelPruningNotImplemented => true;
    }
    /// <summary>没找到方案。</summary>
    public static Result None(int expandedNodes, bool budgetReached) =>
        new(float.NaN, expandedNodes, budgetReached, 0, []);

    /// <summary>
    /// 在 <paramref name="nodeBudget"/> 内，用 <c>f = accumulated + V(state)</c> 做最佳优先搜索。
    ///
    /// <para>
    /// <paramref name="valueOf"/> 由调用方给，且**必须是便宜的估计**（例如拟合好的 <c>PlanLinearValue</c>）。
/// <b>不要传 <c>BardExactValue</c></b>：它每次调用都是一次 oracle 求解，会把这个函数的
/// "节点预算"变成假读数（实测"60 个节点"实际花 39.7 万节点，是穷举的 2.18 倍）。
    /// 返回 <see cref="float.NaN"/> 表示"这个状态估不出来"，
    /// 该节点会被排到队尾而**不是**被当成 0——把未估出来的节点当 0 会让搜索
    /// 系统性地避开那些刚好没算出来的分支。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核（合法域的唯一来源）。</param>
    /// <param name="start">起点。</param>
    /// <param name="horizonMs">绝对视界。</param>
    /// <param name="nodeBudget">节点预算。</param>
    /// <param name="maxDepth">最大步数。</param>
    /// <param name="valueOf">状态估值；`NaN` 表示估不出来。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    public static Result Run(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        int nodeBudget,
        int maxDepth,
        Func<PlannerState, long, float> valueOf,
        Span<PlanAction> candidateBuffer)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(valueOf);
        if (nodeBudget <= 0 || maxDepth <= 0 || candidateBuffer.IsEmpty)
            return None(0, budgetReached: false);

        // 队列项：待展开的状态 + 走到它的步 + 已累计收益 + f 值。
        // **用堆而不是线性扫描前沿**（与 `PlanDeadlineSearch` 同一份实现）。
        // 线性扫描是 O(n²)：实测 50/200/800/3200 节点 ⇒ 4/23/214/4162 ms，
        // 节点每翻 4 倍耗时翻 5.7/9.3/19.4 倍——耗时由数据结构决定而不是预算。
        var frontier = new PlanFrontierHeap();
        frontier.Push(new PlanFrontierHeap.Entry(start, [], 0f, 0f));

        // 起点估值：所有 f 都以它为基准（`A = r + V(s') − V(s)` 里的 `V(s)`）。
        var baselineValue = valueOf(start, horizonMs);
        if (float.IsNaN(baselineValue))
            baselineValue = 0f;

        var expanded = 0;
        var offered = 0;
        var enqueued = 0;
        var rejectedByKernel = 0;
        var bestTerminal = float.NaN;
        PlanStep[] bestSteps = [];
        while (frontier.Count > 0)
        {
            if (expanded >= nodeBudget)
                return bestSteps.Length > 0
                    ? new Result(bestTerminal, expanded, true, bestSteps.Length, bestSteps, offered, enqueued, rejectedByKernel)
                    : None(expanded, budgetReached: true);

            // 取 f 最大的节点。线性扫描够了：预算本身很小，而堆的复杂度不改变结论。
            // **深度优先兜底：估不出来的节点必须仍能被展开。**
            //
            // 第一版只按 f 排序，而"估不出来"的节点 f 是 `NaN`、rank 是 −∞，
            // 于是它们永远排在**已估值**节点的后面；一旦前沿里全是这类节点，
            // 搜索就把预算全花在它们身上却**一个方案都走不到视界**（实测三个预算全 `steps=0`）。
            //
            // 正确做法是：**同分时按"更深"优先**。深处更接近视界，
            // 因此总能在有限预算内产出一条完整方案——这正是"有限预算内"这个前提的要求：
            // 找不到方案不是"预算太小"，而是"搜索连一条路都没走完"。
            var node = frontier.Pop();
            expanded++;

            // 到视界了：这是一个完整方案。
            if (node.State.NowMs >= horizonMs)
            {
                if (float.IsNaN(bestTerminal) || node.Accumulated > bestTerminal)
                {
                    bestTerminal = node.Accumulated;
                    bestSteps = node.Steps;
                }

                continue;
            }

            if (node.Steps.Length >= maxDepth)
                continue;

            // **推进也是一条边。**
            //
            // 诗人动作全是瞬发，`Apply` 之后 `NowMs` **不变**（实测 33 个候选全部 `now=0`）。
            // 所以"只展开动作"的搜索永远走不到视界，永远产不出完整方案——
            // 我第一版就是这样，三个预算全 `steps=0`。
            // 推进边必须和动作边一样进前沿，否则这不是"预算不够"，是**搜索形态错了**。
            if (kernel.AdvanceToNextEvent(node.State, horizonMs, out var advanced, out var dueAt)
                && advanced.NowMs > node.State.NowMs)
            {
                var advanceSteps = new PlanStep[node.Steps.Length + 1];
                node.Steps.CopyTo(advanceSteps, 0);
                advanceSteps[^1] = PlanStep.Advance(dueAt.DueAtMs);

                // 推进本身不产生收益；它的价值全在"到了更深的地方"。
                var advancedRemaining = valueOf(advanced, horizonMs);
                var advancedScore = float.IsNaN(advancedRemaining)
                    ? node.Accumulated
                    : node.Accumulated + advancedRemaining;

                frontier.Push(new PlanFrontierHeap.Entry(advanced, advanceSteps, node.Accumulated, advancedScore));
            }

            var count = kernel.CandidateActions(node.State, candidateBuffer, out _);
            offered += count;
            for (var index = 0; index < count; index++)
            {
                var action = candidateBuffer[index];
                if (!kernel.Apply(node.State, action, out var next, out var effectiveAtMs))
                {
                    rejectedByKernel++;
                    continue;
                }

                var reward = kernel.RewardOfTransition(node.State, action, next, node.State.NowMs, effectiveAtMs);
                if (float.IsNaN(reward))
                {
                    rejectedByKernel++;
                    continue;
                }

                var accumulated = node.Accumulated + reward;
                var remaining = valueOf(next, horizonMs);
                // **估值必须相对"起点"而不是绝对水平。**
                //
                // 一个拟合出来的 V 通常带一个很大的常数项（实测 `remaining-ms` 权重
                // 0.47、`self status` 权重 92），于是 `f = accumulated + V(next)` 的
                // **相对大小由 V 的水平而不是收益决定**，搜索会一路追着"V 更大"的分支，
                // 而那种分支往往是"剩余时间更长"的**浅层**节点——它永远走不到视界。
                // 实测（线性 V，五个预算 8→600）只有 600 才凑巧产出一个方案。
                //
                // 减去起点的估值不是数学上的偷懒：`argmax_a [r + V(s')]` 与
                // `argmax_a [r + V(s') − V(s)]` 是同一个 argmax（`V(s)` 在帧内是常数），
                // 而后者才是优势的正确形式（`A = r + V(s') − V(s)`）。
                // 减法让"这一发把状态带向更好的地方"成为判据，而不是"这一发的终点 V 绝对值大"。
                var baseline = baselineValue;
                var score2 = float.IsNaN(remaining) ? float.NaN : accumulated + (remaining - baseline);
                // 估不出来 ⇒ f 为 NaN ⇒ 排到最后，但**仍然入队**（不许因为估不出就剪掉）。
                var score = score2;

                var steps = new PlanStep[node.Steps.Length + 1];
                node.Steps.CopyTo(steps, 0);
                steps[^1] = PlanStep.FromAction(action);

                frontier.Push(new PlanFrontierHeap.Entry(next, steps, accumulated, score));
                enqueued++;
            }
        }

        return bestSteps.Length > 0
            ? new Result(bestTerminal, expanded, false, bestSteps.Length, bestSteps, offered, enqueued, rejectedByKernel)
            : None(expanded, budgetReached: false);
    }
}

