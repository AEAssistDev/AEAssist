namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// <see cref="PlanConstraintSet.TryAdd"/> 的三种结果："写进去了"与"因为满了没写进去"必须能分辨。
/// 没有"淘汰了一条还没到期的"这一档——那等于悄悄放宽硬约束，契约禁止静默放宽。
/// </summary>
public enum PlanConstraintAddResult : byte
{
    /// <summary>直接加进去了（表里还有空位）。</summary>
    Added = 0,

    /// <summary>加进去了，并淘汰了一条已经过期的约束。</summary>
    EvictedExpired = 1,

    /// <summary>表满且没有可淘汰的（全部仍在生效）。这一条没有加进去。</summary>
    FullWithNoEvictable = 2
}
