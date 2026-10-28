namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **一批起点上的对账报告**：把 <see cref="PlanOracle.Compare"/> 在多起点上跑一遍，
/// 给出 gap 的分布而不是一个数。
///
/// <para>
/// 存在的理由是 P3 的退出条件："**教师质量随预算的变化可测**"。
/// 单个 gap 回答不了那个问题——一个起点上差 30%、另一个差 0%，平均之后是 15%，
/// 而"15%"既不告诉你有没有灾难性个案，也不告诉你两者差在哪。
/// </para>
/// <para>
/// 所以这里记的是**分布**：可比数、不可比数（以及为什么不可比）、最大/最小/平均 gap。
/// 不可比数必须单独报——把它算成 0 会让"很多起点根本没法比较"看起来像"差距很小"。
/// </para>
/// </summary>
public readonly record struct PlanReconcileReport(
    // 参与对账的起点总数。
    int StartCount,
    // 两侧都够格、gap 有意义的起点数。
    int ComparableCount,
    // oracle 侧自证最优的起点数。
    int OptimalityProvenCount,
    // 参照侧可行且没触顶的起点数。
    int ReferenceFeasibleCount,
    // 可比起点上的最大 gap（越大越说明参照点弱）。
    float MaxGap,
    // 可比起点上的最小 gap。
    float MinGap,
    // 可比起点上的平均 gap。
    float MeanGap,
    // 参照解比 oracle 更好的起点数。**必须恒为 0**：那是口径不一致的信号，不是"我们更强"。
    int ReferenceBeatsOracle)
{
    /// <summary>没有任何可比起点时的空报告（不是"差距为零"）。</summary>
    public static PlanReconcileReport Empty { get; } = new(
        StartCount: 0,
        ComparableCount: 0,
        OptimalityProvenCount: 0,
        ReferenceFeasibleCount: 0,
        MaxGap: float.NaN,
        MinGap: float.NaN,
        MeanGap: float.NaN,
        ReferenceBeatsOracle: 0);

    /// <summary>
    /// 这份报告能否支撑"教师质量"的结论。
    ///
    /// <para>
    /// 三条同时成立才够：① 至少有一个可比起点；② **没有**任何一个起点上参照解超过 oracle；
    /// ③ 不可比的比例不超过一半。
    /// </para>
    /// <para>
    /// 第三条的理由：不可比意味着那一侧没自证（截断 / 不可行 / 没分数）。
    /// 半数以上不可比时，"平均差距"只代表一小撮起点，把它当"教师质量"是过度解读。
    /// </para>
    /// </summary>
    public bool SupportsQualityClaim =>
        ComparableCount > 0
        && ReferenceBeatsOracle == 0
        && ComparableCount * 2 >= StartCount;
}

/// <summary>
/// **多起点对账**：在一批起点上跑 oracle 与参照求解器，汇总 gap 分布。
///
/// <para>
/// 它是 P3 "教师质量随预算的变化可测"这句话的执行体：换预算重跑同一条
/// <see cref="Run"/>，比较两份 <see cref="PlanReconcileReport"/> 就能回答
/// "加预算是把差距缩小了，还是只是把不可比变成了可比"。
/// </para>
/// </summary>
public static class PlanReconciler
{
    /// <summary>
    /// 在一批起点上对账。
    /// </summary>
    /// <param name="kernel">两侧共用的内核（域必须同一个，否则 gap 比的不是求解能力）。</param>
    /// <param name="starts">起点集合。</param>
    /// <param name="horizonMs">
    /// **相对时长**（不是绝对时刻）：每个起点的实际视界是 <c>NowMs + horizonMs</c>。
    ///
    /// <para>
    /// 这个语义是必需的，不是选择：多起点时各起点的 <c>NowMs</c> 不同
    /// （采样器实测 5000/5000/600/1200），而 <see cref="PlanOracle.Solve"/> 的
    /// <c>horizonMs</c> 是**绝对时刻**且会校验 <c>horizonMs &gt;= start.NowMs</c>。
    /// 传绝对时刻会让 <c>NowMs=5000</c> 的起点配视界 600 直接抛
    /// <c>ArgumentOutOfRangeException</c>。
    /// </para>
    /// <para>
    /// 单起点调用不受影响：<c>NowMs=0</c> 时 <c>0 + h == h</c>。
    /// </para>
    /// </param>
    /// <param name="limits">两侧共用的上限。</param>
    /// <param name="candidateBuffer">候选缓冲（调用方提供，避免每次分配）。</param>
    /// <param name="referenceSearch">参照求解器。</param>
    public static PlanReconcileReport Run(
        IPlanningKernel kernel,
        ReadOnlySpan<PlannerState> starts,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer,
        IPlanReferenceSolver referenceSearch)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(referenceSearch);

