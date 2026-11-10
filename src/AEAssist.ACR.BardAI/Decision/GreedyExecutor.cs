using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// L1 的选择规则：先走 <see cref="ResourceDependency"/> 的资源存续依赖偏序（换歌前把诗心出口前置），
/// 其余 Fire 先打，再按即时收益取最大，并列按目录序号取小。
///
/// <para>
/// 这条规则是**无状态纯函数**：同一个状态 + 同一份指挥，永远给同一个答案。反事实实验与
/// 复现检查都靠它——任何"上一帧打了什么"的记忆都会让两次同状态求值分叉。依赖偏序也只读这一格的
/// 候选域 + 织入预算事实（<see cref="WeaveCapacityFact"/>），不查跨帧状态。
/// </para>
/// <para>
/// GCD 车道不返回"空"：填充 GCD（爆发射击/辉煌箭箭头）永不被 Hold，所以只要 GCD 转好就一定有
/// 合法候选。oGCD 车道允许返回空（收益 ≤ 0 就不织）。Fire 候选不参与收益比较——L2 点着的组
/// 是"必须打"，组内谁先由目录序号定。依赖约束只在四参数版、真实织入预算传进来时生效。
/// </para>
/// </summary>
public static class GreedyExecutor
{
    /// <summary>收集候选并选一条；返回 false 表示这一车道本帧不打。</summary>
    public static bool TryChoose(
        BardPlanningKernel kernel,
        in PlannerState state,
        in BardDirective directive,
        PlanActionKind lane,
        Span<GreedyCandidate> buffer,
        out GreedyCandidate choice,
        out int candidates)
    {
        candidates = GreedyCandidates.Collect(kernel, in state, in directive, lane, buffer, out _);
        return Select(buffer[..candidates], lane, out choice);
    }

    /// <summary>在一组候选里按规则选一条；<paramref name="candidates"/> 与 <paramref name="lane"/> 都为空/非法时返回 false。</summary>
    public static bool Select(ReadOnlySpan<GreedyCandidate> candidates, PlanActionKind lane, out GreedyCandidate choice)
        => Select(candidates, lane, out choice, default);

    /// <summary>
    /// 带 <see cref="WeaveCapacityFact"/> 事实的选择入口（方案 §6 / §5.2）。三参数版转发
    /// <c>default</c>，因此只读参考臂 / 教学臂 / 单测不会触发依赖偏序；只有生产 resolver 把真实
    /// 织入预算传进来时，<see cref="ResourceDependency"/> 才有机会把「换歌前该打的完美音调」前置。
    /// 其余 Fire 优先 / 最大 Gain / 并列 Ordinal 规则保持不变。
    /// </summary>
    public static bool Select(ReadOnlySpan<GreedyCandidate> candidates, PlanActionKind lane, out GreedyCandidate choice, in WeaveCapacityFact weave)
    {
        choice = default;

        // 唯一新增规则（方案 §4 结论 B）：换歌这个 Fire 会销毁诗心，让被它影响的完美音调越过
        // **那个具体的换歌 Fire**，而不是普遍压过所有 Fire。约束不成立、或这一发本身收益不为正
        // 时交回下面的常规规则（ reorder 而非"这一格不打"：歌仍可能由 Fire 先打，不能返回 false）。
        var dependent = ResourceDependency.PreferredIndex(candidates, lane, in weave);
        if (dependent >= 0 && candidates[dependent].Gain > 0f)
        {
            choice = candidates[dependent];
            return true;
        }

        var fire = -1;
        for (var index = 0; index < candidates.Length; index++)
        {
            if (!candidates[index].IsFire)
                continue;
            if (fire < 0 || candidates[index].Ordinal < candidates[fire].Ordinal)
                fire = index;
        }

        if (fire >= 0)
        {
            choice = candidates[fire];
            return true;
        }

        var best = -1;
        for (var index = 0; index < candidates.Length; index++)
        {
            var candidate = candidates[index];
            if (candidate.IsFire)
                continue;
            if (best < 0)
            {
                best = index;
                continue;
            }

            var current = candidates[best];
            // 并列按 BardAction 序号取小：没有这一条，浮点相等时结果取决于枚举顺序。
            if (candidate.Gain > current.Gain
                || (candidate.Gain == current.Gain && candidate.Ordinal < current.Ordinal))
                best = index;
        }

        if (best < 0)
            return false;

        // oGCD 车道"最优 ≤ 0 就不织"：收益为 0 的能力技不占动画锁，留给下一次。
        if (lane is PlanActionKind.Ogcd && candidates[best].Gain <= 0f)
            return false;

        choice = candidates[best];
        return true;
    }
}

