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
    public static PlanOracleLimits Small { get; } = new(6, 6, 500_000)
    {
        // **默认就打开支持检查。**
        //
        // 评审 N7 指出：两个上限默认 0 ⇒ 这项检查在生产上**从不运行**，于是
        // `G7` 的"字"（`p2-scope.md` 要求的联合可达性）有概念、有调用点、却没有任何结果。
        // 默认打开是让那句话变成事实的唯一办法。
        //
        // 8 个动作 / 512 次展开：相对 50 万节点的搜索预算可以忽略（它是 O(义务数 × 域大小) 的），
        // 而 `PlanCapacity.Obligations` 本身只有 8。撞到上限时 verdict 会变成
        // `Indeterminate` 而不是"没有方案"，所以"给的不够"不会伪装成"不存在"。
        SupportCheckActions = 8,
        SupportCheckExpansions = 512
    };

    /// <summary>只允许 1 个动作的最小上限（手算验证用）。</summary>
    public static PlanOracleLimits SingleAction { get; } = new(1, 2, 10_000)
    {
        SupportCheckActions = 8,
        SupportCheckExpansions = 512
    };

    /// <summary>
    /// 联合支持方案检查最多检查多少次候选。**具名 init 属性、默认 0**：0 表示不做这项检查。
    ///
    /// <para>
    /// 为什么它必须是一路上限并进 <see cref="PlanOracleStatistics.CapReached"/>：
    /// 覆盖判定是子集搜索，撞到上限时"我没算完"与"不存在"必须不同形——
    /// 把前者读成后者，就是契约禁止的"搜索没有找到方案，因此要求无解"。
    /// </para>
    /// </summary>
    public int SupportCheckExpansions { get; init; }

    /// <summary>联合支持方案最多几个动作（0 = 不做这项检查）。</summary>
    public int SupportCheckActions { get; init; }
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
