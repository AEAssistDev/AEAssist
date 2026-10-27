namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 参照搜索：与 oracle 对比用的**第二个**求解器（通常更弱/更快）。
///
/// <para>
/// 存在的理由是 gap：只说"oracle 找到了最优"没有任何信息，必须有一个"实际会被部署的求解器"
/// 与它对比，才知道差距是 0 还是 30%。所以这里刻意只要求最小接口——一个
/// <c>Solve</c>，任何策略（贪心、beam、模型）都能实现它。
/// </para>
/// <para>
/// 实现**必须**自己遵守三态纪律：找不到解时返回
/// <see cref="PlanResultStatus.BudgetExhaustedWithoutFeasible"/>，不许报
/// <see cref="PlanResultStatus.Infeasible"/>（那是 oracle 才有的资格）。
/// </para>
/// </summary>
public interface IPlanReferenceSolver
{
    /// <summary>求解；返回三态结果。实现必须自己保证状态三态的一致性（用 <see cref="PlanResult.Validate"/> 自检）。</summary>
    PlanResult Solve(IPlanningKernel kernel, in PlannerState start, long horizonMs, PlanOracleLimits limits);
}
