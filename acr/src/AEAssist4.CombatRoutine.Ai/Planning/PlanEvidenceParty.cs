using System.Globalization;

namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 不可行证据里"一方"的标识。它要能回答"这是**谁**提的哪一条"，所以带三维：
/// 归属（谁）、主体（哪条动作/状态/目标）、来源（哪句说明/哪个提出者）。
///
/// <para>
/// 用得最多的是 <see cref="FromConstraint"/>：把一条约束折成一个可比较的轻量标识。
/// 这样证据可以只说"玩家意图 vs 外部时间轴"，而不必把整条约束连字符串一起塞进结果里。
/// </para>
/// <para>
/// <see cref="Source"/> 为空串而 <see cref="IsNone"/> 为假，表示"这一方存在但没写来源"——
/// 它与"没有这一方"是两件事，所以空位用独立的 <see cref="IsNone"/> 表达，不靠字符串为空来推断。
/// </para>
/// </summary>
public readonly record struct PlanEvidenceParty(
    // 归属；None 表示空位。
    PlanConstraintOwnership Ownership,
    // 主体标识（动作 id / 状态 id / 目标生命周期序号）。
    int Subject,
    // 来源标签（提出者/说明）。可为空。
    string Source,
    // 是否为空位。
    bool IsNone)
{
    /// <summary>空位：没有这一方（零值即空位）。</summary>
    public static PlanEvidenceParty None { get; } = new(PlanConstraintOwnership.Automatic, 0, string.Empty, true);

    /// <summary>从一条约束折出标识。</summary>
    public static PlanEvidenceParty FromConstraint(in PlanConstraint constraint) =>
        new(constraint.Ownership, constraint.Subject, constraint.Source, false);

    /// <summary>从一个动作/主体折出标识。</summary>
    public static PlanEvidenceParty FromSubject(int subject, string source) =>
        new(PlanConstraintOwnership.Automatic, subject, source, false);

    /// <summary>
    /// 一行的可读描述（不含中文，符合 AEAS0001）。
    /// 数值一律走不变文化：跨区域设置必须逐字节一致。
    /// </summary>
    public string Describe() => IsNone
        ? "-"
        : string.Create(CultureInfo.InvariantCulture, $"{Ownership}[{Subject}] {Source}");
}
