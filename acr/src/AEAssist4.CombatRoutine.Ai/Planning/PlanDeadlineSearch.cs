namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 按截止时刻搜索，并始终持有一个可交的 incumbent。
///
/// <para>
/// 与 <see cref="PlanValueInducedSearch"/> 分工：那个按**节点数**停，用于离线对照与门禁读数；
/// 本类型按**时间**停，用于线上每帧——实测节点数与耗时非线性（20/60/200 节点 ⇒ 1.1/3.8/19.8 倍），
/// "还剩 3 毫秒"换不成节点数。
/// </para>
/// <para>
/// 到点必须停，但停下时不能空手：一个到视界的完整方案哪怕不是最好的也能执行，没有方案只能退化成等待。
/// 所以每产出一个完整方案就记下来，到点交出目前最好的那个，并如实标注它是"有界的"。
/// <see cref="Result.StopReason"/> 与 <see cref="Result.TruncatedDimensions"/> 必须随结果返回，
/// 只有"<c>Exhausted</c> 且一个维度都没截断"才算完整结论（<see cref="Result.IsComplete"/>）。
/// </para>
/// </summary>
public static class PlanDeadlineSearch
{
    /// <summary>一次按截止时刻搜索的结果。</summary>
    public readonly record struct Result(
        // incumbent 的 ledger 分数（累计区间收益 + 视界剩余 + 截断补偿）；一个走到视界的方案都没有时为 `NaN`。
        // 除一种情形外，"交出的轨迹重放一遍"必须与它逐位相等：叶子的末端估值读不出、由调用方的 V 顶替（见 EstimatedTotal）。
        float Score,
        int ExpandedNodes,
        int StepCount,
        PlanStep[] Steps,
        // 为什么停：这是"能不能当结论"的第一个依据。
        PlanSearchStopReason StopReason,
        long ElapsedMicroseconds,
        // `true` = 交出的是中途最好的方案，不是搜完的结论。
        bool IsIncumbent = false,
        // 哪些维度被截断了：这是"能不能当结论"的第二个依据。
        PlanSearchTruncation TruncatedDimensions = PlanSearchTruncation.None,
        // 含叶值估值的比较分（Score 加上视界之后的 V）；读不出时为 `NaN`。
        float EstimatedTotal = float.NaN)
    {
        /// <summary>有没有可交的方案。</summary>
        public readonly bool HasPlan => StepCount > 0 && !float.IsNaN(Score);

        /// <summary>
        /// 域是否收全：没有任何维度被截断。
        /// 与"前沿空了"不是一回事——节点可能因候选装不下、步数到顶、收益读不出而没被展开，那时前沿同样会空。
        /// </summary>
        public readonly bool DomainComplete => TruncatedDimensions == PlanSearchTruncation.None;

        /// <summary>能不能当作完整结论：穷尽 **且** 域收全，两者都要。</summary>
        public readonly bool IsComplete => StopReason.IsComplete() && DomainComplete;
    }

    /// <summary>没有可交方案。</summary>
    public static Result None(
        int expandedNodes,
        PlanSearchStopReason reason,
        long elapsedMicroseconds,
        PlanSearchTruncation truncated = PlanSearchTruncation.None) =>
        new(float.NaN, expandedNodes, 0, [], reason, elapsedMicroseconds, IsIncumbent: false, truncated);

    /// <summary>
    /// 播种阶段的节点上限（与墙钟无关）：播种决定"方案存不存在"，它的答案必须只由输入决定。
    /// 视界最多 18 个 GCD 槽（`BardPlannerBridge.EventHorizonMs`），加上推进步与 oGCD 编织，600 步有余量。
    /// </summary>
    private const int SeedNodeBudget = 600;

    /// <summary>
    /// 播种从总预算里分到的节点数：分少了播种走不到视界（交白卷），分多了改进阶段拿不到节点。
    /// 取 3/4 是实测选的：比"播种全吃"少约 1% 聚合分，但把最坏一帧压掉约一半。接上离线价值函数后要重扫。
    /// </summary>
    private static int SeedShareOf(int nodeBudget) =>
        Math.Min(SeedNodeBudget, Math.Max(1, nodeBudget * 3 / 4));

