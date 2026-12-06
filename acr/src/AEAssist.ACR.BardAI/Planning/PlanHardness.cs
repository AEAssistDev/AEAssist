namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束硬度，只有两档：<see cref="Hard"/> 违反 = 方案不可行；<see cref="Soft"/> 违反 = 只扣分。
/// 求解器不许为了找到解把软约束提成硬约束、也不许把硬约束降成软约束——那正是"静默放宽"，契约明令禁止。
/// </summary>
public enum PlanHardness : byte
{
    /// <summary>硬约束：违反即不可行。</summary>
    Hard = 0,
    /// <summary>软约束：违反只扣分。</summary>
    Soft = 1
}
