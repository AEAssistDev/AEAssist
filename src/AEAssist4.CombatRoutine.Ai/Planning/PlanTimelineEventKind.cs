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
    /// 可攻击区间（<see cref="PlanTimelineEvent.EndMs"/> 是终点）。
    ///
    /// <para>
    /// 语义是**肯定式**的："<c>[AtMs, EndMs)</c> 这一段打得到"。由
    /// <see cref="PlannerState.IsInsideDeclaredTargetableWindow"/> 消费，那条判定只否决
    /// "落在了已声明区间之外"的时刻。
    /// </para>
    /// <para>
    /// <b>它表达不了"这一段打不到"。</b> 那个方向由 <see cref="UntargetableWindow"/> 承担。
    /// 两者不是同一件事的两个名字：一份说"什么时候行"，另一份说"什么时候不行"，
    /// 而沉默在两个方向上都必须能保持沉默。
    /// </para>
    /// </summary>
    TargetableWindow = 3,
    /// <summary>阶段切换。</summary>
    PhaseChange = 4,
    /// <summary>战斗终点估计。</summary>
    CombatEnd = 5,
    /// <summary>
    /// 不可选中区间（<see cref="PlanTimelineEvent.EndMs"/> 是终点）。
    ///
    /// <para>
    /// 语义是**否定式**的："<c>[AtMs, EndMs)</c> 这一段打不到"。<see cref="PlanTimelineEvent.Subject"/>
    /// 是**哪个目标**不可选中，<see cref="PlanTargetId.None"/> 表示整个环境。
    /// </para>
    /// <para>
    /// <b>为什么不复用 <see cref="TargetableWindow"/> 的反面。</b> 用肯定式的补集表达否定，
    /// 需要先知道战斗何时结束：没有终点时补集是 <c>[now, ∞)</c>，一条"20 秒后升空 8 秒"的声明
    /// 会被读成"从 20 秒起永远打不到"。而战斗终点在无轴、或轴没写总长时恰恰是**未知**的常态
    /// （`CombatEndMs` 保持 `UnknownMs`，见 `BardStateProjector.Project`），所以否定必须能独立表达。
    /// </para>
    /// <para>
    /// 消费点有两个：推进路径（`BardEventSchedule` 两端都报，于是搜索会停在升降空的时刻上）
    /// 与合法性（`BardPlanningKernel.IsLegal`，按**生效时刻**判）。
    /// </para>
    /// </summary>
    UntargetableWindow = 6,
    /// <summary>
    /// 锁行动区间（<see cref="PlanTimelineEvent.EndMs"/> 是终点）：这一段里发起动作与等待都不成立。
    ///
    /// <para>
    /// 与 <see cref="PlanConstraintKind.ActionLock"/> 的区别是**远近**：约束集里那条说的是
    /// "此刻已经被锁住"（当前帧事实，否决一切，含等待），本事件说的是"将来某一段会被锁住"
    /// （让搜索提前把钱花完，或者干脆停手）。两者都需要：只知道当前被锁时，搜索会一路推到
    /// 锁开始那一刻才发现没戏；只知道将来会锁时，当前这一帧正在锁里却照常出招。
    /// </para>
    /// <para>
    /// 等待在这里也被否决，与 <see cref="PlanConstraintKind.ActionLock"/> 的语义一致：
    /// 锁住的是"能不能做决定"，不是"做哪个决定"。
    /// </para>
    /// </summary>
    ActionLockWindow = 7
}
