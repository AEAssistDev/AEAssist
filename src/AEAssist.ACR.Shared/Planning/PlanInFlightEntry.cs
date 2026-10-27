namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一个在途动作。**三个时刻分开存**是契约的硬要求（<c>docs/contracts/planner-v1.md</c> "时间与时钟"）：
/// <see cref="SubmittedAtMs"/>（宿主接受提交的时刻）、<see cref="EffectiveAtMs"/>（实际生效的时刻）、
/// <see cref="ObservedConfirmedAtMs"/>（本地观测到确认的时刻）。
///
/// <para>
/// 机制约束落在 <see cref="EffectiveAtMs"/>；确认晚到不得判机制失败，也不得触发重复补招。
/// 这正是"在途动作必须纳入预测，避免重复使用与错误恢复资源"（计划 §8.3）的落地形状。
/// </para>
/// <para>
/// 已提交未生效（<see cref="State"/> = <see cref="PlanInFlightState.Submitted"/>）与
/// 已生效未确认（<see cref="PlanInFlightState.Effective"/>）是两个不同阶段：
/// 前者的效果**还没发生**，后者的效果**已经发生、只是本地还没看到确认**。
/// </para>
/// </summary>
public struct PlanInFlightEntry
{
    /// <summary>动作。</summary>
    public PlanAction Action;

    /// <summary>宿主发回的尝试 id；0 表示宿主没给（离线路径）。</summary>
    public long AttemptId;

    /// <summary>提交时刻（战斗毫秒）。</summary>
    public long SubmittedAtMs;

    /// <summary>预计/实际的生效时刻（战斗毫秒）。</summary>
    public long EffectiveAtMs;

    /// <summary>观测到确认的时刻（战斗毫秒）；未确认为 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long ObservedConfirmedAtMs;

    /// <summary>在途状态。</summary>
    public PlanInFlightState State;

    /// <summary>这个槽位是否承载一个真实在途动作。</summary>
    public readonly bool IsUsed => State != PlanInFlightState.None && Action.Kind != PlanActionKind.Wait;

    /// <summary>是否已经生效（机制后果已发生）。</summary>
    public readonly bool HasBecomeEffective => State is PlanInFlightState.Effective or PlanInFlightState.Confirmed;

    /// <summary>是否已经确认（本地看到了效果）。</summary>
    public readonly bool IsConfirmed => State == PlanInFlightState.Confirmed;

    /// <summary>是否还在"提交了但未必生效"的悬空期。</summary>
    public readonly bool IsUnsettled => State == PlanInFlightState.Submitted;
}
