namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 在途动作的状态机状态：提交、生效、确认、拒绝、超时分开记账，任何一个阶段都不许被另一个冒充。
///
/// <para>
/// 但"分开记账"不等于"五档都在在途表里有生产者"。在途表的定义是"还没定论"
/// （<see cref="PlanExecutionLedger.CopyInFlightTo"/> 用 <c>HasSettledEdge</c> 跳过已结算的 attempt），于是只有
/// <see cref="Submitted"/> / <see cref="Effective"/> 有生产者；<see cref="Confirmed"/> / <see cref="Rejected"/> /
/// <see cref="TimedOut"/> 三者都是"已定论"，不进在途表，保留它们只是为了让状态机对读完，那三个值读不到，
/// 任何依赖它们的判据恒为某个常量。这不是"忘了实现"：让它们可达要重新定义"在途"或分成两张表，两条都改语义。
/// </para>
/// </summary>
public enum PlanInFlightState : byte
{
    /// <summary>槽位为空。</summary>
    None = 0,

    /// <summary>已提交、尚未生效（宿主接受了，效果还没发生）。待决。</summary>
    Submitted = 1,

    /// <summary>已生效、尚未确认（效果发生了，本地还没看到确认）。待决。</summary>
    Effective = 2,

    /// <summary>已确认（本地观测到了效果）。零生产者：已确认 ⇒ 已定论 ⇒ 不进在途表。</summary>
    Confirmed = 3,

    /// <summary>被宿主拒绝。零生产者：拒绝 ⇒ 已定论 ⇒ 不进在途表。</summary>
    Rejected = 4,

    /// <summary>超时：无法确认是否发生。零生产者：超时 ⇒ 已定论 ⇒ 不进在途表。</summary>
    TimedOut = 5
}
