using System.Globalization;

namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// oracle 与参照搜索的对比结果。**gap 是这三个字段里唯一可以被引用的差距数值**：
/// 拿 oracle 自己的收益去和别的东西比，不算 gap。
///
/// <para>
/// <see cref="Gap"/> 为 <c>NaN</c> 表示**无法比较**。无法比较有四种情形，每一种都必须在
/// <see cref="Describe"/> 里分得出来：
/// </para>
/// <list type="number">
/// <item><description>任一方没找到可行解。</description></item>
/// <item><description><b>oracle 的最优性没有被证明</b>——它撞到了自己的节点预算，或被动作数/等待数/
/// 候选缓冲上限剪过枝。这时它的结果是"目前最好"，不是"最优"；用它算差距会凭空造出一个数。</description></item>
/// <item><description>参照搜索自己触顶（它的收益是下界，差距会系统性偏大）。</description></item>
/// <item><description>某一方的分数读不出来（<c>NaN</c> 分量）。</description></item>
/// </list>
/// <para>
/// 把"没法比"记成 0 会让"我们的求解器已经最优"这种结论凭空成立，所以这里宁可让 gap 缺席，
/// 也不给它一个能被误读的数。
/// </para>
/// </summary>
public readonly record struct PlanOracleReport(
    // oracle 的结果。
    PlanResult OracleResult,
    // 参照搜索的结果。
    PlanResult ReferenceResult,
    // oracle 总收益 − 参照总收益；无法比较时为 NaN。
    float Gap)
{
    /// <summary>两边都够格，gap 才有意义。</summary>
    public bool IsComparable => !float.IsNaN(Gap);

    /// <summary>
    /// oracle 侧是否**自证最优**：找到可行解，且没有任何上限剪掉过分支。
    /// gap 可用性的显式谓词——只问 <see cref="Gap"/> 是否为 <c>NaN</c> 会把"缺席的原因"丢掉。
    /// </summary>
    public bool OracleOptimalityProven =>
        OracleResult.Status == PlanResultStatus.Feasible && OracleResult.OptimalityProven;

    /// <summary>参照搜索是否已经达到 oracle 的最优（需要差距不超过给定容差，且 oracle 已证最优）。</summary>
    public bool IsReferenceOptimal(float tolerance = 1e-4f) =>
        IsComparable && OracleOptimalityProven && Gap <= tolerance;

    /// <summary>
    /// 一条可读的对比摘要（不含中文，符合 AEAS0001）。
    /// 数值一律走不变文化：验收要求产物在不同区域设置下逐字节一致，诊断串也不例外。
    /// </summary>
    public string Describe()
    {
        if (IsComparable)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"oracle={OracleResult.Reward.Score:R} reference={ReferenceResult.Reward.Score:R} gap={Gap:R}");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"oracle={OracleResult.Status} reference={ReferenceResult.Status} gap=not-comparable reason={UnavailabilityReason()}");
    }

    // gap 缺席的原因（诊断串里必须分得出来，否则"为什么没数"又要靠猜）。
    private string UnavailabilityReason()
    {
        if (OracleResult.Status != PlanResultStatus.Feasible)
            return "oracle-no-feasible-plan";
        if (!OracleResult.OptimalityProven)
            return "oracle-optimality-not-proven";
        if (ReferenceResult.Status != PlanResultStatus.Feasible)
            return "reference-no-feasible-plan";
        if (ReferenceResult.Statistics.BudgetReached || ReferenceResult.OracleStatistics.CapReached)
            return "reference-truncated";
        return "score-unreadable";
    }
}