    /// <summary>
    /// 一条确定性的贪心下潜路径，用于在搜索开始前先拿到一个可交的完整方案。
    /// 反复"选优势最大的动作，然后推进到下一个事件"，直到视界或步数用尽；不追求好，只追求完整。
    ///
    /// <para>
    /// 排序键必须是优势 <c>r + (V(next) − V(state))</c>，不是裸的 <c>r</c>：裸 r 只看得见这一发即时结算多少，
    /// 而 DoT 有三分之二的价值在之后若干跳里，于是 DoT 类动作永远排在直伤之后；800µs 预算下下潜产出就是交付方案，
    /// "排序键看不见未来"直接等于"这一类动作不存在"。与主循环共用同一表达式，"播种"与"改进"才在同一条尺子上。
    /// <c>valueOf</c> 为 <c>null</c> 时退回裸 r，那是给只用玩具内核的测试留的入口。
    /// </para>
    /// </summary>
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

        // 起点估值：优势形式要减掉它。V 在帧内是常数，所以这不改变任何 argmax，但少了它 V 的水平会主导排序。
        var baselineValue = 0f;
        if (valueOf is not null)
        {
            baselineValue = valueOf(start, horizonMs);
            if (float.IsNaN(baselineValue))
                baselineValue = 0f;
        }

        // 按真实步数循环：一轮可能加两步（动作 + 推进），不能用轮数当深度。
        while (steps.Count < maxDepth && state.NowMs < horizonMs)
        {
            // 下潜也必须能在预算用完时停下，否则它就是一段不可中断的最坏情况延迟。
            // 停下时手里只有部分轨迹、不是完整方案，所以返回空而不是交出半条轨迹。
            if (honorClock && deadline.IsExpired)
                return [];

            // 节点预算对下潜同样成立：每轮要问内核候选域与合法性，那是实打实的求解工作。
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

                // 下潜同样要独立过 `IsLegal`：判据不能靠"内核一定守约"这个假设成立。
                if (!kernel.IsLegal(state, action, out _))
                    continue;

                if (!kernel.Apply(state, action, out var next, out var effectiveAtMs))
                    continue;

                var reward = kernel.RewardOfTransition(state, action, next, state.NowMs, effectiveAtMs);
                if (float.IsNaN(reward))
                    continue;

                // 优势，不是裸收益（理由见方法注释）。估不出未来时退回裸 r：不跳过
                // （跳过等于"估不出就否决"），宁可少看一层，也不要整类动作消失。
                var score = reward;
                if (valueOf is not null)
                {
                    var tail = valueOf(next, horizonMs);
                    if (!float.IsNaN(tail))
                        score = reward + (tail - baselineValue);
                }

                if (!found || score > bestScore)
                {
                    bestScore = score;
                    bestAction = action;
                    found = true;
                }
            }

            // 先赚收益，但必须留够步数到达视界：只做动作不推进会让时间停在原地、maxDepth 用完也到不了视界；
            // 一上来就跳到视界则分数 0。只有当剩余步数不足"再做一轮动作+推进"（一次约覆盖 600ms）时才直接跳。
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

            // 然后必须推进。动作与推进必须是同一个迭代里的一对，不能是 continue 互斥的两支：
            // 互斥时动作一直有正收益就会连做 maxDepth 个、时间停在 0、最后返回空（实测 `greedyDive steps=0`）。
            if (state.NowMs >= horizonMs)
                break;