        if (starts.IsEmpty)
            return PlanReconcileReport.Empty;

        var comparable = 0;
        var proven = 0;
        var referenceFeasible = 0;
        var beats = 0;
        var maxGap = float.NegativeInfinity;
        var minGap = float.PositiveInfinity;
        var sum = 0f;

        for (var index = 0; index < starts.Length; index++)
        {
            var report = PlanOracle.Compare(
                // **视界是绝对时刻，所以每个起点要相对它自己算。**
            //
            // P3 终评：采样出来的起点 `NowMs` 各不相同（实测 5000/5000/600/1200），
            // 而 `PlanReconciler.Run` 原来把同一个 `horizonMs` 传给所有起点。
            // 那个参数是**绝对时刻**（`PlanOracle.Solve` 会校验
            // `horizonMs >= start.NowMs`），于是 `NowMs=5000` 的起点配上视界 600
            // 直接抛 `ArgumentOutOfRangeException`。
            //
            // 修法：解释为**相对时长**——每个起点的视界是 `NowMs + horizonMs`。
            // 这与"教师标注某个状态时能看多远"的直觉一致，也保持单起点调用不变
            // （`NowMs=0` 时 `0 + h == h`）。
            kernel, starts[index], starts[index].NowMs + horizonMs, limits, candidateBuffer, referenceSearch);

            if (report.OracleResult.OptimalityProven)
                proven++;

            if (report.ReferenceResult.Status == PlanResultStatus.Feasible
                && report.ReferenceResult.Reward.HasScore
                && !report.ReferenceResult.Statistics.BudgetReached)
            {
                referenceFeasible++;
            }

            if (!report.IsComparable)
                continue;

            comparable++;
            sum += report.Gap;
            if (report.Gap > maxGap)
                maxGap = report.Gap;
            if (report.Gap < minGap)
                minGap = report.Gap;

            // 负 gap = 参照解比自证最优还好。记下来，**不钳到 0**：
            // 钳掉会让口径不一致这个信号彻底消失。
            if (report.Gap < 0f)
                beats++;
        }

        return new PlanReconcileReport(
            StartCount: starts.Length,
            ComparableCount: comparable,
            OptimalityProvenCount: proven,
            ReferenceFeasibleCount: referenceFeasible,
            MaxGap: comparable > 0 ? maxGap : float.NaN,
            MinGap: comparable > 0 ? minGap : float.NaN,
            MeanGap: comparable > 0 ? sum / comparable : float.NaN,
            ReferenceBeatsOracle: beats);
    }
}

/// <summary>
/// **一份预算下的对账读数**，用于"教师质量随预算的变化可测"。
///
/// <para>
/// 计划里 P3 的退出条件写的是"**教师质量随预算的变化可测**"。而
/// <see cref="PlanReconciler.Run"/> 对每个起点只用**一组**上限，于是它能回答
/// "这次对账差距多大"，**回答不了"加预算有没有让差距缩小"**——
/// 后者要的是同一批起点在**多组预算**下的读数，并允许比较它们。
/// </para>
/// <para>
/// 这个类型就是那个"可比较的单位"：预算 + 该预算下的报告 + 可选的 delta。
/// </para>
/// </summary>
public readonly record struct PlanBudgetPoint(
    // 这一档的节点预算。
    int NodeBudget,
    // 这一档的动作数上限。
    int MaxActions,
    // 这一档的对账报告。
    PlanReconcileReport Report)
{
    /// <summary>这一档的中位 gap（无可比起点为 `NaN`）。</summary>
    public readonly float MeanGap => Report.MeanGap;
}

