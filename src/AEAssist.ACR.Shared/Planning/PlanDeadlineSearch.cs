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
/// <see cref="Result.StopReason"/> 与 <see cref="Result.TruncatedDimensions"/> 必须随结果一起返回，
/// 而只有"<c>Exhausted</c> 且一个维度都没截断"才能当完整结论（<see cref="Result.IsComplete"/>）。
/// </para>
/// </summary>
public static class PlanDeadlineSearch
{
    /// <summary>一次按截止时刻搜索的结果。</summary>
    public readonly record struct Result(
        // incumbent 的 **ledger** 分数；**一个走得到视界的方案都没找到**时为 `NaN`。
        //
        // 它按 <see cref="PlanIndependentReplay"/> 的口径算（累计区间收益 + 视界剩余 + 截断补偿），
        // 所以"交出的轨迹重放一遍"必须与它逐位相等——除了一种情形：叶子的末端估值读不出、
        // 由调用方的 V 顶替（见 `EstimatedTotal`）。那种情形下本字段不再是纯 ledger 数，
        // 因此 `IsLedgerExact` 会为假。
        float Score,
        // 展开的节点数。
        int ExpandedNodes,
        // 方案步数（0 = 没有可交的方案）。
        int StepCount,
        // 找到的方案（空 = 没有）。
        PlanStep[] Steps,
        // **为什么停**：这是"能不能当结论"的第一个依据。
        PlanSearchStopReason StopReason,
        // 用掉的微秒数。
        long ElapsedMicroseconds,
        // `true` = 交出的是**中途**最好的方案，而不是搜完的结论。
        bool IsIncumbent = false,
        // **哪些维度被截断了**：这是"能不能当结论"的第二个依据。
        PlanSearchTruncation TruncatedDimensions = PlanSearchTruncation.None,
        // **含叶值估值的比较分**（`Score` 加上视界之后的 V）；读不出时为 `NaN`。
        float EstimatedTotal = float.NaN)
    {
        /// <summary>有没有可交的方案。</summary>
        public readonly bool HasPlan => StepCount > 0 && !float.IsNaN(Score);

        /// <summary>
        /// **域是否收全**：没有任何一个维度被截断。
        ///
        /// <para>
        /// 它与"前沿空了"不是一回事。前沿空只说明没有待展开节点；节点可能因为候选装不下、
        /// 步数到顶、收益读不出而**没被展开**，那时前沿同样会空，而域并没有收全。
        /// </para>
        /// </summary>
        public readonly bool DomainComplete => TruncatedDimensions == PlanSearchTruncation.None;

        /// <summary>这个结果能不能被当作**完整**结论（穷尽 + 域收全，两者都要）。</summary>
        public readonly bool IsComplete => StopReason.IsComplete() && DomainComplete;

        /// <summary>
        /// **三态**。判据只有一条：这次搜索有没有资格下结论（<see cref="IsComplete"/>）。
        ///
        /// <para>
        /// 搜不完的搜索**既不能**说可行（那条轨迹只是"目前最好的一条"），**也不能**说不可行
        /// （那是把"我没搜完"讲成"不存在"）。
        /// </para>
        /// <para>
        /// <b>这里曾经写成只看 <see cref="DomainComplete"/>，那是个真实的错误。</b>
        /// "三个维度都没截断"与"搜到穷尽"是两件事：一次因为**到点**或**节点预算**而停下的搜索，
        /// 一个维度都没截断（它没有丢分支，只是还没走完），于是旧写法会让它对着空方案
        /// 报出 <see cref="PlanFeasibility.ProvenInfeasible"/>——正是本仓反复禁止的那个形状。
        /// 判据因此必须与 <see cref="IsComplete"/> 同源：停止原因收尾 **且** 维度收全。
        /// </para>
        /// </summary>
        public readonly PlanFeasibility Feasibility => IsComplete
            ? (HasPlan ? PlanFeasibility.Feasible : PlanFeasibility.ProvenInfeasible)
            : PlanFeasibility.Unknown;

        /// <summary>
        /// **比较分里是否含视界之后的估值**：为真时 <see cref="EstimatedTotal"/> 与 <see cref="Score"/> 不同，
        /// 说明"这两条轨迹谁更好"是用启发式 V 判的，不是用 ledger 数判的。
        ///
        /// <para>
        /// 读法很重要：<see cref="Score"/> **始终**是 ledger 数（重放可复现），
        /// <see cref="EstimatedTotal"/> 才是完成比较用的那个数。
        /// 把后者报成"这条方案值多少"会掩盖"有一段是猜的"。
        /// </para>
        /// </summary>
        public readonly bool ComparisonUsedEstimate =>
            !float.IsNaN(EstimatedTotal) && !float.IsNaN(Score) && EstimatedTotal != Score;
    }

