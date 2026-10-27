using System.Globalization;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 一条不可行证据：**为什么**认为不存在可行方案。
///
/// <para>
/// 契约要求不可行必须带证据。证据的形状是"种类 + 涉及的冲突方 + 时刻 + 说明"：
/// 只有种类不够（说不清是哪两方冲突），只有说明也不够（没法被程序检查）。
/// 冲突方固定两格（<see cref="Party1"/>/<see cref="Party2"/>）：P0 能证否的情形都是"两方直接矛盾"，
/// 更长的链条留给 P1（那时证据会升级成图，而不是加第三格）。
/// </para>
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
    /// 穷举类证据：整个合法域走完仍无解，且没有单一元凶。
    ///
    /// <para>
    /// 它不带"方"（这正是它的意思：怪不到任何一方头上），改为带**可复核的规模**：
    /// 起点时刻、穷举过的候选总数、展开节点数。别人用同一个域重跑一遍就能确认"确实没有"，
    /// 所以它仍然是证据而不是断言。有单一元凶时不许用这个工厂——那时必须点名那条约束。
    /// </para>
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
    /// "被一条结束时刻未知的硬约束卡住"类证据：**点名那一条**，而不是笼统说域空了。
    ///
    /// <para>
    /// 它配的结论是 <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>（见
    /// <see cref="PlanResult.UnknownForbidsDecision"/>），**不是** `Infeasible`：
    /// 不知道何时解禁，就没有资格说"不存在可行方案"。这条证据的用处是让上层去弄清楚那条约束，
    /// 而不是让规划器自己猜一个解禁时刻。
    /// </para>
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
    /// 单方类证据点名的**那一条约束**的 id；<c>0</c> 表示没点名。
    ///
    /// <para>
    /// 契约要求单方证据携带"一条约束的身份**加**截止时刻"：只说"某个要求到不了"而不说是哪一条，
    /// 上层拿到之后既不能去改它、也不能去问它，那就不叫证据而叫断言。
    /// 用具名 <c>init</c> 属性而不是位置参数，是因为位置参数一改，按旧形状构造的调用方
    /// （含解构）会在运行期对不上，而这类破坏是静默的。
    /// </para>
    /// </summary>
    public long ConstraintId { get; init; }

    /// <summary>
    /// 单方类证据的截止时刻；不适用时是 <see cref="PlannerClock.UnknownMs"/>。
    ///
    /// <para>
    /// 它与 <see cref="AtMs"/> 是两个量，不能互相顶替：<see cref="AtMs"/> 是"这个现象发生在哪一刻"，
    /// 本字段是"这条要求到哪一刻为止"。把它们压成一个值，会让"义务错过"与"义务窗口太短"两种
    /// 完全不同的解释长得一样。
    /// </para>
    /// </summary>
    public long DeadlineMs { get; init; } = PlannerClock.UnknownMs;

    /// <summary>
    /// 这条证据是否**点名了可复核的身份**。
    ///
    /// <para>
    /// 三类证据各有各的身份来源：双方冲突靠两个不同主体；单方靠那条约束的 id；穷举靠域规模。
    /// 一个三类都不占的证据说明它什么都没说，此时正确结论是
    /// <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>，不是 `Infeasible`。
    /// </para>
    /// </summary>
    public bool NamesIdentity => Kind switch
    {
        PlanInfeasibilityKind.DomainExhaustive => true,
        PlanInfeasibilityKind.UnknownReleaseBlocksDomain => !Party1.IsNone || ConstraintId != 0,
        _ => !Party1.IsNone || !Party2.IsNone || ConstraintId != 0
    };
}
