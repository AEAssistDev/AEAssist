namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 不可行的证据种类。契约要求不可行必须带证据，否则"不可行"就成了一句无法反驳的断言。
/// </summary>
public enum PlanInfeasibilityKind : byte
{
    /// <summary>硬约束互相矛盾。</summary>
    ConstraintConflict = 0,
    /// <summary>义务截止前不存在任何能完成它的合法动作序列。</summary>
    ObligationUnreachable = 1,
    /// <summary>目标在需要它的时候不可攻击。</summary>
    TargetUnavailable = 5,
    /// <summary>
    /// 整个合法域穷举完仍无可行解，且没有单一元凶。这不是偷懒：穷举证明的是"全都不行"，
    /// 硬要它点名一条约束就只能编一个。它携带起点时刻与域规模（候选总数、展开节点数），是可复核的——
    /// 别人用同一个域重跑就能确认。有单一元凶时不许用这一类，那时必须点名那条约束。
    /// </summary>
    DomainExhaustive = 6,
    /// <summary>
    /// 一条结束时刻未知的硬约束（典型是"只知道此刻被锁/被禁，不知道何时解禁"）让合法域在可见视界内全空，
    /// 因而不可证否。`ActionLock` 未解禁时搜索会看到"一个合法动作都没有"，很容易得出
    /// <see cref="DomainExhaustive"/>——可那是假证明，因为关键事实根本不在手上。
    /// 所以这类情形必须报"未知"（结论是"预算耗尽仍无可行解"），不是"不可行"。
    /// </summary>
    UnknownReleaseBlocksDomain = 7
}
