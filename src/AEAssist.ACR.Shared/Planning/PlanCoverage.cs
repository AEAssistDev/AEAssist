namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **状态分布的覆盖读数**：模型/教师实际访问到的状态，与可达状态空间相比差多少。
///
/// <para>
/// 它是 P4 第 4 条（"搜索诱导数据、自举重标与反例回灌"）的可测基础。
/// 计划 §10.4 的原话是"状态分布必须包含模型自身访问的新状态与有针对性的反例，
/// **不只沿某个固定策略采样**；候选探索不能永久由当前模型封死"。
/// </para>
/// <para>
/// 那句话如果不量化就只是一句口号。实测（真实诗人内核，视界 1200）：
/// </para>
/// <code>
/// oracle steps=4  oracle-visited states=5
/// all reachable (depth&lt;=2) = 97   unvisited = 94
/// </code>
/// <para>
/// 也就是说**沿最优轨迹采样只看到 5 个状态，另有 94 个永远看不到**。
/// 只沿固定策略采样的训练集因此会有 94% 的可达状态缺失，
/// 而全都在"读数看起来正常"的情况下发生——这是本类型存在的理由。
/// </para>
/// </summary>
public readonly record struct PlanCoverageReport(
    // 采样访问到的不同状态数。
    int VisitedStates,
    // 枚举出的可达状态数（按给定深度）。
    int ReachableStates,
    // 访问到但**不在**可达集合里的状态数（>0 说明枚举不完整，不是覆盖好）。
    int UnreachableVisited,
    // 枚举深度。
    int Depth)
{
    /// <summary>没有采样任何状态。</summary>
    public static PlanCoverageReport Empty { get; } = new(0, 0, 0, 0);

    /// <summary>
    /// 覆盖率 = 访问 / 可达。可达为 0 时返回 <see cref="float.NaN"/>（"没枚举"≠"覆盖率 0"）。
    ///
    /// <para>
    /// 分母为 0 时返回 `NaN` 而不是 0 或 1：前者会把"没枚举"说成"一个都没覆盖"，
    /// 后者会说成"全覆盖"。两种都是把一个未知量当成已知值。
    /// </para>
    /// </summary>
    public readonly float Coverage => ReachableStates <= 0
        ? float.NaN
        : Math.Min(1f, (float)(VisitedStates - UnreachableVisited) / ReachableStates);

    /// <summary>
    /// 这份读数能不能说明问题：可达集合非空、且访问到的状态全都在里面。
    ///
    /// <para>
    /// `UnreachableVisited &gt; 0` 说明"访问到的状态不在我枚举的可达集里"——
    /// 那意味着枚举不完整或两边用了不同的域定义，此时覆盖率没有意义。
    /// </para>
    /// </summary>
    public readonly bool IsMeaningful => ReachableStates > 0 && UnreachableVisited == 0;

    /// <summary>一行可读描述（不含中文）。</summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"visited={VisitedStates} reachable={ReachableStates} unvisited={Math.Max(0, ReachableStates - VisitedStates)} " +
        $"coverage={Coverage:F3} depth={Depth} meaningful={IsMeaningful}");
}

