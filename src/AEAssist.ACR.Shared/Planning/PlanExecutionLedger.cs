namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 执行反馈 ledger：把"提交 / 生效 / 确认 / 拒绝 / 超时"五种边界**分别**记账，
/// 并回答"能不能再提交同一动作"。
///
/// <para>
/// 这是 P0 里唯一**有状态**的东西，且它的状态只来自外部事件（宿主/世界），不由规划器自己编。
/// 它存在是为了让"本地确认晚到不得判机制失败、不得重复补招"这条契约有一个可执行、可测试的落点：
/// <see cref="CanResubmit"/> 是那条规则的实现，<see cref="PlanExecutionEdge"/>
/// 的每一种都会给出不同的回答。
/// </para>
/// <para>
/// **判定只看最新的那次尝试。** 同一个动作可以被打多次（重试），每次有独立的 <see cref="PlanExecutionRecord.AttemptId"/>
/// 与自己的边集。旧的失败（拒绝/超时）不能污染新的在途提交，否则一次拒绝就会让后续每一次都"看起来已解禁"；
/// 反过来，旧的确认也不能永久锁死这个动作，否则重试成功后永远发不出去。
/// 把历史摊平成一个布尔集合，正是这两种错法的共同来源。
/// </para>
/// <para>
/// ledger 不读时钟：所有时刻由调用方传入（与内核同一纪律）。它也不分配：
/// 记录写进定长缓冲，满了抛。
/// </para>
/// </summary>
public sealed class PlanExecutionLedger
{
    // ledger 容量：在途动作上限 × 4（错误恢复需要看到"刚刚作废的那一条"）。
    private const int Capacity = PlanCapacity.InFlight * 4;

    private readonly PlanExecutionRecord[] _records = new PlanExecutionRecord[Capacity];
    private int _count;

    /// <summary>ledger 里当前记录数。</summary>
    public int Count => _count;

    /// <summary>按只读视图取全部记录（按加入顺序）。</summary>
    public ReadOnlySpan<PlanExecutionRecord> Records => _records.AsSpan(0, _count);

    /// <summary>
    /// 记一条边界。同一个动作可以有多条记录（提交 → 生效 → 确认是三条），
    /// 但**同一次尝试的同一类边界最多一条**：重复记同一条边说明调用方把两个来源当成一件事，
    /// 这是 bug 而不是噪声。
    /// </summary>
    public void Record(in PlanExecutionRecord record)
    {
        if (_count >= Capacity)
            throw new InvalidOperationException("Execution ledger is full; P0 has no eviction policy that would not lose evidence.");
        for (var index = 0; index < _count; index++)
        {
            var existing = _records[index];
            if (existing.AttemptId == record.AttemptId && existing.Edge == record.Edge)
                throw new InvalidOperationException($"Execution edge {record.Edge} recorded twice for attempt {record.AttemptId}.");
        }

        _records[_count++] = record;
    }

    /// <summary>按尝试 id 找最后一条记录的下标；找不到返回 -1。</summary>
    public int FindLast(long attemptId)
    {
        for (var index = _count - 1; index >= 0; index--)
        {
            if (_records[index].AttemptId == attemptId)
                return index;
        }

        return -1;
    }

    /// <summary>
    /// 找出某个动作**最新的那次尝试**的 id；没有记录返回 0。
    ///
    /// <para>
    /// "最新"按记录加入顺序定，不按时刻：ledger 不假设调用方一定会把时刻按序传进来，
    /// 而加入顺序是 ledger 自己保证的事实。0 不会与真实尝试 id 撞车（尝试 id 从 1 起）。
    /// </para>
    /// </summary>
    public long FindLatestAttempt(int actionId)
    {
        for (var index = _count - 1; index >= 0; index--)
        {
            if (_records[index].ActionId == actionId)
                return _records[index].AttemptId;
        }

        return 0;
    }

