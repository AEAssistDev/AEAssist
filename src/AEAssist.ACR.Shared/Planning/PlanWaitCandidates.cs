namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 等待生成器的产出：候选本身 + **截断是否发生过**。
///
/// <para>
/// 契约（<c>docs/contracts/planner-v1.md</c> "动作与等待"）只要求"不毫秒穷举"，但能力上限必须可观测：
/// 生成器有几个硬上界（输入的有意义时刻数、产出条数、调用方给的缓冲长度），
/// 任何一处真的剪掉了候选，都要让调用方知道"这不是全部"。截断与"本来就没有更多"必须不同形——
/// 否则"等待足够多"这件事会变成一个无法反驳的假设。
/// </para>
/// </summary>
public readonly record struct PlanWaitCandidates(
    // 产出的条数（写进 destination/reasons 的前缀长度）。
    int Count,
    // 是否有任何一处上限剪掉了候选（输入时刻被丢弃 / 产出超上限 / 缓冲不够）。
    bool Truncated)
{
    /// <summary>没有候选且没有截断（空输入的正常结果）。</summary>
    public static PlanWaitCandidates Empty { get; } = new(0, false);
}