/// <summary>预算扫描的结果：逐档读数，以及"加预算是否改善"的判据。</summary>
public readonly record struct PlanBudgetSweep(PlanBudgetPoint[] Points)
{
    /// <summary>空扫描（没有档位）。</summary>
    public static PlanBudgetSweep Empty { get; } = new([]);

    /// <summary>档位数。</summary>
    public readonly int Count => Points.Length;

    /// <summary>
    /// **加预算是否让结果变好**：可比起点数不减、平均 gap 不增。
    ///
    /// <para>
    /// 两条都要求，因为它们各自可以被一种退化骗过：
    /// </para>
    /// <list type="bullet">
    /// <item><description>只看"可比数不减"：一个把 gap 恒定报 0 的实现也能过；</description></item>
    /// <item><description>只看"gap 不增"：一个把可比数一直报 1 的实现也能过。</description></item>
    /// </list>
    /// <para>
    /// 判据只在**相邻两档都至少有一个可比起点**时成立——否则"从不可比变成可比"
    /// 会被读成"改善"，而那是两件不同的事。
    /// </para>
    /// <para>
    /// <b>它回答的是"没有变差"，不是"确实有响应"。</b> 这两件事必须分开，因为
    /// P3 退出条件要的是后者："教师质量随预算的**变化**可测"。第七次评审的 blocker 就是这个：
    /// 预算跨 16 倍时 `meanGap` 三次都是 20.00，而本属性返回 `true`——
    /// 于是一个**恒定 gap** 的实现与一个**随预算改善**的实现打印完全相同。
    /// 要表达"确实有响应"请用 <see cref="RespondsToBudget"/>。
    /// </para>
    /// </summary>
    public readonly bool ImprovesWithBudget
    {
        get
        {
            if (Points.Length < 2)
                return false;

            // 至少要有**两个**可比档位才谈得上"随预算改善"——一档可比 + 其余不可比
            // 只能说明"某档以后算得出来了"，说明不了趋势。
            var comparablePoints = 0;
            for (var index = 0; index < Points.Length; index++)
            {
                if (Points[index].Report.ComparableCount > 0)
                    comparablePoints++;
            }

            if (comparablePoints < 1)
                return false;

            // **"两档可比"不是前提，"出现过一次从不可比到可比"就够了。**
            //
            // 旧判据要求 `comparablePoints >= 2`，而下面那段注释自己写着
            // "从不可比变成可比是改善"——两者矛盾：最典型的
            // `c=0 → c=1`（预算从不够到刚好够）只有**一档**可比，会被上面那一行
            // 直接判成 `false`，于是那段注释描述的机制永远不可达。
            //
            // 实测（`AFlatCurveIsMonotoneButDoesNotRespond`）：`c=0 → c=2` 的上升曲线
            // 拿到 `ImprovesWithBudget = false`。也就是说**"加预算变好"的最直接证据
            // 反而被判成"没变好"**。
            //
            // 一档比可（其余全不可比）确实说明不了趋势，那由 `RespondsToBudget` 之外的
            // 语境承担；但"至少两档有非零 gap"不是单调性的必要条件。
            for (var index = 1; index < Points.Length; index++)
            {
                var previous = Points[index - 1].Report;
                var current = Points[index].Report;

                if (current.ComparableCount < previous.ComparableCount)
                    return false;

                // **只有可比集相同时才比 `MeanGap`。**
                //
                // 评审两次指出这里：可比集从 1 涨到 4 时，`MeanGap` 也从
                // "那 1 个起点的均值"变成"4 个起点的均值"——**两个数不是同一个
                // 总体的统计量，不可比**。原判据直接比大小，于是把"覆盖率变大"
                // 读成了"变差"，给出反结论。
                //
                // 可比集不同 ⇒ 只承认"覆盖率变高"那半边（上面已判不减），不比均值。
                if (previous.ComparableCount == current.ComparableCount
                    && previous.ComparableCount > 0
                    && current.MeanGap > previous.MeanGap)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// **加预算是否真的改变了某个读数**——"可测的变化"，而不是"没有变差"。
    ///
    /// <para>
    /// 与 <see cref="ImprovesWithBudget"/> 是两件事，且都必须能表达：
    /// </para>
    /// <list type="bullet">
    /// <item><description><see cref="ImprovesWithBudget"/>：单调性——预算更高不会更差。
    /// 一条**恒定**曲线也满足它（没有变差）。</description></item>
    /// <item><description><see cref="RespondsToBudget"/>（本属性）：**确实有响应**——
    /// 覆盖的可比起点数变多，或（在同一可比集上）平均 gap 变小。</description></item>
    /// </list>
    /// <para>
    /// <b>为什么必须分开。</b> P3 退出条件要的是"随预算的**变化**可测"。只看单调性时，
    /// 一个把 `meanGap` 恒定报成同一个数的实现与一个真的随预算改善的实现**打印完全相同**——
    /// 于是那条退出条件被满足得毫无内容。实测反例：预算跨 16 倍、`meanGap` 三次都是 20.00，
    /// `ImprovesWithBudget` 为 `true` 而 `RespondsToBudget` 为 `false`。
    /// </para>
    /// <para>
    /// 预算扫描必须落在**预算真的约束搜索**的那一段，本属性才可能为真。
    /// 同一格上把三档都取在阈值之上，读数必然是一条平线——那不是"教师对预算不敏感"，
    /// 是**这一档没测到**。
    /// </para>
    /// </summary>
    public readonly bool RespondsToBudget
    {
        get
        {
            if (Points.Length < 2)
                return false;

            for (var index = 1; index < Points.Length; index++)
            {
                var previous = Points[index - 1].Report;
                var current = Points[index].Report;

                // ① 覆盖率提高：从"算不出"变成"算得出"。这是最直接的响应证据。
                if (current.ComparableCount > previous.ComparableCount)
                    return true;

                // ② 同一可比集上 gap 变小。用**严格小于**，所以恒定曲线不算响应。
                if (previous.ComparableCount == current.ComparableCount
                    && current.ComparableCount > 0
                    && current.MeanGap < previous.MeanGap)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>
/// **预算扫描**：同一批起点、递增的预算，逐档对账。
///
/// <para>
/// 它是 P3 退出条件"教师质量随预算的变化可测"的执行体。没有它，
/// "加预算有用"这句话只能靠单点读数猜。
/// </para>
/// </summary>
public static class PlanBudgetScanner
{
    /// <summary>
    /// 在一批起点上按递增预算逐档对账。
    /// </summary>
    /// <param name="kernel">内核。</param>
    /// <param name="starts">起点集合（每一档都用**同一批**，否则读数不可比）。</param>
    /// <param name="horizonMs">
    /// **相对时长**（不是绝对时刻）：每个起点的实际视界是 <c>NowMs + horizonMs</c>。
    ///
    /// <para>
    /// 这个语义是必需的，不是选择：多起点时各起点的 <c>NowMs</c> 不同
    /// （采样器实测 5000/5000/600/1200），而 <see cref="PlanOracle.Solve"/> 的
    /// <c>horizonMs</c> 是**绝对时刻**且会校验 <c>horizonMs &gt;= start.NowMs</c>。
    /// 传绝对时刻会让 <c>NowMs=5000</c> 的起点配视界 600 直接抛
    /// <c>ArgumentOutOfRangeException</c>。
    /// </para>
    /// <para>
    /// 单起点调用不受影响：<c>NowMs=0</c> 时 <c>0 + h == h</c>。
    /// </para>
    /// </param>
    /// <param name="budgets">递增的节点预算列表（不递增会被拒绝——那不是一个扫描）。</param>
    /// <param name="maxActions">动作数上限（每档相同，只扫节点预算一个变量）。</param>
    /// <param name="candidateBuffer">候选缓冲。</param>
    /// <param name="referenceSearch">参照求解器。</param>
    /// <param name="destination">输出档位。</param>
    public static PlanBudgetSweep Run(
        IPlanningKernel kernel,
        ReadOnlySpan<PlannerState> starts,
        long horizonMs,
        ReadOnlySpan<int> budgets,
        int maxActions,
        Span<PlanAction> candidateBuffer,
        IPlanReferenceSolver referenceSearch,
        Span<PlanBudgetPoint> destination)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(referenceSearch);

        var count = Math.Min(budgets.Length, destination.Length);
        if (count == 0)
            return PlanBudgetSweep.Empty;

        // **只扫一个变量。** 预算列表必须严格递增——否则"这一档比上一档好"
        // 可能只是顺序不同，而不是预算不同。
        for (var index = 1; index < count; index++)
        {
            if (budgets[index] <= budgets[index - 1])
                throw new ArgumentOutOfRangeException(
                    nameof(budgets),
                    budgets[index],
                    "A budget sweep needs strictly increasing budgets; otherwise the comparison is meaningless.");
        }

        var points = new PlanBudgetPoint[count];
        for (var index = 0; index < count; index++)
        {
            var limits = PlanOracleLimits.Small with
            {
                NodeBudget = budgets[index],
                MaxActions = maxActions
            };

            var report = PlanReconciler.Run(
                kernel, starts, horizonMs, limits, candidateBuffer, referenceSearch);

            points[index] = new PlanBudgetPoint(budgets[index], maxActions, report);
        }

        return new PlanBudgetSweep(points);
    }
}
