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
    /// <param name="horizonMs">视界。</param>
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
                kernel, starts[index], horizonMs, limits, candidateBuffer, referenceSearch);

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
