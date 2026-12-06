namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一条义务在状态里的槽位：它是哪一条约束、窗口在哪、完成到了哪一步。
///
/// <para>
/// 不用单个 <c>ulong</c> 位图（位图只回答"第 i 条做完了没有"），因为义务要回答三件事，少一件都会让某条链路整段缺失：
/// 窗口（<see cref="StartMs"/>/<see cref="EndMs"/>）——没有它算不出截止时刻，于是
/// <see cref="PlanEventKind.ObligationDeadline"/> 事件与 <see cref="PlanWaitReason.ObligationDeadline"/> 等待都没有生产者；
/// 主体（<see cref="Subject"/>）——没有它，不可行证据只能报"有义务没完成"，报不出是哪一条，而契约要求证据必须点名；
/// 种类（<see cref="Kind"/>）——四种义务的判据本来就不同（动作判生效时刻、效果判覆盖、触发判窗口内第一次成立、
/// 目标面判累计落地次数），压成一格就没法分别求值。
/// </para>
/// <para>
/// <see cref="PlanConstraintKind.RiskBudget"/> 不在这张表里：它不是义务，而是"余量与包络"。塞进来会让
/// "风险超预算"与"义务没完成"在状态上同形，而前者是接受一个已知风险，后者是方案不合法。
/// </para>
/// </summary>
public struct PlanObligationSlot
{
    /// <summary>义务种类（四种合法值，见 <see cref="PlanConstraint.IsObligation"/>）。</summary>
    public PlanConstraintKind Kind;

    /// <summary>
    /// 主体：动作义务是动作 id，效果义务是状态 id，触发要求是被触发那个动作的动作 id
    /// （契约原文是"HP 等条件触发指定动作"，条件本身不在这一格里——谓词是职业/场景知识，状态里装不下）。
    /// <see cref="PlanConstraintKind.TargetObligation"/> 例外：这一格是要求的次数，不是任何 id——
    /// 它的判据是目标身份而不是动作身份，所以它没有主体可点名，那正是它存在的理由。
    /// </summary>
    public int Subject;

    /// <summary>窗口起点（含），战斗毫秒。</summary>
    public long StartMs;

    /// <summary>窗口终点（不含），战斗毫秒。</summary>
    public long EndMs;

    /// <summary>这条义务的完成状态。</summary>
    public PlanObligationState State;

    /// <summary>
    /// 累计型义务要求做几次才满足；非累计型恒 <c>0</c>（"不按次数算"）。
    /// 只有 <see cref="PlanConstraintKind.TargetObligation"/> 用它，且写成独立一格而不是复用 <see cref="Subject"/>：
    /// 那一格在累计型义务里放次数、在动作义务里放动作 id，把"要几次"和"做到第几次"也压进去，
    /// 四个数共用两个位置，任何一处读错都不会有症状。
    /// </summary>
    public int RequiredCount;

    /// <summary>累计型义务已经做到几次；非累计型恒 <c>0</c>，且永远不会被写。</summary>
    public int Progress;

    /// <summary>这个进度凭什么可信（观测/施加/推断）。</summary>
    public PlanFactStamp Stamp;

    /// <summary>这个槽位是否承载一条真实义务。</summary>
    public readonly bool IsUsed => Kind != PlanConstraintKind.ActionBan && EndMs > 0;

    /// <summary>
    /// 这条义务是否按次数算（只有 <see cref="PlanConstraintKind.TargetObligation"/> 是）。
    /// 判据取种类、不取 <c>RequiredCount &gt; 0</c>：后者是数据，而"要求 0 次"与"不是累计型"必须不同形，
    /// 用数据当判据会让前者静默退化成后者。
    /// </summary>
    public readonly bool IsCounting => Kind == PlanConstraintKind.TargetObligation;

    /// <summary>是否已经满足（只有这个状态才算"做完了"）。</summary>
    public readonly bool IsSatisfied => State == PlanObligationState.Satisfied;

