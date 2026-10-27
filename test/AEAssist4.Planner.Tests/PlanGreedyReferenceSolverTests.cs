using AEAssist.ACR.Shared.Planning;
using AEAssist4.Planner.Tests.Oracle;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// **生产级参照求解器**：`PlanOracle.Compare` 的 gap 分母第一次在 `src/` 里有实现。
///
/// <para>
/// P2 结束时，全仓的 <see cref="IPlanReferenceSolver"/> 实现**只在测试里**
/// （`SingleActionReferenceSolver` / `GreedyReferenceSolver` / `SingleActionSolver` /
/// `GreedyPairSolver`）。于是 `PlanOracle.Compare` 这条对账在生产上从未跑过——
/// 而契约恰恰要求"只说 oracle 找到最优没有信息，必须有一个实际会被部署的求解器与它对比"。
/// </para>
/// <para>
/// 这一组钉三件事：① 它能跑出可行解；② 它**永不报 `Infeasible`**（三态纪律）；
/// ③ 与 oracle 对比能得到一个**可读的 gap**（不是 NaN）。
/// </para>
/// </summary>
public sealed class PlanGreedyReferenceSolverTests
{
    /// <summary>
    /// **能在一个真问题上给出可行解，且三态自洽。**
    ///
    /// <para>
    /// 判据用 <see cref="PlanResult.Validate"/>：它检查三态互斥与字段齐备，
    /// 是契约里唯一的三态自检入口。只看 `Status == Feasible` 不够——
    /// 一个 `Feasible` 但 reward 是 `NaN` 的结果同样不可用。
    /// </para>
    /// </summary>
    [Fact]
    public void ItFindsAFeasiblePlanWithSelfConsistentTriState()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();

        var result = PlanGreedyReferenceSolver.Instance.Solve(
            kernel, start, 10_000, PlanOracleLimits.Small);

        Assert.Equal(PlanResultStatus.Feasible, result.Status);
        Assert.True(result.Reward.HasScore);
        Assert.True(result.Reward.Score > 0f);
        Assert.NotEmpty(result.Steps.ToArray());
        // 三态自检：契约里唯一的入口。
        Assert.Null(result.Validate());
        // 参照求解器**从不**自称最优。
        Assert.False(result.OptimalityProven);
    }

    /// <summary>
    /// **预算耗尽时返回 `BudgetExhaustedWithoutFeasible`，绝不返回 `Infeasible`。**
    ///
    /// <para>
    /// 这是三态纪律里最容易写错的一条：`IPlanReferenceSolver` 的文档明写
    /// "找不到解时返回 `BudgetExhaustedWithoutFeasible`，不许报 `Infeasible`
    /// ——那是 oracle 才有的资格"。一个"搜累了就说不可行"的实现会让 gap 分母变成零，
    /// 而读数上看起来只是"参照点很差"。
    /// </para>
    /// <para>
    /// 构造：把节点预算压到极小（1），任何多动作问题都会撞上限。
    /// </para>
    /// </summary>
    [Fact]
    public void ItNeverClaimsInfeasibilityWhenItRunsOutOfBudget()
    {
        var kernel = new ToyKernel([new ToyActionSpec { ActionId = 1, Potency = 100f }], horizonMs: 10_000);
        var start = kernel.CreateStart();

        // 预算 1 个节点：第一轮枚举就会超。
        var tiny = PlanOracleLimits.Small with { NodeBudget = 1 };
        var result = PlanGreedyReferenceSolver.Instance.Solve(kernel, start, 10_000, tiny);

        Assert.NotEqual(PlanResultStatus.Infeasible, result.Status);
        // 而且它必须**如实**说自己触顶了（否则 gap 会拿一个"没搜完"的结果当分母）。
        Assert.True(result.Statistics.BudgetReached);
        Assert.Equal(PlanResultStatus.BudgetExhaustedWithoutFeasible, result.Status);
    }

    /// <summary>
    /// **与 oracle 对比能得到可读的 gap**——这是 P3 第 2 项（短时域对账）的最小闭环。
    ///
    /// <para>
    /// 判据：gap 是**有限数**且 **≥ 0**。前者说明两侧都可比（oracle 自证最优、
    /// 参照侧可行且没触顶），后者说明参照求解器没有"比最优还好"——
    /// 那只会发生在口径不一致（例如两边用了不同的奖励区间）时，
    /// 而那种 bug 在读数上看起来像"我们的搜索超越了理论最优"。
    /// </para>
    /// <para>
    /// 用带时间窗的问题：贪心看不见未来 ⇒ gap 应该**大于 0**，那正好验证
    /// "参照点确实更弱"。若 gap 恒为 0，说明参照求解器偷偷用了 oracle 的信息。
    /// </para>
    /// </summary>
    [Fact]
    public void TheGapAgainstTheOracleIsReadableAndNonNegative()
    {
        // 动作 2 在 [2500, 5000) 有 3 倍窗口：贪心只看当期收益，会挑错。
        var kernel = new ToyKernel(
            [
                new ToyActionSpec { ActionId = 1, Potency = 100f },
                new ToyActionSpec
                {
                    ActionId = 2,
                    Potency = 100f,
                    WindowMultiplier = 3f,
                    WindowStartMs = 2_500,
                    WindowEndMs = 5_000
                }
            ],
            horizonMs: 7_500);

        var buffer = new PlanAction[PlanCapacity.CandidateActions];
        var report = PlanOracle.Compare(
            kernel,
            kernel.CreateStart(),
            7_500,
            PlanOracleLimits.Small,
            buffer,
            PlanGreedyReferenceSolver.Instance);

        Assert.False(float.IsNaN(report.Gap), "the gap must be comparable: both sides need a proven-optimal, non-truncated result");
        Assert.True(report.Gap >= 0f, $"the reference solver must never beat the proven optimum, got {report.Gap}");
    }
}
