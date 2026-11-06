namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 不可行的**证据种类**。契约（<c>docs/contracts/planner-v1.md</c> "结果三态"）要求不可行必须带证据，
/// 否则"不可行"就成了一句无法反驳的断言。
/// </summary>
public enum PlanInfeasibilityKind : byte
{
    /// <summary>硬约束互相矛盾。</summary>
    ConstraintConflict = 0,
    /// <summary>义务截止前不存在任何能完成它的合法动作序列。</summary>
    ObligationUnreachable = 1,
    /// <summary>存活不可能（已知伤害超过可获得的生存余量）。</summary>
    SurvivalImpossible = 2,
    /// <summary>可攻击区间太短，装不下必须打出的动作。</summary>
    WindowTooShort = 3,
    /// <summary>资源在视界内无法凑齐。</summary>
    ResourceUnreachable = 4,
    /// <summary>目标在需要它的时候不可攻击。</summary>
    TargetUnavailable = 5,
    /// <summary>
    /// 整个合法域穷举完仍无可行解，且**没有单一元凶**。
    ///
    /// <para>
    /// 这一类不是偷懒：穷举证明的是"全都不行"，硬要它点名一条约束就只能编一个。
    /// 它携带起点时刻与域规模（候选总数、展开节点数），是可复核的——别人用同一个域重跑就能确认。
    /// 有单一元凶时不许用这一类，那时必须点名那条约束。
    /// </para>
    /// </summary>
    DomainExhaustive = 6,
    /// <summary>
    /// 一条**结束时刻未知**的硬约束（典型是"只知道此刻被锁/被禁，不知道何时解禁"）
    /// 让合法域在可见视界内全空，因而**不可证否**。
    ///
    /// <para>
    /// 这一类存在的原因是诚实：`ActionLock` 至今未解禁时，搜索会看到"一个合法动作都没有"，
    /// 于是很容易得出 <see cref="DomainExhaustive"/>——可那是**假证明**，
    /// 因为关键事实（什么时候解禁）根本不在手上。禁掉未来的未知时长，不等于未来不存在。
    /// 所以这类情形必须报告"未知"，而不是"不可行"：结果是
    /// <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>，证据是这一条。
    /// </para>
    /// </summary>
    UnknownReleaseBlocksDomain = 7
}