            // 优先用"等待"这个一等动作推进时间，而不是裸 Advance 步：重放对 Advance 只做 `AdvanceTo`
            // 不结算被动事件，`AdvanceToNextEvent` 会结算，于是同一时刻两条路径产出不同状态键、
            // 第 13 步 `IsLegal` 就报 no charge left。等待走 Apply，重放也走 Apply，两边同一套语义。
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
    /// 叶子（或任意节点）的 ledger 分数：累计区间收益 + 视界剩余 + 截断补偿。
    /// 这三项与 <see cref="PlanIndependentReplay"/> 用同一组内核调用、同一顺序，所以重放能逐位复现它；口径分叉的症状是
    /// 分数看着自洽而两条路径给出不同的值。截断补偿在局部副本上算（<see cref="PlanScoringWindow.Prepare"/>），
    /// 真实终点在视界之外时分数只是下界，由调用方按 <see cref="PlanScoringWindow"/> 的约定报出去。
    /// </summary>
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
    /// 并始终持有目前最好的完整方案。
    ///
    /// <para>
    /// 与 `PlanValueInducedSearch` 相同的三点要求：估值必须便宜（不能用 oracle）、<c>NaN</c> 估值排到队尾但不剪掉、
    /// 推进也是一条边（诗人动作全瞬发）。额外一条：每展开一个节点都要问一次时间。
    /// </para>
    /// <para>
    /// 五条口径要求：① 推进边必须计入这段区间里的被动收益（DoT 跳伤），否则重放自己的轨迹对不上分；
    /// ② 候选的截断位必须读，动作展开前必须独立过 `IsLegal`（能 `Apply` 不等于合法）；
    /// ③ incumbent 的比较必须用含叶值估值的总分，动作边与推进边必须同尺度；
    /// ④ 深度到顶、候选装不下、收益读不出各自记进 <see cref="Result.TruncatedDimensions"/>，不许把"砍了分支"读成"域穷尽"；
    /// ⑤ 轨迹复制仍然存在（预分配属于性能工作），但它不影响本节正确性判据，故不与正确性判据混在同一处改动里。
    /// </para>
    /// </summary>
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

        // 一开始就问时间：零预算必须立刻返回，不能先跑一轮再说。
        if (deadline.IsExpired)
            return None(0, PlanSearchStopReason.Deadline, deadline.ElapsedMicroseconds);

        // 用堆而不是线性扫描前沿：每节点新增约 34 个子节点，线性扫描是 O(n²)（实测 200 节点 22ms，纯内核只占约 12ms）。
        var frontier = new PlanFrontierHeap();
        frontier.Push(new PlanFrontierHeap.Entry(start, null, 0f, 0f));

        var baselineValue = valueOf(start, horizonMs);
        if (float.IsNaN(baselineValue))
            baselineValue = 0f;

        var truncated = PlanSearchTruncation.None;

        // 两个 incumbent 读数必须分开存：`incumbentScore` 是 ledger 数（重放可复现），
        // `incumbentEstimate` 是含叶值估值的比较分。只存前者的话，"两条轨迹都走到视界、即时伤害相同、
        // 但一条把资源留到了视界之后"在比较里完全看不见，先弹出的那条无条件下赢。
        var incumbentScore = float.NaN;
        var incumbentEstimate = float.NaN;
        // 播种给出数组（顺序构造），改进阶段给出路径链表；交出时统一成数组。
        var incumbentSteps = Array.Empty<PlanStep>();
        PlanPathLink? incumbentPath = null;
        var stopReason = PlanSearchStopReason.None;

        // 置换表：把树搜索换成图搜索。同一状态常有"到达顺序不同"的多份副本，马尔可夫性保证
        // "状态相同且累计收益相同 ⇒ 往后能拿到的完全一样"，留一条就够（实测约三分之二的弹出是这种等价状态）。
        //
        // 键是"便宜键 + 绝对时刻"，**用元组，不要异或到一起**（异或会引入额外碰撞面，缺陷只表现为偶尔少一条方案）。
        // 便宜键的契约是单向的（`ValueEquals` 为真 ⇒ 键相等，反向不保证），64 位碰撞风险与
        // `PlanCheckpoint`、`PlanCoverage`、`PlanCurriculumInduction`、`PlanDeclaredVersions` 四处同级。
        // 只用便宜键不够：它不含 `NowMs`，"推进到 600ms、累计 0"与"根节点、累计 0"会撞格，剪枝取 `<=` 就把整条推进边吃掉。
        Dictionary<(long Key, long NowMs), float>? expandedBest = new();