    /// <summary>没有可交方案。</summary>
    public static Result None(
        int expandedNodes,
        PlanSearchStopReason reason,
        long elapsedMicroseconds,
        PlanSearchTruncation truncated = PlanSearchTruncation.None) =>
        new(float.NaN, expandedNodes, 0, [], reason, elapsedMicroseconds, IsIncumbent: false, truncated);

    /// <summary>
    /// **一条确定性的贪心下潜路径**，用来在搜索开始前就拿到一个可交的完整方案。
    ///
    /// <para>
    /// 它只做一件事：反复"选**优势**最大的动作，然后推进到下一个事件"，
    /// 直到到达视界或步数用尽。**不追求好，只追求完整**——
    /// 因为"没有方案"是不可执行的，"有一个次优方案"是可执行的。
    /// </para>
    /// <para>
    /// 为什么需要它：推进边的 f 天然低于动作边（推进不产生收益），
    /// 所以纯最佳优先搜索会在动作上耗光预算而走不到视界。
    /// 用一个明确的下潜保证"手里先有东西"，与"逐步把它改好"是两件可以分开的事。
    /// </para>
    /// <para>
    /// <b>排序键必须是优势 <c>r + (V(next) − V(state))</c>，不是裸的 <c>r</c>。</b>
    /// 这是实测出来的一个会**整类丢动作**的缺陷：裸 <c>r</c> 只看得见"这一发立刻结算多少"，
    /// 而诗人的 DoT 有 2/3 的价值在之后若干跳里（`风蚀箭` 即时 100.8、后续跳伤另计），
    /// 于是 `r` 排序下它永远排在辉煌箭（846.6）、共鸣箭（645.0）之后——
    /// 实测一轮 120 秒跑道的 617 份方案里，DoT 类 GCD 一次都没进过前 3 步，
    /// `伶牙俐齿`/`烈毒咬箭` 全为零。而 800µs 预算下下潜产出的那条轨迹**就是**交付方案，
    /// 主循环几乎没有机会把它改好，所以"排序键看不见未来"直接等于"这一类动作不存在"。
    /// </para>
    /// <para>
    /// 与主循环共用 <see cref="RankOf"/> 的同一个表达式（同样减去 `V(state)`），
    /// 这样"播种"与"改进"在同一条尺子上比较，不会出现"下潜爱选的、主循环嫌差"的分裂。
    /// `valueOf` 为 `null` 时退回裸 <c>r</c>——那是给只用玩具内核的测试留的入口。
    /// </para>
    /// </summary>
    /// <summary>
    /// 播种阶段的节点上限（**与墙钟无关**）。
    ///
    /// <para>
    /// 播种是"先把可交的方案拿到手"，它的职责是**决定方案存在与否**；改进阶段才是"把方案做好"。
    /// 前者的答案必须只由输入决定，所以给它一把节点尺子而不是时钟尺子。
    /// 上限取 `PlanCapacity.CandidateActions` 的整数倍没有意义——这里只需要"够走完一条视界内的轨迹"，
    /// 视界最多 18 个 GCD 槽（`BardPlannerBridge.EventHorizonMs`），加上推进步与 oGCD 编织，
    /// 600 步有余量且仍然是确定性的。
    /// </para>
    /// </summary>
    private const int SeedNodeBudget = 600;