    /// <summary>
    /// 判定"能不能再提交一次 <paramref name="actionId"/>"。**这是防重复补招的核心规则**。
    ///
    /// <para>
    /// 只考察该动作**最新的一次尝试**，在该次尝试自己的边集上按优先级判：
    /// </para>
    /// <list type="number">
    /// <item><description>已确认 → 拒绝（它真的打出去了，再发就是双发）。</description></item>
    /// <item><description>已生效未确认 → 拒绝（效果已经发生，只是本地没看到确认；这正是
    /// "确认晚到不得触发重复补招"要挡住的情形）。</description></item>
    /// <item><description>已提交未生效 → 拒绝（还在悬空期，再发可能变成两发）。</description></item>
    /// <item><description>被拒绝 → 允许重试。</description></item>
    /// <item><description>超时 → 允许，但必须显式按重试处理（<see cref="PlanResubmitDecision.AllowedAfterTimeoutRetry"/>），
    /// 因为"发生了没有"无从判断。</description></item>
    /// <item><description>没有记录 → 允许。</description></item>
    /// </list>
    /// </summary>
    public PlanResubmitDecision CanResubmit(int actionId)
    {
        var attemptId = FindLatestAttempt(actionId);
        if (attemptId == 0)
            return PlanResubmitDecision.Allowed;

        // 只在这一堆记录里数（它们全都属于同一次尝试）。
        var hasSubmitted = false;
        var hasEffective = false;
        var hasConfirmed = false;
        var hasRejected = false;
        var hasTimedOut = false;

        for (var index = 0; index < _count; index++)
        {
            var record = _records[index];
            if (record.AttemptId != attemptId || record.ActionId != actionId)
                continue;
            switch (record.Edge)
            {
                case PlanExecutionEdge.Submitted:
                    hasSubmitted = true;
                    break;
                case PlanExecutionEdge.Effective:
                    hasEffective = true;
                    break;
                case PlanExecutionEdge.Confirmed:
                    hasConfirmed = true;
                    break;
                case PlanExecutionEdge.Rejected:
                    hasRejected = true;
                    break;
                case PlanExecutionEdge.TimedOut:
                    hasTimedOut = true;
                    break;
                default:
                    break;
            }
        }

        // 结论优先：确认 > 生效未确认 > 悬空提交。
        if (hasConfirmed)
            return PlanResubmitDecision.BlockedByConfirmed;
        if (hasEffective)
            return PlanResubmitDecision.BlockedByInFlight;
        // 拒绝/超时是对提交的结论，不再是"悬空"。它们只影响同一次尝试，不会外溢到新尝试。
        if (hasSubmitted && !hasRejected && !hasTimedOut)
            return PlanResubmitDecision.BlockedByInFlight;
        if (hasTimedOut)
            return PlanResubmitDecision.AllowedAfterTimeoutRetry;
        if (hasRejected)
            return PlanResubmitDecision.AllowedAfterRejection;
        return PlanResubmitDecision.Allowed;
    }

    /// <summary>清空 ledger（新战斗/重载时用；不是"遗忘证据"，而是换了一份新的记录）。</summary>
    public void Reset() => _count = 0;

    /// <summary>
    /// 从 ledger 推导规划状态里的在途槽位（三时刻与状态机）。
    ///
    /// <para>
    /// 这是"执行历史 → 规划状态"的唯一转换点：在途动作必须以**同样的三个时刻**进状态，
    /// 否则搜索里看到的"已提交但未生效"和实际 ledger 就对不上。
    /// </para>
    /// </summary>
    /// <summary>
    /// 按 attemptId 找回**确认时刻**；没确认过返回 <see cref="PlannerClock.UnknownMs"/>。
    ///
    /// <para>
    /// 为什么按 attemptId 而不是读当前记录：提交、生效、确认是**三条**记录（同一 attempt），
    /// 而 <see cref="CopyInFlightTo"/> 只在提交/生效那两条上建在途项。
    /// 读当前记录的话，确认时刻永远是未知——那正是"三时刻链断在最后一跳"的形状。
    /// </para>
    /// <para>
    /// 同一 attempt 有多条确认记录时取**最早**那条：确认是"第一次被观测到"，之后的是重复观测。
    /// </para>
    /// </summary>
    /// <summary>该 attempt **第一条**记录的下标；没有返回 -1。</summary>
    ///
    /// <para>
    /// 用它做"每 attempt 只在途一次"的判据：第一条是提交时刻的权威来源，
    /// 后续的生效/确认记录是同一个 attempt 的其它边界，不该各建一条在途项。
    /// </para>
    private int FindFirstIndex(long attemptId)
    {
        for (var index = 0; index < _count; index++)
        {
            if (_records[index].AttemptId == attemptId)
                return index;
        }

        return -1;
    }
    /// <summary>按 attemptId 找**生效时刻**；没有返回 <see cref="PlannerClock.UnknownMs"/>。</summary>
    ///
    /// <para>
    /// 生效时刻在 <see cref="PlanExecutionEdge.Effective"/> / <see cref="PlanExecutionEdge.Confirmed"/>
    /// 那两条记录上，提交那条没有它。所以"每 attempt 建一条在途项"之后，
    /// 必须按 attemptId 把它找回来，否则三时刻里的第二段会断。
    /// </para>
    private long FindEffectiveAt(long attemptId)
    {
        for (var index = 0; index < _count; index++)
        {
            var record = _records[index];
            if (record.AttemptId != attemptId || !PlannerClock.IsKnown(record.EffectiveAtMs))
                continue;
            return record.EffectiveAtMs;
        }

        return PlannerClock.UnknownMs;
    }
    private long FindConfirmedAt(long attemptId)
    {
        var confirmedAt = PlannerClock.UnknownMs;
        for (var index = 0; index < _count; index++)
        {
            var record = _records[index];
            if (record.AttemptId != attemptId || record.Edge != PlanExecutionEdge.Confirmed)
                continue;
            if (!PlannerClock.IsKnown(record.ObservedConfirmedAtMs))
                continue;
            if (!PlannerClock.IsKnown(confirmedAt) || record.ObservedConfirmedAtMs < confirmedAt)
                confirmedAt = record.ObservedConfirmedAtMs;
        }

        return confirmedAt;
    }

