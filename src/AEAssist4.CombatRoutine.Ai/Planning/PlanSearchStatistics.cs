namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 搜索读数：给"预算耗尽"这一态一个可核对的凭据。
///
/// <para>
/// 契约（<c>docs/contracts/planner-v1.md</c> "结果三态"）要求"预算耗尽但未找到"与"不可行"分开。
/// 分开的前提是预算本身可观测：<see cref="ExpandedNodes"/> 撞到 <see cref="NodeBudget"/> 才算耗尽；
/// 只凭"搜索结束了没找到"不许报耗尽（那可能是提前剪枝的 bug）。
/// </para>
/// </summary>
public readonly record struct PlanSearchStatistics(
    // 展开的节点数。
    int ExpandedNodes,
    // 允许展开的节点上限。
    int NodeBudget,
    // 是否因为预算触顶而中止。
    bool BudgetReached,
    // 搜索深度上限。
    int DepthLimit,
    // 实际达到的最大深度。
    int MaxDepthReached)
{
    /// <summary>空读数（未搜索）。</summary>
    public static PlanSearchStatistics None { get; } = new(0, 0, false, 0, 0);

    /// <summary>预算是否真的被用完（触顶标志 + 节点数达到上限，两者都要成立）。</summary>
    public bool IsExhausted => BudgetReached && ExpandedNodes >= NodeBudget;

    /// <summary>
    /// 自检：报"耗尽"必须有触顶标志。这条防的是"启发式搜索找不到解就顺手报耗尽"。
    /// </summary>
    public string? ValidateExhaustion()
    {
        if (!BudgetReached)
            return null;
        return ExpandedNodes >= NodeBudget ? null : "budget flag set without reaching the node budget";
    }
}
