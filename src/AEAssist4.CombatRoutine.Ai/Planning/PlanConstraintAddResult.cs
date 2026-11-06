namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// <see cref="PlanConstraintSet.TryAdd"/> 的三种结果。
///
/// <para>
/// 存在的理由与 <see cref="PlanCapacity"/> 头部那条原则同源：**"写进去了"与"因为满了没写进去"
/// 必须能分辨**。一个只返回 <c>bool</c> 的 <c>TryAdd</c> 会把"加进去且淘汰了一条过期的"
/// （成功）与"满了且没有可淘汰的"（失败）压成两个看起来都正常的形状，
/// 而调用方随后会把"少一条约束"当成"这一条约束不存在"。
/// </para>
/// <para>
/// 三档里没有"淘汰了一条**还没到期**的"——那一档被刻意设计成不存在。
/// 淘汰未到期的硬约束等于悄悄放宽它，而契约禁止静默放宽。
/// </para>
/// </summary>
public enum PlanConstraintAddResult : byte
{
    /// <summary>直接加进去了（表里还有空位）。</summary>
    Added = 0,

    /// <summary>加进去了，并淘汰了一条**已经过期**的约束（它的窗口在 nowMs 之前结束）。</summary>
    EvictedExpired = 1,

    /// <summary>表满且没有可淘汰的（全部仍在生效）。**这一条没有加进去。**</summary>
    FullWithNoEvictable = 2
}
