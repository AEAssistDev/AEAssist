namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一条义务在状态里的槽位：它是**哪一条**约束、窗口在哪、完成到了哪一步。
///
/// <para>
/// 为什么不是单个 <c>ulong</c> 位图：位图只回答"第 i 条做完了没有"，而义务真正要回答的是三件事，
/// 少一件都会让某条链路整段缺失（P2-WP2 的三条缺口就是这么来的）：
/// </para>
/// <list type="bullet">
/// <item><description><b>窗口</b>（<see cref="StartMs"/>/<see cref="EndMs"/>）：没有它就算不出截止时刻，
/// 于是 <see cref="PlanEventKind.ObligationDeadline"/> 事件与
/// <see cref="PlanWaitReason.ObligationDeadline"/> 等待都没有生产者——"必须在这一刻之前做完"
/// 这句话在状态上无法表达。</description></item>
/// <item><description><b>主体</b>（<see cref="Subject"/>）：没有它，不可行证据只能报"有义务没完成"，
/// 报不出是**哪一条**。契约要求证据必须点名（<see cref="PlanInfeasibilityEvidence.NamesIdentity"/>），
/// 匿名证据会被 <see cref="PlanResult.Validate"/> 拒收。</description></item>
/// <item><description><b>种类</b>（<see cref="Kind"/>）：三种义务的判据本来就不同
/// （动作判生效时刻、效果判覆盖、触发判窗口内第一次成立），压成一格就没法分别求值。</description></item>
/// </list>
/// <para>
/// <b><see cref="PlanConstraintKind.RiskBudget"/> 不在这张表里。</b> 它不是义务
/// （<see cref="PlanConstraint.IsObligation"/> 为假），而是"余量与包络"。塞进义务表会让
/// "风险超预算"与"义务没完成"在状态上同形，而两者的处置完全不同：前者是接受一个已知风险，
/// 后者是方案不合法。
/// </para>
/// </summary>
public struct PlanObligationSlot
{
    /// <summary>义务种类（只有三种合法值，见 <see cref="PlanConstraint.IsObligation"/>）。</summary>
    public PlanConstraintKind Kind;

    /// <summary>
    /// 主体：<see cref="PlanConstraintKind.ActionObligation"/> 是动作 id，
    /// <see cref="PlanConstraintKind.EffectObligation"/> 是状态 id，
    /// <see cref="PlanConstraintKind.TriggerRequirement"/> 是**被触发那个动作**的动作 id
    /// ——契约原文是"HP 等条件触发**指定动作**"（`planner-v1.md:79`、计划 `:172`），
    /// 所以主体是动作，条件本身不在这一格里（它是 <see cref="PlanTriggerCondition"/>，
    /// 因为谓词是职业/场景知识，状态里装不下）。
    /// </summary>
    public int Subject;

    /// <summary>窗口起点（含），战斗毫秒。</summary>
    public long StartMs;

    /// <summary>窗口终点（不含），战斗毫秒。</summary>
    public long EndMs;

    /// <summary>这条义务的完成状态。</summary>
    public PlanObligationState State;

    /// <summary>这个进度凭什么可信（观测/施加/推断）。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一条真实义务。</summary>
    public readonly bool IsUsed => Kind != PlanConstraintKind.ActionBan && EndMs > 0;

    /// <summary>是否已经满足（只有这个状态才算"做完了"）。</summary>
    public readonly bool IsSatisfied => State == PlanObligationState.Satisfied;

    /// <summary>此刻是否还在窗口内（半开区间）。</summary>
    public readonly bool IsOpenAt(long atMs) => atMs >= StartMs && atMs < EndMs;

    /// <summary>
    /// 是否**已经错过**：窗口在 <paramref name="atMs"/> 之前就结束了还没满足。
    ///
    /// <para>
    /// 它与"还没到期"是两件事：前者是不可行证据，后者只是还没到。压成一个"未完成"布尔，
    /// 求解器会把"已经赶不上了"和"还有时间"当成同一个状态，于是继续搜一个不可能的解。
    /// </para>
    /// </summary>
    public readonly bool IsMissedAt(long atMs) => !IsSatisfied && EndMs <= atMs;

    /// <summary>窗口剩下的毫秒数；已过窗口返回 0。</summary>
    public readonly long RemainingMsAt(long atMs) => atMs >= EndMs ? 0 : EndMs - atMs;

    /// <summary>写一条义务（首次登记）。</summary>
    public void Reset(PlanConstraintKind kind, int subject, long startMs, long endMs, PlanFactStamp stamp)
    {
        if (!PlannerClock.IsKnown(startMs) || !PlannerClock.IsKnown(endMs))
            throw new ArgumentOutOfRangeException(nameof(startMs), startMs, "An obligation needs a known window.");
        if (endMs <= startMs)
            throw new ArgumentOutOfRangeException(nameof(endMs), endMs, "An obligation window must be non-empty.");

        Kind = kind;
        Subject = subject;
        StartMs = startMs;
        EndMs = endMs;
        State = PlanObligationState.Pending;
        Stamp = stamp;
    }

    /// <summary>
    /// 标记满足。**只能从 <see cref="PlanObligationState.Pending"/> / <see cref="PlanObligationState.Triggered"/>
    /// 过来**，重复标记是 no-op（幂等）。
    ///
    /// <para>
    /// <b><see cref="PlanObligationState.Missed"/> 不能被复活。</b> 错过是**已经发生的**事实：
    /// 窗口过去而义务没完成，方案就已经不可行了。允许它变回 Satisfied 会让
    /// <see cref="PlannerState.MissedObligationCount"/> 从 1 变 0、
    /// <see cref="PlanObligationEvaluator.CollectMissedEvidence"/> 返回 0 条——
    /// **不可行证据静默消失**，而这是"绝不静默放宽"最严重的一种违反。
    /// </para>
    /// <para>
    /// 这条守卫旧实现只挡了"重复 Satisfy"，漏了 Missed 这一档；而漏掉的那一档正是唯一有后果的一档
    /// （Pending→Satisfied 本来就该发生，Satisfied→Satisfied 是幂等，只有 Missed→Satisfied 是撤销证据）。
    /// </para>
    /// </summary>
    /// <returns>这次调用有没有真的改变状态。</returns>
    public bool Satisfy(PlanFactStamp stamp)
    {
        if (State is PlanObligationState.Satisfied or PlanObligationState.Missed)
            return false;
        State = PlanObligationState.Satisfied;
        Stamp = stamp;
        return true;
    }

    /// <summary>标记触发（只对 <see cref="PlanConstraintKind.TriggerRequirement"/> 有意义）。</summary>
    public void MarkTriggered(PlanFactStamp stamp)
    {
        if (State != PlanObligationState.Pending)
            return;
        State = PlanObligationState.Triggered;
        Stamp = stamp;
    }

    /// <summary>清空槽位。</summary>
    public void Clear() => this = default;
}
