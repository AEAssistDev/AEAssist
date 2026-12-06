namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 搜索侧机会节点的裁决来源：同一个键问两次必须同答，于是同一场搜索里所有候选面对同一批运气（配对随机场景）。
/// 只在"场景枚举 / 场景采样"这条离线路径上使用；答不了时返回 <c>false</c>，调用方退回 <see cref="PlanRandomPolicy.Quadrature"/> 求积。
/// </summary>
public interface IPlanRandomSource
{
    /// <summary>
    /// 裁决一次判定；返回 <c>false</c> 表示这条来源答不了（例如它只配了另一个键），调用方应当退回求积而不是自己编结果。
    /// </summary>
    /// <param name="request">要裁决的分布声明。</param>
    /// <param name="outcome">裁决结果；返回 <c>false</c> 时是 <see cref="PlanRandomOutcome.None"/>。</param>
    bool TryJudge(in PlanRandomRequest request, out PlanRandomOutcome outcome);
}
