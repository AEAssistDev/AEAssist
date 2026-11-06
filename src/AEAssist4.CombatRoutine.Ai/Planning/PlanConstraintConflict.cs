using System.Globalization;

namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一对互相矛盾的硬约束。**两边都要留着**：只报"有冲突"会让调用方不知道该去撤销哪一边，
/// 而 <see cref="PlanConstraint.Source"/> 正好能回答"这是谁提的"。
///
/// <para>
/// 它是 <see cref="PlanInfeasibilityEvidence"/> 的内容来源之一：冲突 → 不可行 + 证据。
/// 不允许"挑一家人、悄悄丢掉另一家"来凑出一个可行解。
/// </para>
/// </summary>
public readonly record struct PlanConstraintConflict(
    // 冲突的一方。
    PlanConstraint Left,
    // 冲突的另一方。
    PlanConstraint Right)
{
    /// <summary>两条约束是否真的在窗口上相交（自检入口，防止检测器把不相交的报成冲突）。</summary>
    public bool WindowsOverlap
    {
        get
        {
            var (leftStart, leftEnd) = OpenEnded(Left);
            var (rightStart, rightEnd) = OpenEnded(Right);
            return leftStart < rightEnd && rightStart < leftEnd;
        }
    }

    // 结束时刻未知的约束按"一直生效"折算成一个足够远的已知终点，只为重叠判定服务。
    private static (long StartMs, long EndMs) OpenEnded(in PlanConstraint constraint) =>
        (constraint.StartMs, constraint.HasKnownEnd ? constraint.EndMs : long.MaxValue);

    /// <summary>一条可读的冲突描述（进日志/证据；不含中文，符合 AEAS0001）。数值按不变文化格式化。</summary>
    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"constraint conflict: {Left.Kind}[{Left.Subject}] {Left.Source} vs {Right.Kind}[{Right.Subject}] {Right.Source}");
}
