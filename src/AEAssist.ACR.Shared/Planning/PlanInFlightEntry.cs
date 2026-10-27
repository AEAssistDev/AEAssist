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

    /// <summary>
    /// 观测到确认的时刻（战斗毫秒）；未确认为 <see cref="PlannerClock.UnknownMs"/>。
    ///
    /// <para>
    /// <b>裁决（P2 阶段评审 N2）：这个字段在<strong>在途项</strong>上恒为
    /// <see cref="PlannerClock.UnknownMs"/>，而那不是缺陷，是两条规则必然的合取。</b>
    /// </para>
    /// <para>两条规则同时成立时它不可能有别的值：</para>
    /// <list type="number">
    /// <item><description>在途表的定义是"<b>还没定论</b>"（<c>CopyInFlightTo</c> 用
    /// <c>HasSettledEdge</c> 跳过已结算的 attempt）；</description></item>
    /// <item><description>有确认记录 ⇒ 已结算。</description></item>
    /// </list>
    /// <para>
    /// 于是"有确认时刻"与"在在途表里"互斥。我在 P2-WP5 里先把它硬写成未知、
    /// 再改成"从记录里找回"、最后又把测试改成断言未知——<b>三次都在迎合实现，
    /// 而不是承认这个字段在在途项上不可达</b>。评审指出这一点是对的。
    /// </para>
    /// <para>
    /// 要让它可达只有两条路，而两条都不是"修一个 bug"：
    /// ① 允许已确认的 attempt 以 <see cref="PlanInFlightState.Confirmed"/> 进在途表
    /// （那要重新定义"在途"= "还没被<b>放弃</b>"而不是"还没定论"）；
    /// ② 分成两张表（在途 / 已确认），把三时刻拆开存。
    /// 两条都改语义，所以留待 P3 裁决；本轮只把不可达写成不可达。
    /// </para>
    /// <para>
    /// 真正需要"确认时刻"的消费者应当直接读执行记录
    /// （<c>PlanExecutionRecord.OnConfirmed</c> 那条），而不是绕道在途表
    /// ——后者在语义上就不该带着已定论的动作。
    /// </para>
    /// </summary>
    public long ObservedConfirmedAtMs;

    /// <summary>在途状态。</summary>
    public PlanInFlightState State;

    /// <summary>这个槽位是否承载一个真实在途动作。</summary>
    public readonly bool IsUsed => State != PlanInFlightState.None && Action.Kind != PlanActionKind.Wait;

    /// <summary>是否已经生效（机制后果已发生）。</summary>
    public readonly bool HasBecomeEffective => State is PlanInFlightState.Effective or PlanInFlightState.Confirmed;

    /// <summary>
    /// 是否已经确认（本地看到了效果）。
    ///
    /// <para>
    /// <b>在今天的在途表里恒假</b>——原因见 <see cref="ObservedConfirmedAtMs"/> 的裁决说明：
    /// 已确认的 attempt 不进在途表。保留这个属性是为了让"将来改成双表"时调用点不必改；
    /// 但它今天<b>不是一个可用的判据</b>，读它永远得到 false。
    /// </para>
    /// </summary>
    public readonly bool IsConfirmed => State == PlanInFlightState.Confirmed;

    /// <summary>是否还在"提交了但未必生效"的悬空期。</summary>
    public readonly bool IsUnsettled => State == PlanInFlightState.Submitted;
}
