namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// **读一次转移的三段拆账**。用委托而不是接口方法，是因为"能不能拆账"不是每个内核都承担的义务：
/// 拆账口径（直伤 / DoT / 队伍）属于**职业的奖励模型**，而 <see cref="IPlanningKernel"/> 是通用的。
///
/// <para>
/// 返回 <see cref="PlanRewardSplit.Unreadable"/> 表示"这一刻拆不出来"。**不许**用全零顶替：
/// 全零会被下游读成"这一段确实没有"，而它与"我不知道"要分开处理（见 <see cref="PlanRewardSplit"/>）。
/// </para>
/// </summary>
public delegate PlanRewardSplit PlanRewardSplitReader(
    in PlannerState before,
    in PlanAction action,
    long fromMs,
    long toMs);

/// <summary>
/// **累计版拆账**：沿着一条**整条轨迹**把每一段转移的三段拆账加起来，并逐段与内核自己算的
/// <see cref="IPlanningKernel.RewardOfTransition"/> 对齐。
///
/// <para>
/// 单段拆账（<see cref="PlanRewardSplit"/>）只回答"这一发值多少、其中多少是直伤"。它有一个致命盲区：
/// **每一段都对得上，加起来仍然可能对不上**——区间端点算错一次（例如把
/// <c>[生效时刻, 父 + 6 秒)</c> 与续跑的首段重叠），单段等式照样成立，总数却多记了一笔。
/// 这个类型存在的理由就是把"总数"也变成一条逐段可查的等式：
/// <c>Direct + Dot + Party + 未归因 = 内核总数</c>，而 <c>未归因</c> 必须逐位为 0。
/// </para>
/// <para>
/// <b>为什么 <c>HorizonScore</c> 记进 <c>Dot</c>、<c>TerminalValue</c> 不记。</b>
/// 视界末端的 <c>HorizonScore</c> 在这个奖励模型里是"已经挂上的 DoT 在剩余窗口里的跳"，
/// 它确实是一笔**赚到的**被动收益，归类到 <c>Dot</c> 是如实的。而 <c>TerminalValue</c>
/// 是"视界之外的估值"——它不是这条轨迹赚到的钱，是估计出来的未来。
/// 把估值混进 ledger 正是本仓反复禁止的形状（"审计里恒假"那一类），所以它单独一列，
/// 且不参与 <c>未归因</c> 的判据。
/// </para>
/// <para>
/// 区间口径与内核一致：<c>[fromMs, toMs)</c> 半开，直接交给内核，本类型不自己猜。
/// </para>
/// </summary>
public static class PlanCumulativeLedger
{
    /// <summary>
    /// 沿 <paramref name="steps"/> 走一遍，返回逐段读数与总数。
    ///
    /// <para>
    /// 每一步都做两件事：拿内核的 <see cref="IPlanningKernel.RewardOfTransition"/> 当**参照总数**，
    /// 拿 <paramref name="splitOf"/> 当**三段账**，记下 <c>三段和 − 参照</c>。这个残差是逐段的
    /// "未归因"，正常情况下恒为 0；不为 0 就说明拆账与总数不是同一笔账。
    /// </para>
    /// <para>
    /// 任何一步读不出（内核拒绝、动作非法、末端收益 NaN）都直接判不可用——
    /// 一条轨迹**中间断掉**时，把它前面的部分当结论比整体判不可用更危险。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核（必须纯）。</param>
    /// <param name="splitOf">拆账读数；与内核共用同一套区间口径。</param>
    /// <param name="start">起点。</param>
    /// <param name="steps">轨迹（推进步与动作步混排）。</param>
    /// <param name="horizonMs">视界终点（绝对时刻）。</param>
    /// <param name="source">机会节点的世界线；<c>null</c> = 求积档（与 <see cref="PlanIndependentReplay"/> 同一条路）。</param>
    public static PlanCumulativeLedgerResult TryAccumulate(
        IPlanningKernel kernel,
        PlanRewardSplitReader splitOf,
        in PlannerState start,
        ReadOnlySpan<PlanStep> steps,
        long horizonMs,
        IPlanRandomSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(splitOf);

        var state = start;

        // **与 `PlanIndependentReplay` 同一条口径把视界裁进状态，并如实报出裁没裁。**
        //
        // 不裁的话 `EstimateTerminalValue` 在"战斗还会继续"时返回 NaN，于是整条 ledger 的
        // 未归因恒为 NaN——那不是"对上了"，是"读不出"。裁了才能让 `TerminalValue` 可读
        // （裁过的状态终点就是视界，`TerminalValue` 在那里返回 0），三段账与内核总数
        // 才在同一张表上。
        var isTruncated = PlanScoringWindow.Prepare(ref state, horizonMs);

        var readings = new PlanLedgerStepReading[steps.Length];
        var direct = 0f;
        var dot = 0f;
        var party = 0f;
        var reference = 0f;
        var firstMisaligned = -1;

        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            var fromMs = state.NowMs;
            PlanRewardSplit split;
            float transition;
            long toMs;

            if (step.IsAdvance)
            {
                if (step.AdvancedToMs <= state.NowMs)
                    return PlanCumulativeLedgerResult.Unusable(start.NowMs, index);

                var advanced = kernel.AdvanceTo(state, step.AdvancedToMs, source, events: null);
                if (!advanced.IsValid)
                    return PlanCumulativeLedgerResult.Unusable(start.NowMs, index);

                // 与 `IPlanningKernel.AdvanceTo` 的默认实现对同一段区间的计价口径一致：
                // 推进步没有动作，`action` 传 `default`，区间是 `[before.NowMs, after.NowMs)`。
                toMs = advanced.NextState.NowMs;
                transition = kernel.RewardOfTransition(state, default, advanced.NextState, fromMs, toMs);
                split = splitOf(in state, default, fromMs, toMs);
                state = advanced.NextState;
            }
            else
            {
                if (!kernel.Apply(state, step.Action, source, out var next, out var effectiveAtMs))
                    return PlanCumulativeLedgerResult.Unusable(start.NowMs, index);

                // **区间终点取 `effectiveAtMs`**，不是"父状态 + 固定窗口"。
                // 取固定窗口会把生效之后的被动收益重复记进下一段（P2.2 实测过：那样
                // `teacher` 会低于 `rollout`，看似"贪心赢过最优"，其实是双重记账）。
                toMs = effectiveAtMs;
                transition = kernel.RewardOfTransition(state, step.Action, next, fromMs, toMs);
                split = splitOf(in state, step.Action, fromMs, toMs);
                state = next;
            }

            if (!split.IsKnown || float.IsNaN(transition))
                return PlanCumulativeLedgerResult.Unusable(start.NowMs, index);

            var alignment = split.Total - transition;
            // 残差用相对阈值判：一条轨迹跑几十步，浮点累加的尾巴远小于 1e-3 的相对量。
            if (firstMisaligned < 0 && MathF.Abs(alignment) > AlignmentTolerance * MathF.Max(1f, MathF.Abs(transition)))
                firstMisaligned = index;

            readings[index] = new PlanLedgerStepReading(
                Index: index,
                FromMs: fromMs,
                ToMs: toMs,
                IsAdvance: step.IsAdvance,
                ActionId: step.IsAdvance ? 0 : step.Action.ActionId,
                Split: split,
                Transition: transition,
                Alignment: alignment);

            direct += split.Direct;
            dot += split.Dot;
            party += split.Party;
            reference += transition;
        }