    /// <summary>此刻是否还在窗口内（半开区间）。</summary>
    public readonly bool IsOpenAt(long atMs) => atMs >= StartMs && atMs < EndMs;

    /// <summary>
    /// 是否已经错过：窗口在 <paramref name="atMs"/> 之前就结束了还没满足。它与"还没到期"是两件事：
    /// 前者是不可行证据，后者只是还没到。压成一个"未完成"布尔，求解器会把"已经赶不上了"和"还有时间"
    /// 当成同一个状态，于是继续搜一个不可能的解。
    /// </summary>
    public readonly bool IsMissedAt(long atMs) => !IsSatisfied && EndMs <= atMs;

    /// <summary>
    /// 写一条义务（首次登记）。<paramref name="requiredCount"/> 只对
    /// <see cref="PlanConstraintKind.TargetObligation"/> 有意义且必须 <c>&gt;= 1</c>：一条"要 0 次"的义务
    /// 在登记那一刻就已满足，却还占一格且永远不会被标成 <see cref="PlanObligationState.Missed"/>，
    /// 那是一个永远无法失败的义务，比没有它更糟。非累计型传 0，那一格恒 0 才是"不按次数算"的唯一编码。
    /// </summary>
    public void Reset(
        PlanConstraintKind kind,
        int subject,
        long startMs,
        long endMs,
        PlanFactStamp stamp,
        int requiredCount = 0)
    {
        if (!PlannerClock.IsKnown(startMs) || !PlannerClock.IsKnown(endMs))
            throw new ArgumentOutOfRangeException(nameof(startMs), startMs, "An obligation needs a known window.");
        if (endMs <= startMs)
            throw new ArgumentOutOfRangeException(nameof(endMs), endMs, "An obligation window must be non-empty.");
        if (kind == PlanConstraintKind.TargetObligation)
        {
            if (requiredCount < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(requiredCount), requiredCount,
                    "A target obligation must require at least one landed effect.");
        }
        else if (requiredCount != 0)
        {
            // 非累计型带一个次数就是"两个真相"：它会进哈希、进相等判定，却没有任何代码读它。
            throw new ArgumentOutOfRangeException(
                nameof(requiredCount), requiredCount,
                "Only a target obligation carries a required count.");
        }

        Kind = kind;
        Subject = subject;
        StartMs = startMs;
        EndMs = endMs;
        State = PlanObligationState.Pending;
        RequiredCount = requiredCount;
        Progress = 0;
        Stamp = stamp;
    }

    /// <summary>
    /// 标记满足。只能从 Pending / Triggered 过来，重复标记是幂等 no-op。
    /// <see cref="PlanObligationState.Missed"/> 不能被复活：错过是已经发生的事实，允许它变回 Satisfied 会让
    /// <see cref="PlannerState.MissedObligationCount"/> 从 1 变 0、不可行证据静默消失，这是"绝不静默放宽"最严重的一种违反。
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

    /// <summary>
    /// 给累计型义务记一次进展，达到次数时转 <see cref="PlanObligationState.Satisfied"/>。
    /// 已满足 / 已错过的一律不动：已满足还继续加会让 <see cref="Progress"/> 越过 <see cref="RequiredCount"/>，
    /// 意味着"这一格可以被重复计入"，任何按进度做判定的调用方都会跟着漂；已错过不能复活同上。
    /// </summary>
    /// <returns>这次调用有没有真的改变状态（次数增加或转成已满足）。</returns>
    public bool RecordProgress(PlanFactStamp stamp)
    {
        if (!IsCounting)
            return false;
        if (State is PlanObligationState.Satisfied or PlanObligationState.Missed)
            return false;

        Progress++;
        if (Progress >= RequiredCount)
            State = PlanObligationState.Satisfied;
        Stamp = stamp;
        return true;
    }

    /// <summary>清空槽位。</summary>
    public void Clear() => this = default;
}