        // 先把 incumbent 拿到手，再谈改进。推进边是唯一能到达视界的边，但它的 f ≈ accumulated，
        // 而动作边是 accumulated + reward ⇒ 推进边永远排在所有动作边之后，纯最佳优先会一直做动作、
        // 节点耗尽仍然 steps = 0。所以先用一次确定性下潜拿到完整方案，再让最佳优先改进它（anytime 搜索的形状）。
        //
        // 播种是否发生必须由输入决定，不能取决于机器多忙：`if (deadline.HasBudget)` 会把存在性交给调度噪声。
        // 所以只要时间预算不是"一开始就没有"（`default(PlanDeadline)` 与 `After(clock, 0)` 仍立刻交白卷），
        // 播种就按 `SeedNodeBudget` 确定性跑完；时钟只决定改进阶段还能花多久。
        //
        // 两者共用同一笔节点预算：分开算时"每帧 250 个节点"实际是"250 + 最多 600"。判据是
        // `expanded + seedNodes >= nodeBudget`；`Result.ExpandedNodes` 仍只报主循环那一半，播种消耗单列在 `SeedNodesUsed`。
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
                    // 种子走完了却算不出分：当没有种子，宁可交白卷也不要拿假分数当 incumbent。
                    incumbentSteps = [];
                }
                else
                {
                    // 种子是自己走到视界的，比较分就是 ledger 分加上视界之后的估值。
                    incumbentEstimate = incumbentScore;
                }
            }
        }

        while (frontier.Count > 0)
        {
            // 每次展开前都查时间：到点就带着 incumbent 退出。
            if (deadline.IsExpired)
            {
                stopReason = PlanSearchStopReason.Deadline;
                break;
            }

            // 节点预算也必须每轮查。只查时钟的话它只在"一次 Run 恰好花光预算"时生效，
            // 而那样的搜索仍会把前沿吃穿，"相同输入必然相同轨迹"就无法兑现。
            if (expanded + seedNodes >= nodeBudget)
            {
                stopReason = PlanSearchStopReason.NodeBudget;
                break;
            }

            var node = frontier.Pop();

            // 置换表剪枝。不记 `expanded`、不消耗节点预算：这一格没做任何内核工作，
            // 算进预算等于把预算花在什么都没做上。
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

            // 叶子：一个走到视界的完整轨迹。
            if (node.State.NowMs >= horizonMs)
            {
                var ledger = LedgerScore(kernel, node.State, horizonMs, node.Accumulated, out var lowerBound);
                if (float.IsNaN(ledger))
                {
                    // 这条叶子读不出分：记成信息缺口而不是"它不存在"，否则"前沿空"会被读成"域穷尽"。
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

            // 深度到顶：轨迹长度不完整，域也不完整。
            if ((node.Path?.Length ?? 0) >= maxDepth)
            {
                truncated |= PlanSearchTruncation.Depth;
                continue;
            }

            // 推进边。这里不加"GCD 就绪就不许推进"的门：加门前后首步、步数与分数完全一样，
            // 覆盖率反而降一格；而把门放进 `BardPlanningKernel.AdvanceToNextEvent` 会让整批推进语义测试转红。
            if (kernel.AdvanceToNextEvent(node.State, horizonMs, out var advanced, out var dueAt)
                && advanced.NowMs > node.State.NowMs)
            {
                // 推进这一步也要结算被动收益：把 `node.Accumulated` 原样传下去在诗人内核里不成立
                // （走过的这段时间里 DoT 在跳、充能在恢复），而重放对推进步算的正是
                // `RewardOfTransition(before, default, after, before.NowMs, after.NowMs)`。
                // 用默认动作去问是刻意的：`ActionId == 0` 的直伤为 0，这个调用恰好只返回被动部分。
                var passive = kernel.RewardOfTransition(node.State, default, advanced, node.State.NowMs, advanced.NowMs);
                if (float.IsNaN(passive))
                {
                    truncated |= PlanSearchTruncation.Information;
                }
                else
                {
                    var advancePath = new PlanPathLink(PlanStep.Advance(dueAt.DueAtMs), node.Path, (node.Path?.Length ?? 0) + 1);

                    var advanceAccumulated = node.Accumulated + passive;

                    // 两条边必须同尺度：推进边若写成 `accumulated + V(advanced)`、动作边写成 `accumulated + (V(next) − V(start))`，
                    // 就差出整个 `V(start)`，而 V 通常带一个很大的常数项，先后顺序会完全由那个常数决定。
                    var advanceRank = RankOf(advanceAccumulated, advanced, horizonMs, baselineValue, valueOf);

                    frontier.Push(new PlanFrontierHeap.Entry(advanced, advancePath, advanceAccumulated, advanceRank));
                }
            }

            // 动作边。候选的截断位必须读：写成 `out _`，"内核的域比缓冲区大"与"域正好这么大"完全同形，
            // 而 oracle 的"最优已证明"与本类型的"域穷尽"都建立在后者之上。
            var count = kernel.CandidateActions(node.State, candidateBuffer, out var domainTruncated);

            if (domainTruncated)
                truncated |= PlanSearchTruncation.Candidates;

            for (var index = 0; index < count; index++)
            {
                var action = candidateBuffer[index];

                // 必须独立过 `IsLegal`：`Apply` 比 `IsLegal` 宽松（复唱组没充能时 `Apply` 仍返回 true），
                // 少这一步会把重放器会拒绝的轨迹当合法方案交出去。它确实与 `CandidateActions` 内部的过滤重复，
                // 但不能靠契约省掉：搜索无法假定内核守约，而"不守约的内核"正是 `ScriptedKernel` 要覆盖的形状。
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

        // 前沿空了：只有"一个维度都没截断"才叫域穷尽。不能无条件写 `Exhausted`，
        // 否则"我砍掉了分支"会被读成"我把域搜完了"，而 `Exhausted` 是唯一能当结论的档。
        if (stopReason == PlanSearchStopReason.None && frontier.Count == 0)
        {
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
            // 只有非穷尽时才叫 incumbent：穷尽时"目前最好"就是结论本身。
            IsIncumbent: stopReason != PlanSearchStopReason.Exhausted,
            TruncatedDimensions: truncated,
            EstimatedTotal: incumbentEstimate);
    }

    /// <summary>
    /// 节点排序用的 f：<c>accumulated + (V(state) − V(start))</c>，两条边共用。
    /// 减起点估值不是偷懒：<c>V(s)</c> 在帧内是常数，argmax 不变，而减去后 f 的相对大小才由收益决定；
    /// 不减的话搜索会一路追着"V 更大"的浅层节点，它永远走不到视界。
    /// </summary>
    private static float RankOf(
        float accumulated,
        in PlannerState state,
        long horizonMs,
        float baselineValue,
        Func<PlannerState, long, float> valueOf)
    {
        var remaining = valueOf(state, horizonMs);
        // 估不出来 ⇒ f 为 `NaN` ⇒ 排到最后，但仍然入队（不许因为估不出就剪掉）。
        return float.IsNaN(remaining) ? float.NaN : accumulated + (remaining - baselineValue);
    }

    /// <summary>
    /// 含叶值估值的比较分：ledger 分加上"视界之后还有多少"的估值。只在 ① 真实终点在视界之外（这一格分数本只是下界）
    /// 且 ② V 读得出来 时才加：真实终局处 V = 0，加了就是重复计算；视界真截在战斗中途时，V 正是唯一能表达
    /// "这条路把资源留给了后面"的量。它不改变 <see cref="Result.Score"/> 的 ledger 口径——报表分数仍是重放可复现的那个数。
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
