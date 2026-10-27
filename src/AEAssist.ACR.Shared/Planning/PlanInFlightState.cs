namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 在途动作的状态机状态。**提交、生效、确认、拒绝、超时分开记账**（计划 §9.3），
/// 任何一个阶段都不许被另一个冒充。
///
/// <para>
/// <b>但"分开记账"不等于"五档都在在途表里有生产者"。</b> 在途表的定义是
/// "**还没定论**"（<see cref="PlanExecutionLedger.CopyInFlightTo"/> 用
/// <c>HasSettledEdge</c> 跳过已结算的 attempt），于是：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="Submitted"/> / <see cref="Effective"/>：**有生产者**，
/// 它们是待决的两档。</description></item>
/// <item><description><see cref="Confirmed"/> / <see cref="Rejected"/> / <see cref="TimedOut"/>：
/// **今天零生产者**，因为三者都是"已定论"——已定论的 attempt 不进在途表。
/// 保留它们是为了让 <see cref="PlanInFlightEntry.HasBecomeEffective"/> /
/// <see cref="PlanInFlightEntry.IsConfirmed"/> 这类判据在**将来改成双表**时不必改调用点；
/// 但那三个值今天**读不到**，任何依赖它们的判据恒为某个常量。</description></item>
/// </list>
/// <para>
/// <b>这不是"忘了实现"，是 P2 阶段评审 N2 的裁决结果</b>：让它们可达需要
/// 重新定义"在途"（= "还没被放弃"而不是"还没定论"，或分成两张表），
/// 两条都改语义，都留给 P3。在此之前，**零生产者这件事被写在类型上，
/// 而不是留给下一个读者去猜**。
/// </para>
/// </summary>
public enum PlanInFlightState : byte
{
    /// <summary>槽位为空。</summary>
    None = 0,

    /// <summary>已提交、尚未生效（宿主接受了，效果还没发生）。**待决**。</summary>
    Submitted = 1,

    /// <summary>已生效、尚未确认（效果发生了，本地还没看到确认）。**待决**。</summary>
    Effective = 2,

    /// <summary>
    /// 已确认（本地观测到了效果）。
    ///
    /// <para>**今天零生产者**：已确认 ⇒ 已定论 ⇒ 不进在途表。见类型注释。</para>
    /// </summary>
    Confirmed = 3,

    /// <summary>
    /// 被宿主拒绝。
    ///
    /// <para>**今天零生产者**：拒绝 ⇒ 已定论 ⇒ 不进在途表。见类型注释。</para>
    /// </summary>
    Rejected = 4,

    /// <summary>
    /// 超时：无法确认是否发生。
    ///
    /// <para>**今天零生产者**：超时 ⇒ 已定论 ⇒ 不进在途表。见类型注释。</para>
    /// </summary>
    TimedOut = 5
}
