namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 已知环境事件的种类。当前只覆盖契约列出的那几类；加种类必须同时给等待生成器与约束评估一个语义，
/// 不能只是枚举里多一行。
/// </summary>
public enum PlanTimelineEventKind : byte
{
    /// <summary>空槽位。</summary>
    None = 0,
    /// <summary>已知伤害事件（需要存活余量）。</summary>
    Damage = 1,
    /// <summary>已知击退事件（需要防击退效果有效）。</summary>
    Knockback = 2,
    /// <summary>
    /// 可攻击区间（<see cref="PlanTimelineEvent.EndMs"/> 是终点），语义是肯定式的"<c>[AtMs, EndMs)</c> 这一段打得到"。
    /// 它表达不了"这一段打不到"——那个方向由 <see cref="UntargetableWindow"/> 承担，两者不是同一件事的两个名字，
    /// 且沉默在两个方向上都必须能保持沉默。
    /// </summary>
    TargetableWindow = 3,
    /// <summary>阶段切换。</summary>
    PhaseChange = 4,
    /// <summary>战斗终点估计。</summary>
    CombatEnd = 5,
    /// <summary>
    /// 不可选中区间（<see cref="PlanTimelineEvent.EndMs"/> 是终点），语义是否定式的"<c>[AtMs, EndMs)</c> 这一段打不到"；
    /// <see cref="PlanTimelineEvent.Subject"/> 是哪个目标不可选中，<see cref="PlanTargetId.None"/> 表示整个环境。
    /// 不能复用 <see cref="TargetableWindow"/> 的反面：否定式的补集需要先知道战斗终点，而没有终点时补集是
    /// <c>[now, ∞)</c>，一条"20 秒后升空 8 秒"会被读成"从 20 秒起永远打不到"，而终点恰是常态未知。
    /// 消费点：推进路径（升降空两端都报）与合法性（按生效时刻判）。
    /// </summary>
    UntargetableWindow = 6,
    /// <summary>
    /// 锁行动区间（<see cref="PlanTimelineEvent.EndMs"/> 是终点）：这一段里发起动作与等待都不成立。
    /// 与 <see cref="PlanConstraintKind.ActionLock"/> 的区别是远近：那条说的是"此刻已被锁住"（否决一切，含等待），
    /// 本事件说的是"之后某一段会被锁住"。两者都需要，否则搜索会一路推到锁开始才发现没戏，或当前正在锁里却照常出招。
    /// </summary>
    ActionLockWindow = 7
}