/// <summary>
/// **覆盖测量**：给定一批"访问到的状态"和一份可达枚举，算出覆盖差多少。
///
/// <para>
/// 它只做计数与集合比较，**不产生状态**：产生状态是采样器与探索器的事。
/// 分开的理由是"我采到了什么"与"我该采到什么"必须能独立复核——
/// 若覆盖统计自己也在采样，它就永远能报告"覆盖良好"。
/// </para>
/// </summary>
public static class PlanCoverage
{
    /// <summary>
    /// 测量覆盖。
    ///
    /// <para>
    /// 状态用 <see cref="PlannerState.ComputeCheapKey"/> 做身份：那是仓库里既有的、
    /// 对"可行动状态"的规范键（<c>ValueEquals</c> 用的也是同一套字段）。
    /// 用完整状态比较会让每个节点都要逐字段比 8 KB，而覆盖统计要被反复调用。
    /// </para>
    /// </summary>
    /// <param name="visited">采样/策略实际访问到的状态。</param>
    /// <param name="reachable">枚举出的可达状态。</param>
    /// <param name="depth">枚举深度（只进读数，不参与计算）。</param>
    public static PlanCoverageReport Measure(
        ReadOnlySpan<PlannerState> visited,
        ReadOnlySpan<PlannerState> reachable,
        int depth)
    {
        if (reachable.IsEmpty)
        {
            // 没枚举 ⇒ 覆盖率未知，但访问数仍然是一个可报的事实。
            var visitedOnly = new HashSet<long>();
            for (var index = 0; index < visited.Length; index++)
                visitedOnly.Add(visited[index].ComputeCheapKey());
            return new PlanCoverageReport(visitedOnly.Count, 0, 0, depth);
        }

        var reachableKeys = new HashSet<long>();
        for (var index = 0; index < reachable.Length; index++)
            reachableKeys.Add(reachable[index].ComputeCheapKey());

        var visitedKeys = new HashSet<long>();
        var unreachable = 0;
        for (var index = 0; index < visited.Length; index++)
        {
            var key = visited[index].ComputeCheapKey();
            if (!visitedKeys.Add(key))
                continue;
            if (!reachableKeys.Contains(key))
                unreachable++;
        }

        return new PlanCoverageReport(visitedKeys.Count, reachableKeys.Count, unreachable, depth);
    }

    /// <summary>
    /// 枚举到给定深度的可达状态，写进 <paramref name="destination"/>，返回写入条数。
    ///
    /// <para>
    /// **深度按"层"数，根算第 0 层。** 所以 `depth = 2` 产出的是
    /// "起点 + 它的孩子 + 它的孙辈"，而不是"从起点再展开两次"。
    /// 这个区别踩过一次：同一份域上前者是 97 个状态、后者只有 64 个，
    /// 而两个数都"看起来合理"——所以根必须自己进 destination，不能被当成第 1 层。
    /// </para>
    /// <para>
    /// 它**按状态键去重**（同一个状态可能由不同动作序列到达），并把去重后的状态保留下来
    /// ——覆盖统计需要的是"有哪些状态"，不是"有多少条路径"。
    /// </para>
    /// <para>
    /// 写满时返回 <paramref name="destination"/> 的长度并置 <paramref name="truncated"/>：
    /// 一次缩水的枚举不能自称"看过了全部可达状态"，否则覆盖率的分母是假的。
    /// </para>
    /// </summary>
    public static int EnumerateReachable(
        IPlanningKernel kernel,
        ReadOnlySpan<PlannerState> roots,
        int depth,
        Span<PlannerState> destination,
        Span<PlannerState> scratch,
        Span<PlanAction> candidateBuffer,
        out bool truncated)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        truncated = false;
        if (roots.IsEmpty || destination.IsEmpty || depth <= 0)
            return 0;

        var seen = new HashSet<long>();
        var written = 0;

        // 第 0 层：根自己也要写进 destination（见上面关于深度的说明）。
        var frontier = new List<PlannerState>();
        for (var index = 0; index < roots.Length; index++)
        {
            if (!seen.Add(roots[index].ComputeCheapKey()))
                continue;
            if (written < destination.Length)
                destination[written++] = roots[index];
            else
                truncated = true;
            frontier.Add(roots[index]);
        }

        for (var level = 1; level < depth && frontier.Count > 0; level++)
        {
            var next = new List<PlannerState>();
            foreach (var state in frontier)
            {
                var count = kernel.CandidateActions(state, candidateBuffer, out _);
                for (var index = 0; index < count; index++)
                {
                    if (!kernel.Apply(state, candidateBuffer[index], out var child, out _))
                        continue;
                    if (!seen.Add(child.ComputeCheapKey()))
                        continue;

                    if (written < destination.Length)
                        destination[written++] = child;
                    else
                        truncated = true;

                    next.Add(child);
                }
            }

            frontier = next;
        }

        _ = scratch;
        return written;
    }
}
