namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 规划结果的**三态**（<c>docs/contracts/planner-v1.md</c> "结果三态"）。
///
/// <para>
/// 三态不许合并，尤其是后两态：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="Feasible"/>：找到一个满足全部硬约束的方案。</description></item>
/// <item><description><see cref="BudgetExhaustedWithoutFeasible"/>：**预算用完但没找到**。
/// 这**不是**"不存在可行解"——它只是"我没找到"。启发式失败必须落在这里，
/// 绝不能标成 <see cref="Infeasible"/>（那是把搜索能力不足伪装成事实断言）。</description></item>
/// <item><description><see cref="Infeasible"/>：**证否**。只有在证明"任何合法方案都不可能"时才能用
/// （oracle 在小问题上可以做到；启发式求解器不该产出这一档）。</description></item>
/// </list>
/// </summary>
public enum PlanResultStatus : byte
{
    /// <summary>找到可行方案。</summary>
    Feasible = 0,
    /// <summary>预算耗尽但未找到可行解。**不等于不可行**。</summary>
    BudgetExhaustedWithoutFeasible = 1,
    /// <summary>已证明不可行（存在不可行的证据）。</summary>
    Infeasible = 2
}
