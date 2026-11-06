namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束硬度。**只有两档，且软约束不得被静默当成硬约束，反之亦然**
/// （<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）。
///
/// <para>
/// <see cref="Hard"/> 违反 = 方案不可行（<see cref="PlanResultStatus.Infeasible"/>）；
/// <see cref="Soft"/> 违反 = 扣分，方案仍可 <see cref="PlanResultStatus.Feasible"/>。
/// 求解器**不许**为了找到解而把软约束提成硬约束，也不许把硬约束降成软约束——
/// 那正是"静默放宽"的定义，契约明令禁止。
/// </para>
/// </summary>
public enum PlanHardness : byte
{
    /// <summary>硬约束：违反即不可行。</summary>
    Hard = 0,
    /// <summary>软约束：违反只扣分。</summary>
    Soft = 1
}
