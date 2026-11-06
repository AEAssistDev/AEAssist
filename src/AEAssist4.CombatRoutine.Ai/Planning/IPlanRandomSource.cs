namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **搜索侧的机会节点裁决来源**：搜索走到一个待裁决判定时，问它"这一次算成命中还是不命中"。
///
/// <para>
/// 它存在的理由是 <see cref="PlanRandomPolicy.Quadrature"/> 那条路只是**单点估计**：
/// `floor(n·p)` 的那条轨迹给的是"14 次 80% 恰好 11 次"，而真正的期望是 11.2。
/// 均值在**线性**收益下恰好对得上，但资源上限、阈值档位、连击长度这些非线性处不对——
/// 于是"拿一条确定轨迹冒充期望"会在那些地方给出系统性偏差。
/// </para>
/// <para>
/// <b>它给出的是一条世界线，不是一次抽奖。</b>同一个键问两次必须同答（<see cref="PlanRandomSampler"/>
/// 按 `(seed, key)` 哈希，没有游标），于是同一场搜索里所有候选面对的是**同一批运气**——
/// 这正是"配对随机场景"的含义。候选多打一发、少打一发都不会平移后续判定。
/// </para>
/// <para>
/// <b>它不属于规划器。</b>规划侧只在"场景枚举/场景采样"这条离线路径上用它，且用它的时候
/// 已经明确"我在算某一条世界线"，而不是"我在算期望"。线上 MPC 不拿它——
/// 拿不到它就是 <see cref="PlanRandomPolicy.Quadrature"/>，那是当前口径。
/// </para>
/// </summary>
public interface IPlanRandomSource
{
    /// <summary>
    /// 裁决一次判定。返回 <c>false</c> 表示"这条来源答不了"（例如它只配了另一个键），
    /// 调用方应当退回求积而不是自己编一个结果。
    /// </summary>
    /// <param name="request">要裁决的分布声明。</param>
    /// <param name="outcome">裁决结果；返回 <c>false</c> 时是 <see cref="PlanRandomOutcome.None"/>。</param>
    bool TryJudge(in PlanRandomRequest request, out PlanRandomOutcome outcome);
}