        // 视界末端的被动收益是一笔**赚到的**跳，归 `Dot`；估值不进货。
        var horizonScore = kernel.HorizonScore(state, horizonMs);
        if (float.IsNaN(horizonScore))
            return PlanCumulativeLedgerResult.Unusable(start.NowMs, steps.Length);
        dot += horizonScore;

        // 估值：读不出不判失败（它在截断窗口上本来就可能是 NaN），但要如实带出去——
        // 一个 NaN 的 `TerminalValue` 不能被我在这里悄悄写成 0。
        var terminalValue = kernel.EstimateTerminalValue(state, horizonMs);

        return new PlanCumulativeLedgerResult(
            Steps: readings,
            Direct: direct,
            Dot: dot,
            Party: party,
            HorizonScore: horizonScore,
            TerminalValue: terminalValue,
            ReferenceTotal: reference,
            StepAlignmentTotal: SumAlignments(readings),
            FirstMisalignedIndex: firstMisaligned,
            EndMs: state.NowMs,
            EndKey: state.ComputeCheapKey(),
            IsUsable: true,
            IsTruncated: isTruncated);
    }

    /// <summary>
    /// 单段"三段和 == 内核总数"的判据阈值（相对量）。
    ///
    /// <para>
    /// 取 1e-3 而不是逐位相等：拆账里有一次除法（<c>direct·(f−1)/f</c>），
    /// 在 300 这样的量级上相对误差是 1e-7 级；1e-3 留了四个数量级的余量，
    /// 同时仍能抓住"漏了一段"这种 1% 以上的错账。
    /// </para>
    /// </summary>
    public const float AlignmentTolerance = 1e-3f;

    private static float SumAlignments(ReadOnlySpan<PlanLedgerStepReading> readings)
    {
        var total = 0f;
        for (var index = 0; index < readings.Length; index++)
            total += readings[index].Alignment;
        return total;
    }
}