    /// <summary>
    /// 把 ledger 里的在途事实写进规划状态。**这是"执行历史 → 规划状态"的唯一转换点。**
    ///
    /// <para>
    /// 三件事必须都对，任何一件错都会让搜索看到的事实与 ledger 不一致：
    /// </para>
    /// <list type="number">
    /// <item><description><b>每个 attempt 只建一条**（不是每条记录一条）。** 提交 / 生效 / 确认 / 拒绝 / 超时
    /// 是同一个 attempt 的多条记录；按记录逐条建项会把 `InFlightCount` 数虚高，
    /// 而 `<see cref="PlanExecutionLedger.CanResubmit"/>` 用的是"最新 attempt"口径——
    /// 两个消费者、两个答案。</description></item>
    /// <item><description><b>状态取自该 attempt 的**最终**边界</b>，不是第一条记录的边界。
    /// 只看第一条会让"已被宿主拒绝"和"超时未确认"在状态里都显示成 `Submitted`——
    /// 于是 `PlanInFlightState.Rejected` / `TimedOut` 永远没有生产者，
    /// 而那两档正是这个状态机存在的理由。</description></item>
    /// <item><description><b>三个时刻全长可达</b>：提交 / 生效 / 确认分别从对应记录取，
    /// 硬写未知会让链路断在最后一跳。</description></item>
    /// </list>
    /// </summary>
    public void CopyInFlightTo(ref PlannerState state)
    {
        state.InFlightCount = 0;

        // 按 attemptId 分组：每个 attempt 只写一条，状态取它的最终边界。
        for (var index = 0; index < _count && state.InFlightCount < PlanCapacity.InFlight; index++)
        {
            var record = _records[index];

            // 每个 attempt 只在它的**第一条**记录上被处理一次。
            if (FindFirstIndex(record.AttemptId) != index)
                continue;

            // **只有仍然待决的 attempt 才算在途。**
            //
            // 判据是"没有任何**结算边界**"（确认 / 拒绝 / 超时）。只看"这条记录的 Edge
            // 是 Submitted 或 Effective"是不够的：一次被拒绝的 attempt 也有它的提交记录，
            // 于是它会以 `Submitted` 的身份出现在状态里——而 ledger 那边 `CanResubmit`
            // 说的是 `AllowedAfterRejection`。**两个消费者、两个答案。**
            //
            // 已结算的 attempt **不**在这里建项：既有契约
            // `ExecutionFeedbackTests.SettledEdgesDoNotBecomeInFlight` 就是这条，
            // 而"在途"的定义本来就是"还没定论"。
            if (HasSettledEdge(record.AttemptId))
                continue;

            state.InFlight[state.InFlightCount++] = new PlanInFlightEntry
            {
                Action = record.Action,
                AttemptId = record.AttemptId,
                SubmittedAtMs = record.SubmittedAtMs,
                EffectiveAtMs = FindEffectiveAt(record.AttemptId),
                ObservedConfirmedAtMs = FindConfirmedAt(record.AttemptId),
                // 待决状态下只有两档可能是真的：已生效 / 仅提交。
                State = PlannerClock.IsKnown(FindEffectiveAt(record.AttemptId))
                    ? PlanInFlightState.Effective
                    : PlanInFlightState.Submitted
            };
        }
    }

    /// <summary>
    /// 该 attempt 是否已经有**结算边界**（确认 / 拒绝 / 超时）。
    ///
    /// <para>
    /// 有结算边界就不是在途：`CopyInFlightTo` 只写还没定论的那些。
    /// 这条判据与 `CanResubmit` 的口径一致——两者都问"这次还有没有下文"，
    /// 而不一致正是评审抓到的"两个消费者、两个答案"。
    /// </para>
    /// </summary>
    private bool HasSettledEdge(long attemptId)
    {
        for (var index = 0; index < _count; index++)
        {
            var record = _records[index];
            if (record.AttemptId != attemptId)
                continue;
            if (record.Edge is PlanExecutionEdge.Confirmed
                or PlanExecutionEdge.Rejected
                or PlanExecutionEdge.TimedOut)
            {
                return true;
            }
        }

        return false;
    }
}
