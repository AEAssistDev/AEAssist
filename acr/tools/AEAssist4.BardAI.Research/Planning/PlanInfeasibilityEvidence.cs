using System.Globalization;

namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一条不可行证据：为什么认为不存在可行方案。形状是"种类 + 涉及的冲突方 + 时刻 + 说明"：
/// 只有种类说不清是哪两方冲突，只有说明没法被程序检查。冲突方固定两格：能证否的情形都是"两方直接矛盾"，
/// 更长的链条需要图式证据，加第三格不够。
/// </summary>
public readonly record struct PlanInfeasibilityEvidence(
    // 证据种类。
    PlanInfeasibilityKind Kind,
    // 相关时刻（战斗毫秒）；不针对具体时刻时为 UnknownMs。
    long AtMs,
    // 冲突的一方。
    PlanEvidenceParty Party1,
    // 冲突的另一方；单一主体的证据留空。
    PlanEvidenceParty Party2,
    // 说明文本（不含中文，符合 AEAS0001）。
    string Detail)
{
    /// <summary>只有一个主体的证据（例如"可攻击区间太短"）。</summary>
    public static PlanInfeasibilityEvidence Single(
        PlanInfeasibilityKind kind,
        long atMs,
        PlanEvidenceParty party,
        string detail) => new(kind, atMs, party, PlanEvidenceParty.None, detail);

    /// <summary>涉及两方冲突的证据（例如"禁令 vs 义务"）。</summary>
    public static PlanInfeasibilityEvidence Conflicting(
        PlanInfeasibilityKind kind,
        long atMs,
        PlanEvidenceParty left,
        PlanEvidenceParty right,
        string detail) => new(kind, atMs, left, right, detail);

    /// <summary>
    /// 穷举类证据：整个合法域走完仍无解，且没有单一元凶。它不带"方"（这正是它的意思），改为带可复核的规模：
    /// 起点时刻、穷举过的候选总数、展开节点数。别人用同一个域重跑一遍就能确认"确实没有"，所以它仍是证据而不是断言。
    /// </summary>
    public static PlanInfeasibilityEvidence DomainExhaustive(
        long atMs,
        long candidateTotal,
        long expandedNodes,
        string detail) =>
        new(
            PlanInfeasibilityKind.DomainExhaustive,
            atMs,
            PlanEvidenceParty.None,
            PlanEvidenceParty.None,
            string.Create(CultureInfo.InvariantCulture, $"{detail} (candidates={candidateTotal}, expanded={expandedNodes})"));

    /// <summary>
    /// "被一条结束时刻未知的硬约束卡住"类证据：点名那一条，而不是笼统说域空了。
    /// 它配的结论是"预算耗尽仍无可行解"，不是 <c>Infeasible</c>——不知道何时解禁就没有资格说"不存在可行方案"。
    /// </summary>
    public static PlanInfeasibilityEvidence OpenEnded(
        long atMs,
        PlanEvidenceParty constraint,
        string detail) =>
        new(
            PlanInfeasibilityKind.UnknownReleaseBlocksDomain,
            atMs,
            constraint,
            PlanEvidenceParty.None,
            detail);

    /// <summary>把一对约束冲突转成证据；两边都保留，绝不只留赢的那边。</summary>
    public static PlanInfeasibilityEvidence FromConflict(in PlanConstraintConflict conflict) =>
        Conflicting(
            PlanInfeasibilityKind.ConstraintConflict,
            conflict.Left.StartMs,
            PlanEvidenceParty.FromConstraint(conflict.Left),
            PlanEvidenceParty.FromConstraint(conflict.Right),
            conflict.Describe());

    /// <summary>证据里是否有两个不同的主体（"双方冲突"类证据的必要条件）。</summary>
    public bool HasTwoParties => !Party1.IsNone && !Party2.IsNone && !Party1.Equals(Party2);

    /// <summary>
    /// 单方类证据点名的那一条约束的 id；<c>0</c> 表示没点名。契约要求单方证据携带"一条约束的身份加截止时刻"：
    /// 只说"某个要求到不了"而不说是哪一条，上层既不能改它也不能问它，那就不叫证据而叫断言。
    /// 用具名 <c>init</c> 属性而不是位置参数，是因为位置参数一改，按旧形状构造的调用方（含解构）会在运行期静默对不上。
    /// </summary>
    public long ConstraintId { get; init; }

    /// <summary>
    /// 单方类证据的截止时刻；不适用时是 <see cref="PlannerClock.UnknownMs"/>。
    /// 它与 <see cref="AtMs"/> 是两个量，不能互相顶替：<see cref="AtMs"/> 是"现象发生在哪一刻"，
    /// 本字段是"这条要求到哪一刻为止"；压成一个值会让"义务错过"与"义务窗口太短"长得一样。
    /// </summary>
    public long DeadlineMs { get; init; } = PlannerClock.UnknownMs;
}
