namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// oracle 的搜索上限。**上限是给"小问题"的**：oracle 只承诺在这种规模里可证最优，
/// 大规模问题必须交给 P1 起的近似求解器（那时结论只能到
/// <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>，不能是 <see cref="PlanResultStatus.Infeasible"/>）。
///
/// <para>
/// 默认值就是契约里"小问题"的定义：**动作数 ≤ 6、视界 ≤ 30 s**。等待数也单列一个上限，
/// 因为纯粹的时间推进同样会撑爆搜索，而它与"打了几个动作"是两件事。
/// </para>
/// </summary>
public readonly record struct PlanOracleLimits(
    // 最多允许几个非等待动作。
    int MaxActions,
    // 最多允许几次等待分支。
    int MaxWaits,
    // 节点预算。
    int NodeBudget)
{
    /// <summary>契约定义的小问题上限：6 个动作、6 次等待、50 万节点。</summary>
    public static PlanOracleLimits Small { get; } = new(6, 6, 500_000);

    /// <summary>只允许 1 个动作的最小上限（手算验证用）。</summary>
    public static PlanOracleLimits SingleAction { get; } = new(1, 2, 10_000);

    /// <summary>校验上限本身是否自洽。</summary>
    public void Validate()
    {
        if (MaxActions < 0)
            throw new ArgumentOutOfRangeException(nameof(MaxActions), MaxActions, "MaxActions must be non-negative.");
        if (MaxWaits < 0)
            throw new ArgumentOutOfRangeException(nameof(MaxWaits), MaxWaits, "MaxWaits must be non-negative.");
        if (NodeBudget <= 0)
            throw new ArgumentOutOfRangeException(nameof(NodeBudget), NodeBudget, "NodeBudget must be positive.");
    }
}
