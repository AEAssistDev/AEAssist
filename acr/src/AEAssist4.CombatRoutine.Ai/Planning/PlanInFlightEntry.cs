namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一个在途动作。三个时刻分开存是契约的硬要求：<see cref="SubmittedAtMs"/>（宿主接受提交的时刻）、
/// <see cref="EffectiveAtMs"/>（实际生效的时刻）、<see cref="ObservedConfirmedAtMs"/>（本地观测到确认的时刻）。
/// 机制约束落在 <see cref="EffectiveAtMs"/>；确认晚到不得判机制失败，也不得触发重复补招。
/// 已提交未生效（<see cref="PlanInFlightState.Submitted"/>）与已生效未确认（<see cref="PlanInFlightState.Effective"/>）
/// 是两个不同阶段：前者的效果还没发生，后者的效果已经发生、只是本地还没看到确认。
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

    /// <summary>
    /// 观测到确认的时刻（战斗毫秒）；未确认为 <see cref="PlannerClock.UnknownMs"/>。
    ///
    /// <para>
    /// 这个字段在在途项上恒为 <see cref="PlannerClock.UnknownMs"/>，那不是缺陷而是两条规则必然的合取：
    /// 在途表的定义是"还没定论"（<c>CopyInFlightTo</c> 跳过已结算的 attempt），而有确认记录 ⇒ 已结算。
    /// 不要把它改成"从记录里找回"——那是在迎合实现而不是承认它不可达。要让它可达只有两条路
    /// （重新定义"在途"为"还没被放弃"，或分成在途/已确认两张表），两条都改语义。
    /// 真正需要确认时刻的消费者应直接读执行记录（<c>PlanExecutionRecord.OnConfirmed</c>）。
    /// </para>
    /// </summary>
    public long ObservedConfirmedAtMs;

    /// <summary>在途状态。</summary>
    public PlanInFlightState State;

    /// <summary>这个槽位是否承载一个真实在途动作。</summary>
    public readonly bool IsUsed => State != PlanInFlightState.None && Action.Kind != PlanActionKind.Wait;

    /// <summary>是否还在"提交了但未必生效"的悬空期。</summary>
    public readonly bool IsUnsettled => State == PlanInFlightState.Submitted;
}
