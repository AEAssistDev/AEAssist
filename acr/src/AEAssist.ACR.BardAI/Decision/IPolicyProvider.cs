using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **策略**：唯一有资格决定"这一格打哪一个"的东西。
///
/// <para>
/// 架构上不再有"选择规则"的固定位置——没有静态的 argmax 入口，没有策略为 null 时的兜底分支。
/// 候选域由 <see cref="GreedyCandidates"/>（动作空间展开 + 约束过滤）产生，选择由本接口的实现回答；
/// 换一个实现（贪心、排班、求解器、录制的参考序列）不需要触碰候选生成与约束集。
/// </para>
/// <para>
/// 输入里只有事实（状态、候选、车道、织入预算），没有"该打什么"的提示：实现不许回头读跨帧私有状态
/// 来伪造顺序，也不许修改候选域（<c>ReadOnlySpan</c>）。
/// </para>
/// </summary>
public interface IPolicyProvider
{
    /// <summary>在候选域里选一条；候选为空、或本车道这一格不该出手时返回 false。</summary>
    /// <param name="state">当帧规划状态。</param>
    /// <param name="candidates">当帧已通过合法性、硬约束与裁剪的候选域。</param>
    /// <param name="lane">车道。</param>
    /// <param name="weave">本 GCD 周期还剩几发 oGCD（资源存续依赖读它）。</param>
    /// <param name="choice">选中的候选。</param>
    bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice);
}