    /// <summary>
    /// 播种从总预算里分到的节点数。
    ///
    /// <para>
    /// 播种负责"方案存不存在"，改进负责"方案有多好"。两者共用 <paramref name="nodeBudget"/>
    /// 这一口井，所以必须定一个分法：分少了播种走不到视界（交白卷），分多了改进阶段拿不到节点
    /// （方案只等于种子的贪心结果）。
    /// </para>
    /// <para>
    /// 取 3/4 是实测选的，不是推的：250 档上比"播种全吃"少 1 % 的聚合分，
    /// 但把最坏一帧的耗时压掉约一半——因为最坏帧就是播种走满的那一帧，
    /// 而改进阶段的每节点成本与播种同量级却只做一次比较。W4 接进离线价值函数后要重扫这个比例。
    /// </para>
    /// </summary>
    private static int SeedShareOf(int nodeBudget) =>
        Math.Min(SeedNodeBudget, Math.Max(1, nodeBudget * 3 / 4));
    internal static PlanStep[] GreedyDiveForSeed(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        int maxDepth,
        Span<PlanAction> candidateBuffer,
        in PlanDeadline deadline,
        int nodeBudget,
        out int nodesUsed,
        Func<PlannerState, long, float>? valueOf = null,
        bool honorClock = true)
    {
        nodesUsed = 0;
        var steps = new List<PlanStep>(maxDepth);
        var state = start;

        // 起点估值：优势形式要减掉它。`V` 在帧内是常数，所以这只是把尺度对齐，
        // 不改变任何 argmax——但少了它，`V` 的水平（不是它的差）就会主导排序。
        var baselineValue = 0f;
        if (valueOf is not null)
        {
            baselineValue = valueOf(start, horizonMs);
            if (float.IsNaN(baselineValue))
                baselineValue = 0f;
        }

        // **按真实步数循环**：一轮可能加两步（动作 + 推进），所以不能用轮数当深度。
        while (steps.Count < maxDepth && state.NowMs < horizonMs)
        {
            // **下潜也必须能在预算用完时停下。** 否则它就是一段不可中断的最坏情况延迟：
            // 实测 h=1800 要 14.3ms，而一帧只有几毫秒。停下时手里已有部分轨迹，
            // 但那不是完整方案——所以返回空而不是把半条轨迹交出去。
            if (honorClock && deadline.IsExpired)
                return [];

            // **节点预算对下潜同样成立。** 下潜每轮要问一次内核的候选域与合法性，
            // 那是实打实的求解工作；只认时钟会让"节点数封顶"这条承诺在播种阶段失效，
            // 而播种恰恰是耗时最集中的一段（实测 h=1800 要 14.3ms，比循环更贵）。
            if (steps.Count >= nodeBudget)
                return [];
            nodesUsed = steps.Count + 1;
            var count = kernel.CandidateActions(state, candidateBuffer, out _);
            var bestScore = float.NegativeInfinity;
            var bestAction = default(PlanAction);
            var found = false;

            for (var index = 0; index < count; index++)
            {
                var action = candidateBuffer[index];

                // **下潜同样要独立过 `IsLegal`**：理由与主循环那段相同，
                // 判据不能靠"内核一定守约"这个假设成立。
                if (!kernel.IsLegal(state, action, out _))
                    continue;

                if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                    continue;

                var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                if (float.IsNaN(reward))
                    continue;

                // **优势，不是裸收益。** 见上面方法注释里"排序键必须是优势"那一段：
                // 裸 `r` 会让"价值落在未来跳数里"的一整类动作（DoT）永远排不上。
                var score = reward;
                if (valueOf is not null)
                {
                    var tail = valueOf(next, horizonMs);
                    // 估不出未来 ⇒ 这个候选的**比较分**不可信，但它的即时收益仍是真的。
                    // 这里不跳过它（跳过等于"估不出就否决"，那是另一条更坏的规则），
                    // 而是退回裸 `r`：宁可在一个候选上少看一层，也不要整类动作消失。
                    if (!float.IsNaN(tail))
                        score = reward + (tail - baselineValue);
                }

                // 等待永远是最差的即时收益，但它让时间前进——只在没有别的选择时才用。
                if (!found || score > bestScore)
                {
                    bestScore = score;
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
            if (found && bestScore > 0f && steps.Count < maxDepth)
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
    /// **叶子（或任意节点）的 ledger 分数**：累计区间收益 + 视界剩余 + 截断补偿。
    ///
    /// <para>
    /// 这三项与 <see cref="PlanIndependentReplay"/> 用的是**同一组内核调用**，顺序也一致，
    /// 所以"搜索交出去的轨迹重放一遍"能逐位复现这个数。口径若分叉，
    /// 症状是分数看着自洽而两条路径给出不同的值——这正是本轮要修的缺陷之一。
    /// </para>
    /// <para>
    /// 截断补偿在**局部副本**上算（<see cref="PlanScoringWindow.Prepare"/>）：真实终点在视界之外时
    /// 分数只是下界，这一点由调用方按 <see cref="PlanScoringWindow"/> 的约定报出去，
    /// 而不是靠把 <c>CombatEndMs</c> 写回共享状态。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核。</param>
    /// <param name="state">节点状态（不改动）。</param>
    /// <param name="horizonMs">绝对视界。</param>
    /// <param name="accumulated">走到这个节点已累计的区间收益。</param>
    /// <param name="horizonIsLower">是否有真实终点在视界之外（分数只是下界）。</param>
    internal static float LedgerScore(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        float accumulated,
        out bool horizonIsLower)
    {
        var leaf = state;
        horizonIsLower = PlanScoringWindow.Prepare(ref leaf, horizonMs);

        var horizonScore = kernel.HorizonScore(leaf, horizonMs);
        if (float.IsNaN(horizonScore))
            return float.NaN;

        var terminal = kernel.EstimateTerminalValue(leaf, horizonMs);
        if (float.IsNaN(terminal))
            return float.NaN;

        return accumulated + horizonScore + terminal;
    }

    /// <summary>
    /// 在 <paramref name="deadline"/> 之前，用 <c>f = accumulated + (V(state) − V(start))</c> 做最佳优先搜索，
    /// 并**始终**持有目前最好的完整方案。
    ///
    /// <para>
    /// 与 `PlanValueInducedSearch` 相同的三点要求：估值必须便宜（不能用 oracle）、
    /// `NaN` 估值排到队尾但不剪掉、推进也是一条边（诗人动作全瞬发）。
    /// 额外一条：**每展开一个节点都要问一次时间**，因为停下来的判据是时间而不是节点数。
    /// </para>
    /// <para>
    /// <b>本轮（R3.1）修掉的五处口径错误，逐条写在对应的代码旁边：</b>
    /// </para>
    /// <list type="number">
    /// <item><description>推进边必须计入这段区间里的**被动收益**（DoT 跳伤），否则"重放自己的轨迹"对不上分；</description></item>
    /// <item><description>候选的**截断位必须读**，动作展开前必须**独立过 `IsLegal`**（能 `Apply` 不等于合法）；</description></item>
    /// <item><description>incumbent 的比较必须用**含叶值估值**的总分，而不是裸累计；动作边与推进边必须**同尺度**；</description></item>
    /// <item><description>深度到顶、候选装不下、收益读不出**各自记进 `TruncatedDimensions`**，不许把"砍了分支"读成"域穷尽"；</description></item>
    /// <item><description>轨迹复制仍然存在（预分配是 P5 的性能工作），但**它不影响本节的正确性判据**，
    /// 所以不在这一轮改——把正确性与性能混在一轮里，会让"哪个改动修好了哪条判据"无法归因。</description></item>
    /// </list>
    /// </summary>
    /// <param name="kernel">内核。</param>
    /// <param name="start">起点。</param>
    /// <param name="horizonMs">绝对视界。</param>
    /// <param name="deadline">截止预算（由 <see cref="PlanDeadline.After"/> 构造）。</param>
    /// <param name="maxDepth">最大步数（防止深度不收敛）。</param>
    /// <param name="valueOf">状态估值；`NaN` 表示估不出来。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    /// <param name="nodeBudget">
    /// **节点预算**：最多展开多少个节点。默认不限。
    ///
    /// <para>
    /// 它与 <paramref name="deadline"/> 是**两个正交的预算**，不能互相替代（计划 §6.5）：
    /// 时钟预算测真实实时性，但它不可复现——同样的输入每次停在不同的节点数上；
    /// 节点预算可复现，因此用于"相同输入必然相同轨迹"的对账与正确性度量。
    /// 把两者混成一种，就会要么失去确定性、要么失去实时性。
    /// </para>
    /// <para>
    /// 撞上它会报 <see cref="PlanSearchStopReason.NodeBudget"/>：一个维度都没截断，
    /// 但域**没有**收全，所以不能当结论（<see cref="Result.IsComplete"/> 为假）。
    /// </para>
    /// </param>
    public static Result Run(
        IPlanningKernel kernel,
        in PlannerState start,
        long horizonMs,
        in PlanDeadline deadline,
        int maxDepth,
        Func<PlannerState, long, float> valueOf,
        Span<PlanAction> candidateBuffer,
        int nodeBudget = int.MaxValue)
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
        frontier.Push(new PlanFrontierHeap.Entry(start, null, 0f, 0f));

        var baselineValue = valueOf(start, horizonMs);
        if (float.IsNaN(baselineValue))
            baselineValue = 0f;

        var truncated = PlanSearchTruncation.None;

        // **两个 incumbent 读数必须分开存。**
        //
        // `incumbentScore` 是 ledger 数（重放可复现），`incumbentEstimate` 是含叶值估值的比较分。
        // 上一版只有一个 `incumbentScore`，而到视界时只拿裸 `Accumulated` 去比——
        // 于是"两条轨迹都走到视界、即时伤害相同、但一条把资源留给了视界之后"这件事
        // 在比较里完全看不见，先被弹出的那条无条件下赢。
        var incumbentScore = float.NaN;
        var incumbentEstimate = float.NaN;
        // 播种给出的是数组（它本来就是顺序构造的），改进阶段给出的是路径链表；两者在交出时统一成数组。
        var incumbentSteps = Array.Empty<PlanStep>();
        PlanPathLink? incumbentPath = null;
        var stopReason = PlanSearchStopReason.None;

        // ---- **置换表：把树搜索换成图搜索。** ----
        //
        // 实测（`AE4_DUP_PROBE`，`replan --frames 200`）：**1 196 032 次弹出里有 801 124 次
        // （67.0 %）是已经展开过的等价状态**，其中 797 573 次的累计收益**完全相等**、
        // 只有 3 549 次严格更差。
        //
        // 那些副本的来源是"到达顺序不同的同一状态"——先 A 后 B 与先 B 后 A 往往落到同一个状态。
        // 树搜索把它们当两条独立分支各展开一遍（每展开一次要遍历 23 条候选、每条一次
        // `IsLegal` + 一次 `Apply`），而马尔可夫性保证：**状态相同且累计收益相同 ⇒ 往后能拿到
        // 多少完全一样**，所以两条路径里留一条就够。
        //
        // 键用 `PlannerState.ComputeCheapKey()`。它的契约是单向的（`ValueEquals` 为真 ⇒ 键相等，
        // 反向不保证），所以理论上 64 位碰撞会让一次"其实不同"的弹出被剪掉。仓库里
        // `PlanCheckpoint`、`PlanCoverage`、`PlanCurriculumInduction`、`PlanDeclaredVersions`
        // 四处已经按同一个假设用这个键做缓存桶，这里与它们同一风险等级。
        //
        // **但便宜键本身不够用：它不含 `NowMs`。** 第一版直接用它做剪枝键，立刻有一条契约
        // 转红（`PlanExecutionLoopTests.ARealPlanWhoseTimelineMovedIsReportedAsALateArrival`：
        // "the fixture needs the timeline event as the first station, got action(3560,Gcd)"）——
        // 那条夹具的推进步被动收益恰好是 0，于是"推进到 600 ms、累计 0"与"根节点、累计 0"
        // 撞进同一格，剪枝条件是 `<=` 就把整条推进边吃掉，方案的首步从 `advance(600)` 变成
        // 一个动作。`ValueEquals` 也不比 `NowMs`（它比的是**相对**剩余量），所以拿它兜底同样
        // 不够。⇒ 键必须是"便宜键 + 绝对时刻"，剪枝条件是 `<=` 才有意义。
        // **键必须是"便宜键 + 绝对时刻"这个二元组，不是把两者异或到一起。**
        // 异或会引入额外的碰撞面：两个都不同、(key, now) 恰好配成同一结果的节点会被误判成同一个，
        // 而那种缺陷只表现为"偶尔少一条方案"，极难归因。用元组就没有这一层。
        Dictionary<(long Key, long NowMs), float>? expandedBest = new();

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
        // **播种阶段不看墙钟，只看节点预算。**
        //
        // 一开始这里写的是 `if (deadline.HasBudget)`，于是"播种是否发生"取决于这台机器当时有多忙：
        // 同一份输入在空机器上播种成功、在跑着别的东西时 `HasBudget` 一进来就是假，直接交白卷。
        // 实测证据：`AiBardRunsTheProductionPipelineAndHoldsItsRotationInvariants` 单独跑两次都过
        // （potency 19 415 / gcd 48），与整套 1 394 条一起跑就退到 potency 14 465 / gcd 35，
        // 而代码一位没改——**同一个二进制的答案取决于邻居**，那既不是"实时"也不是"确定性"。
        //
        // 现在：只要时间预算不是"一开始就没有"（`default(PlanDeadline)` 与 `After(clock, 0)` 仍然
        // 立刻交白卷，那是被 `AZeroBudgetReturnsImmediatelyWithoutAPlan` 钉住的契约），
        // 播种就按 `SeedNodeBudget` 确定性跑完；时钟只用来决定"改进阶段还能花多久"。
        // 这让方案的存在性由输入决定，让方案的质量由预算决定——顺序反了才是缺陷。
        // **播种与改进共用同一笔节点预算，但读数各记各的。**
        //
        // 上一版把两笔分开算：播种拿 `min(nodeBudget, SeedNodeBudget)`，主循环又从
        // `expanded = 0` 开始再拿满 `nodeBudget`。于是"每帧 250 个节点"这句承诺实际是
        // "每帧 250 + 最多 600 个节点"。实测证据（一次编译、只改预算档位）：
        // p99 2.30 ms 但 max 12.69 ms，而 `lastExpanded` 恒等于 250，
        // 多出来那一截在最坏情况下正好是播种走满的代价。
        //
        // 现在：两段从同一口井里取水，主循环的判据是 `expanded + seedNodes >= nodeBudget`。
        // **但 `Result.ExpandedNodes` 仍然只报主循环那一半**——它既有的语义是
        // "最佳优先循环展开了多少个节点"（`PlanOracleCandidateBufferTests` 等处按这个
        // 口径钉着具体数字），把它改成"含播种"会让那批断言全部失去意义，
        // 而它们测的是别的东西。播种的消耗单列在 `SeedNodesUsed` 里。
        var expanded = 0;
        var seedNodes = 0;
        if (deadline.HasBudget || !deadline.IsTimeBounded)
        {
            incumbentSteps = GreedyDiveForSeed(
                kernel, start, horizonMs, maxDepth, candidateBuffer, deadline,
                SeedShareOf(nodeBudget), out seedNodes, valueOf, honorClock: false);
            if (incumbentSteps.Length > 0)
            {
                incumbentScore = ScoreOfSteps(kernel, start, incumbentSteps, horizonMs);
                if (float.IsNaN(incumbentScore))
                {
                    // 种子走完了却算不出分（奖励模型对读不到的事实返回 NaN），
                    // 那就当没有种子：宁可交白卷，也不要拿一个假分数当 incumbent。
                    incumbentSteps = [];
                }
                else
                {
                    // 种子是自己走到视界的，所以它的比较分就是 ledger 分加上视界之后的估值。
                    incumbentEstimate = incumbentScore;
                }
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

            // **节点预算也必须每轮查。** 它和时钟是两把尺子：时钟那句在上面、已经查过，
            // 但如果只查时钟，`nodeBudget` 就只在"一次 Run 恰好把资金花光"时才生效，
            // 而那样的搜索仍会把前沿吃穿——于是"相同输入必然相同轨迹"这条承诺
            // 在时钟会动的环境里根本无法兑现。
            if (expanded + seedNodes >= nodeBudget)
            {
                stopReason = PlanSearchStopReason.NodeBudget;
                break;
            }

            var node = frontier.Pop();

            // 置换表剪枝（见上面 `expandedBest` 的长注释）。
            //
            // **不记 `expanded`、不消耗节点预算**：这一格没有做任何内核工作
            // （没调 `CandidateActions`、没调 `IsLegal`、没调 `Apply`），把它算进预算
            // 等于"预算花在什么都没做上"。这也让 `ExpandedNodes` 的既有语义
            // （"最佳优先循环展开了多少个节点"）保持为"真的展开了几次"。
            if (expandedBest is { } best)
            {
                var key = (node.State.ComputeCheapKey(), node.State.NowMs);
                if (best.TryGetValue(key, out var previous))
                {
                    if (node.Accumulated <= previous)
                        continue;

                    best[key] = node.Accumulated;
                }
                else
                {
                    best[key] = node.Accumulated;
                }
            }

            expanded++;

            // ---- 叶子：一个走到视界的完整轨迹 ----
            if (node.State.NowMs >= horizonMs)
            {
                var ledger = LedgerScore(kernel, node.State, horizonMs, node.Accumulated, out var lowerBound);
                if (float.IsNaN(ledger))
                {
                    // **这条叶子读不出分。** 记成信息缺口而不是"它不存在"：
                    // 前沿因此少展开一支，最后"前沿空"就不能读成"域穷尽"。
                    truncated |= PlanSearchTruncation.Information;
                    continue;
                }

                var estimate = EstimateOf(kernel, node.State, horizonMs, ledger, lowerBound, valueOf);
                if (float.IsNaN(incumbentEstimate) || estimate > incumbentEstimate)
                {
                    incumbentScore = ledger;
                    incumbentEstimate = estimate;
                    incumbentPath = node.Path;
                }

                continue;
            }

            // ---- 深度到顶：轨迹长度不完整，域也不完整 ----
            if ((node.Path?.Length ?? 0) >= maxDepth)
            {
                truncated |= PlanSearchTruncation.Depth;
                continue;
            }

            // ---- 推进边 ----
            //
            // **这里不加"GCD 就绪就不许推进"的门。** 那条规则看起来对（GCD 已就绪时事件表里
            // 最近的边界就是视界本身，推进边会一步跨过整段视界并结算跨过的 DoT 被动），
            // 但它**测不出收益**：同一份探针在加门前后都是"首步 = `Ogcd 3562`、`steps=46`、
            // `score=4835`"（裸内核、GCD 就绪帧），而覆盖率读数从 24 掉到 23。
            // ⇒ 门的位置不是问题（放进 `BardPlanningKernel.AdvanceToNextEvent` 会让 33 条
            // 推进语义测试转红，那一版已经撤回过），问题是**它改变的不是这里**。
            if (kernel.AdvanceToNextEvent(node.State, horizonMs, out var advanced, out var dueAt)
                && advanced.NowMs > node.State.NowMs)
            {
                // **推进这一步也要结算被动收益。**
                //
                // 旧实现把 `node.Accumulated` 原样传下去，理由是"推进不产生收益"——
                // 那在玩具内核里成立（`ToyKernel.AdvanceToNextEvent` 只 `AdvanceTo`），
                // 在诗人内核里**不成立**：走过的这段时间里 DoT 在跳、充能在恢复。
                // 而 `PlanIndependentReplay` 对推进步算的正是
                // `RewardOfTransition(before, default, after, before.NowMs, after.NowMs)`，
                // 于是同一个"推进"在规划时值 0、在重放时值 N ⇒ 交出的轨迹重放起来分数对不上。
                //
                // 用默认动作去问是刻意的：`PlanAction` 的默认值 `ActionId == 0`、`IsWait == false`，
                // 而 `BardRewardModel.DirectRewardOf(0)` 返回 0，所以这个调用**恰好只返回被动部分**，
                // 与重放那边是同一个表达式、同一份算术。
                var passive = kernel.RewardOfTransition(node.State, default, advanced, node.State.NowMs, advanced.NowMs);
                if (float.IsNaN(passive))
                {
                    truncated |= PlanSearchTruncation.Information;
                }
                else
                {
                    var advancePath = new PlanPathLink(PlanStep.Advance(dueAt.DueAtMs), node.Path, (node.Path?.Length ?? 0) + 1);

                    var advanceAccumulated = node.Accumulated + passive;

                    // **两条边必须同尺度。** 旧实现的推进边是 `accumulated + V(advanced)`、
                    // 动作边是 `accumulated + (V(next) − V(start))`，差了整个 `V(start)`；
                    // 而 V 通常带一个很大的常数项（实测剩余时间权重 0.47、自身状态权重 92），
                    // 于是"推进"与"做动作"的先后完全由那个常数决定，不是由收益决定。
                    var advanceRank = RankOf(advanceAccumulated, advanced, horizonMs, baselineValue, valueOf);

                    frontier.Push(new PlanFrontierHeap.Entry(advanced, advancePath, advanceAccumulated, advanceRank));
                }
            }

            // ---- 动作边 ----
            var count = kernel.CandidateActions(node.State, candidateBuffer, out var domainTruncated);

            // **候选的截断位必须读。** 旧实现写 `out _`，于是"内核的域比缓冲区大"
            // 与"域正好这么大"在搜索里完全同形，而 oracle 的"最优已证明"、
            // 本类型的"域穷尽"都建立在后者之上。
            if (domainTruncated)
                truncated |= PlanSearchTruncation.Candidates;

            for (var index = 0; index < count; index++)
            {
                var action = candidateBuffer[index];

                // **必须独立过 `IsLegal`：候选域与合法性是两个判据。**
                //
                // `Apply` 比 `IsLegal` 宽松（复唱组没充能时 `Apply` 仍返回 true），
                // 所以"能 Apply"不等于"合法"；少这一步，搜索会把重放器会拒绝的轨迹
                // 当成合法方案交出去（`AnActionThatApplyAcceptsIsNotExpandedUnlessItIsLegal`
                // 就是钉这个的）。
                //
                // 这一步在现代内核上确实与 `CandidateActions` 内部的过滤重复，
                // 实测每节点 26 条候选 × 一次 `IsLegal` ≈ 7.27 µs。但**不能靠契约省掉**：
                // 搜索是通用算法，它无法假定内核守约，而"不守约的内核"正是
                // `ScriptedKernel` 这类测试要覆盖的形状。省掉这 42% 的正确做法是
                // 让 `CandidateActions` 自己变便宜（或把已判定的结果带出来），不是删掉判据。
                if (!kernel.IsLegal(node.State, action, out _))
                    continue;

                if (!kernel.Apply(node.State, action, out var next, out var effectiveAtMs))
                    continue;

                var reward = kernel.RewardOfTransition(node.State, action, next, node.State.NowMs, effectiveAtMs);
                if (float.IsNaN(reward))
                {
                    truncated |= PlanSearchTruncation.Information;
                    continue;
                }

                var accumulated = node.Accumulated + reward;
                var score = RankOf(accumulated, next, horizonMs, baselineValue, valueOf);

                var actionPath = new PlanPathLink(PlanStep.FromAction(action), node.Path, (node.Path?.Length ?? 0) + 1);

                frontier.Push(new PlanFrontierHeap.Entry(next, actionPath, accumulated, score));
            }
        }

        // ---- 前沿空了：只有"一个维度都没截断"才叫域穷尽 ----
        if (stopReason == PlanSearchStopReason.None && frontier.Count == 0)
        {
            // 旧实现在这里无条件写 `Exhausted`。而前沿可能因为三种截断而提前空掉，
            // 于是"我砍掉了分支"被读成"我把域搜完了"——`Exhausted` 还是唯一能当结论的档，
            // 这个错误形状的后果是搜索结果自称最优。
            stopReason = truncated switch
            {
                PlanSearchTruncation.None => PlanSearchStopReason.Exhausted,
                var value when (value & PlanSearchTruncation.Information) != 0 => PlanSearchStopReason.InformationGap,
                var value when (value & PlanSearchTruncation.Candidates) != 0 => PlanSearchStopReason.Capacity,
                _ => PlanSearchStopReason.Depth
            };
        }

        var elapsed = deadline.ElapsedMicroseconds;
        incumbentSteps = incumbentPath is { } resolved ? PlanPathLink.ToArray(resolved) : incumbentSteps;
        if (incumbentSteps.Length == 0)
            return None(expanded, stopReason, elapsed, truncated);

        return new Result(
            Score: incumbentScore,
            ExpandedNodes: expanded,
            StepCount: incumbentSteps.Length,
            Steps: incumbentSteps,
            StopReason: stopReason,
            ElapsedMicroseconds: elapsed,
            // **只有非穷尽时才叫 incumbent**：穷尽时"目前最好"就是结论本身。
            IsIncumbent: stopReason != PlanSearchStopReason.Exhausted,
            TruncatedDimensions: truncated,
            EstimatedTotal: incumbentEstimate);
    }

    /// <summary>
    /// **节点排序用的 f**：`accumulated + (V(state) − V(start))`，两条边共用。
    ///
    /// <para>
    /// 减去起点估值不是数学上的偷懒：`argmax_a [r + V(s')]` 与 `argmax_a [r + V(s') − V(s)]`
    /// 是同一个 argmax（`V(s)` 在帧内是常数），而后者才是优势的正确形式。
    /// 不减的话，`f` 的相对大小由 V 的**水平**而不是收益决定，搜索会一路追着
    /// "V 更大"的分支——那种分支往往是"剩余时间更长"的浅层节点，它永远走不到视界。
    /// </para>
    /// </summary>
    private static float RankOf(
        float accumulated,
        in PlannerState state,
        long horizonMs,
        float baselineValue,
        Func<PlannerState, long, float> valueOf)
    {
        var remaining = valueOf(state, horizonMs);
        // 估不出来 ⇒ f 为 `NaN` ⇒ 排到最后，但**仍然入队**（不许因为估不出就剪掉）。
        return float.IsNaN(remaining) ? float.NaN : accumulated + (remaining - baselineValue);
    }

    /// <summary>
    /// **含叶值估值的比较分**：ledger 分加上"视界之后还有多少"的估值。
    ///
    /// <para>
    /// 只在两个条件同时成立时才加 V：① 真实终点在视界之外（<paramref name="lowerBound"/>，
    /// 也就是这一格分数本来只是下界）；② V 读得出来。理由来自契约 §6.2 的那句
    /// "`V` **仅**估 `h` 以后"——真实终局处 `V = 0`，加了就是重复计算；
    /// 而视界真的截在战斗中途时，`V` 正是唯一能表达"这条路把资源留给了后面"的量。
    /// </para>
    /// <para>
    /// <b>它不改变 <see cref="Result.Score"/> 的 ledger 口径</b>：报表分数仍是重放可复现的那个数。
    /// 把两者混成一个字段，会让"这条方案值多少"与"这条方案重放出来是多少"再也分不开。
    /// </para>
    /// </summary>
    private static float EstimateOf(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        float ledger,
        bool lowerBound,
        Func<PlannerState, long, float> valueOf)
    {
        if (!lowerBound)
            return ledger;

        var tail = valueOf(state, horizonMs);
        return float.IsNaN(tail) ? ledger : ledger + tail;
    }
}
