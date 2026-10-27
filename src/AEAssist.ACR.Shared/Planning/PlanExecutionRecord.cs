namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 执行 ledger 里的一条记录：**哪一种边界、什么时候、哪个动作、宿主给的哪个尝试**。
///
/// <para>
/// 三时刻在这里是三个独立字段（<see cref="SubmittedAtMs"/> / <see cref="EffectiveAtMs"/> /
/// <see cref="ObservedConfirmedAtMs"/>）。一条记录只填与它 <see cref="Edge"/> 对应的那个时刻，
/// 其余保持 <see cref="PlannerClock.UnknownMs"/>——**不填一个"大概一样"的值**，
/// 否则"提交时刻"与"生效时刻"的差别会被抹平，而那个差别正是机制约束要落对位置的关键。
/// </para>
/// </summary>
public readonly record struct PlanExecutionRecord(
    // 动作。
    PlanAction Action,
    // 宿主发的尝试 id（离线路径由夹具自己发，从 1 起）。
    long AttemptId,
    // 哪一种边界。
    PlanExecutionEdge Edge,
    // 提交时刻；非 Submitted 记录才能保证有值。
    long SubmittedAtMs,
    // 生效时刻；只有 Effective/Confirmed 记录才有值。
    long EffectiveAtMs,
    // 观测到确认的时刻；只有 Confirmed 记录才有值。
    long ObservedConfirmedAtMs,
    // 备注（宿主错误码/诊断）；可为空。
    string? Detail)
{
    /// <summary>这次尝试的动作 id。</summary>
    public int ActionId => Action.ActionId;

    /// <summary>提交边界记录。</summary>
    public static PlanExecutionRecord OnSubmitted(
        in PlanAction action,
        long attemptId,
        long submittedAtMs) => new(action, attemptId, PlanExecutionEdge.Submitted, submittedAtMs, PlannerClock.UnknownMs, PlannerClock.UnknownMs, null);

    /// <summary>生效边界记录（此时还没有确认）。</summary>
    public static PlanExecutionRecord OnEffective(
        in PlanAction action,
        long attemptId,
        long submittedAtMs,
        long effectiveAtMs) => new(action, attemptId, PlanExecutionEdge.Effective, submittedAtMs, effectiveAtMs, PlannerClock.UnknownMs, null);

    /// <summary>确认边界记录。**确认时刻晚于生效时刻是正常的**，两者分别记。</summary>
    public static PlanExecutionRecord OnConfirmed(
        in PlanAction action,
        long attemptId,
        long submittedAtMs,
        long effectiveAtMs,
        long observedConfirmedAtMs) => new(action, attemptId, PlanExecutionEdge.Confirmed, submittedAtMs, effectiveAtMs, observedConfirmedAtMs, null);

    /// <summary>拒绝边界记录。</summary>
    public static PlanExecutionRecord OnRejected(
        in PlanAction action,
        long attemptId,
        long submittedAtMs,
        string? detail) => new(action, attemptId, PlanExecutionEdge.Rejected, submittedAtMs, PlannerClock.UnknownMs, PlannerClock.UnknownMs, detail);

    /// <summary>超时边界记录：**不知道发生没发生**，所以两个时刻都留未知。</summary>
    public static PlanExecutionRecord OnTimedOut(
        in PlanAction action,
        long attemptId,
        long submittedAtMs) => new(action, attemptId, PlanExecutionEdge.TimedOut, submittedAtMs, PlannerClock.UnknownMs, PlannerClock.UnknownMs, null);
}
