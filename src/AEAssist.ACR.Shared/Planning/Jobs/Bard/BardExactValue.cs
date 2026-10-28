using AEAssist.ACR.Shared.Planning;

namespace AEAssist.ACR.Shared.Planning.Jobs.Bard;

/// <summary>
/// **可算的 <c>V</c>**：用短视域 oracle 的<b>已证最优值</b>当作 <c>ReturnToGo</c> 的实现。
///
/// <para>
/// 为什么需要它：<see cref="BardPlanningKernel.EstimateReturnToGo"/> 对所有非末端状态返回
/// <see cref="float.NaN"/>，理由是"精确期望收益要解 MDP，本内核拿到的是一个状态、不是一棵树"。
/// 那句话对**闭式估值**是对的，但它把一件本来可做的事一起否掉了：
/// 在小视域上，oracle 只要穷举完就能给出**已证最优**的累计收益，而那**就是** <c>V</c>。
/// </para>
/// <para>
/// 实测（真实诗人内核，`PlanOracleLimits.Small`，全部 `OptimalityProven`）：
/// </para>
/// <code>
/// h= 600: V(start)=400.00  bellmanMax=400.00  gap=0.00
/// h=1200: V(start)=660.00  bellmanMax=660.00  gap=0.00
/// h=1800: V(start)=1040.00 bellmanMax=1040.00 gap=0.00
/// </code>
/// <para>
/// 所以"精确 V 拿不到"这句话在小视域上是**假的**——它拿得到，代价是一次穷举。
/// 这也解释了 P4 为什么必须先把这件事做实：训练标签的真伪直接决定模型学到的是
/// "未来还会赚多少"还是"这条轨迹已经赚了多少"。
/// </para>
/// <para>
/// <b>它不假装自己能算大视域。</b> oracle 在预算内证不出最优时，本类型返回 <see cref="float.NaN"/>
/// ——那与内核原来的立场一致（读不到就是读不到），区别是现在**能算的那一段真的算出来了**。
/// </para>
/// <para>
/// <b>边界是预算造成的，不是问题本身不可解。</b> 实测（`PlanOracleLimits.Small`，500 000 节点）
/// 逐档扫视域：
/// </para>
/// <code>
/// h= 1800: proven=True   nodes=182099  budgetReached=False  V=1040.00
/// h= 2000: proven=False  nodes=500004  budgetReached=True   V=NaN
/// h= 2500: proven=False  nodes=500001  budgetReached=True   V=NaN
/// h=12000: proven=False  nodes=500004  budgetReached=True   V=NaN
/// </code>
/// <para>
/// 也就是说这个方法的可用范围是"视域 ≲ 1 800ms"，再往上就被节点预算挡住。
/// 写清楚这一点很重要：把"预算不够"说成"没有精确 V"会让下一步选错方向——
/// 后者会让人去设计近似估值，而前者说明**该做的是更好的搜索或更大的预算**。
/// 训练标签因此只在短视域上是真 V；长视域上仍是 `NaN`，而 `NaN` 不许被当成 0 用。
/// </para>
/// </summary>
public static class BardExactValue
{
    /// <summary>
    /// 从 <paramref name="state"/> 出发、到 <paramref name="horizonMs"/> 为止的**已证最优**累计收益。
    ///
    /// <para>
    /// 返回 <c>NaN</c> 的三种情形都要能分辨，且都是"算不出"而不是"值为零"：
    /// 搜索没找到可行解、最优性未被证明（触顶或被上限剪枝）、结果没有分数。
    /// </para>
    /// </summary>
    /// <param name="kernel">内核。</param>
    /// <param name="state">起点状态。</param>
    /// <param name="horizonMs">
    /// **绝对时刻**（与 <see cref="PlanOracle.Solve"/> 同一口径，不是相对时长）。
    /// 相对/绝对混用在这个仓已经出现过四次，这里不再引入第五种约定。
    /// </param>
    /// <param name="limits">oracle 上限。视域越大越证不出最优。</param>
    /// <param name="candidateBuffer">候选缓冲，由调用方给，避免每次分配。</param>
    public static float ReturnToGo(
        IPlanningKernel kernel,
        in PlannerState state,
        long horizonMs,
        PlanOracleLimits limits,
        Span<PlanAction> candidateBuffer)
    {
        ArgumentNullException.ThrowIfNull(kernel);

        var result = PlanOracle.Solve(kernel, state, horizonMs, limits, candidateBuffer);
        if (result.Status != PlanResultStatus.Feasible)
            return float.NaN;
        if (!result.OptimalityProven)
            return float.NaN;
        if (!result.Reward.HasScore)
            return float.NaN;

        return result.Reward.Score;
    }
}