/// <summary>累计拆账里的一段读数。</summary>
/// <param name="Index">第几步（0 起）。</param>
/// <param name="FromMs">区间起点。</param>
/// <param name="ToMs">区间终点（动作步 = 生效时刻）。</param>
/// <param name="IsAdvance">是推进步还是动作步。</param>
/// <param name="ActionId">动作 id；推进步为 0。</param>
/// <param name="Split">内核给的三段账。</param>
/// <param name="Transition">内核自己算的这一段总数（拆账的参照）。</param>
/// <param name="Alignment">三段和 − 参照。正常恒为 0，它就是逐段的"未归因"。</param>
public readonly record struct PlanLedgerStepReading(
    int Index,
    long FromMs,
    long ToMs,
    bool IsAdvance,
    int ActionId,
    PlanRewardSplit Split,
    float Transition,
    float Alignment);

/// <summary>
/// 一条轨迹的累计账：三段总数、内核参照总数、逐段未归因、以及**整条的未归因**。
///
/// <para>
/// <see cref="Unattributed"/> 的定义是
/// <c>ReferenceTotal + HorizonScore + TerminalValue − (Direct + Dot + Party)</c>。
/// 它不是"差一点点没关系"的残余，而是 P0.5 的判据本体：**必须为 0**。
/// </para>
/// <para>
/// 它代数上等于 <see cref="StepAlignmentTotal"/>（逐段残差之和）——后者已经在每一段上检查过，
/// 前者是整条轨迹的复核。两个都打印，是因为"每段都对但总数不对"这件事只能靠总数这一条抓。
/// </para>
/// <para>
/// <b><see cref="IsTruncated"/> 的含义与 <see cref="PlanIndependentReplayResult.IsTruncated"/> 一致</b>：
/// 为真表示视界早于真实战斗终点（或终点未知），<see cref="KernelTotal"/> 里没有"视界之后"的钱，
/// 只是下界。为假时那个 0 才是真的 0。
/// </para>
/// </summary>
public readonly record struct PlanCumulativeLedgerResult(
    IReadOnlyList<PlanLedgerStepReading> Steps,
    float Direct,
    float Dot,
    float Party,
    float HorizonScore,
    float TerminalValue,
    float ReferenceTotal,
    float StepAlignmentTotal,
    int FirstMisalignedIndex,
    long EndMs,
    long EndKey,
    bool IsUsable,
    bool IsTruncated = false)
{
    /// <summary>三段之和（ledger 侧的"这条轨迹赚了多少"）。</summary>
    public float LedgerTotal => Direct + Dot + Party;

    /// <summary>
    /// 内核侧**记进来的**总数：累计区间收益 + 视界剩余。
    ///
    /// <para>
    /// **不含 <see cref="TerminalValue"/>。** 那一位是"视界之外还值多少"的**估值**，
    /// 它不是这条轨迹赚到的钱；把它加进来会让下面的 <see cref="Unattributed"/> 恒等于它，
    /// 而"未归因 = 估值"在读数上与"未归因 = 漏记"同形——正是要禁止的形状。
    /// 需要含估值的分（与 <see cref="PlanIndependentReplay"/> 同口径）用 <see cref="EstimatedTotal"/>。
    /// </para>
    /// </summary>
    public float KernelTotal => ReferenceTotal + HorizonScore;

    /// <summary>含视界外估值的总分（<see cref="PlanIndependentReplayResult.Score"/> 的同口径对照）。</summary>
    public float EstimatedTotal => KernelTotal + TerminalValue;

    /// <summary>
    /// 整条轨迹的未归因：内核记进来的总数 − 三段账。**必须为 0**。
    /// </summary>
    public float Unattributed => KernelTotal - LedgerTotal;

    /// <summary>逐段未归因是否都在容差内。</summary>
    public bool StepsAligned => FirstMisalignedIndex < 0 && IsUsable;

    /// <summary>不可用的结果：只保留"断在第几步"，其余全是 NaN（不是 0）。</summary>
    public static PlanCumulativeLedgerResult Unusable(long atMs, int failedStep) =>
        new(
            Steps: [],
            Direct: float.NaN,
            Dot: float.NaN,
            Party: float.NaN,
            HorizonScore: float.NaN,
            TerminalValue: float.NaN,
            ReferenceTotal: float.NaN,
            StepAlignmentTotal: float.NaN,
            FirstMisalignedIndex: failedStep,
            EndMs: atMs,
            EndKey: 0L,
            IsUsable: false);
}
