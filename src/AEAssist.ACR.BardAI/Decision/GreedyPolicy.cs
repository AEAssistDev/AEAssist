using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **即时收益贪心**：<see cref="IPolicyProvider"/> 的一个实现，不是架构里的固定位置。
///
/// <para>
/// 序有三档，全在实现内部：① 候选若挂着软约束（<see cref="BardConstraintRole.SearchOrder"/> 这一档，
/// 例如被启发式裁剪标记过的那几件在裁剪关掉时仍然合法），它排在软约束更少的候选之后；
/// ② 即时收益最大；③ 并列按目录序号取小（没有这一条，浮点相等时结果取决于枚举顺序）。
/// 软约束为 0 时（默认情况）① 完全不改变读数——这是"接线不改行为"的前提。
/// </para>
/// <para>
/// 资源存续依赖（<see cref="ResourceDependency"/>：换歌会销毁诗心）不另立一份 argmax：
/// 先看上面这档序会选出谁，只有胜者是那个具体的换歌动作时才把被销毁的输入提前；
/// 而"提前的那一发"同样由这里算。于是本类型是选择规则的唯一实现，
/// 依赖的判断与策略的判断不可能在软约束序上分叉。
/// </para>
/// <para>
/// 它是无状态纯函数：同一状态 + 同一份候选域永远给同一个答案。装策略数据（价格、优先级）是另一件事，
/// 不在本类型里。
/// </para>
/// </summary>
public sealed class GreedyPolicy : IPolicyProvider
{
    private readonly PlanConstraintSet? _constraints;
    private readonly BardConstraintProfile _profile;

    /// <summary>构造贪心策略。</summary>
    /// <param name="constraints">软约束读的那份集合（排序档用）；null = 不做软约束排序。</param>
    /// <param name="profile">三种作用的开关；null = 默认三档全开。</param>
    public GreedyPolicy(PlanConstraintSet? constraints = null, BardConstraintProfile? profile = null)
    {
        _constraints = constraints;
        _profile = profile ?? BardConstraintProfile.Default;
    }

    /// <inheritdoc />
    public bool TrySelect(
        in PlannerState state,
        ReadOnlySpan<GreedyCandidate> candidates,
        PlanActionKind lane,
        in WeaveCapacityFact weave,
        out GreedyCandidate choice)
    {
        choice = default;

        var best = SelectBest(in state, candidates, CandidateScope.Domain);
        if (best < 0)
            return false;

        // 换歌会销毁诗心：常规胜者是那个销毁者时，让被它销毁的输入越过它先打，
        // 而不是普遍压过所有动作。被提前的那一发用同一套序选，依赖不自己算先后。
        if (ResourceDependency.Applies(lane, in weave) && ResourceDependency.IsDestroyer(in candidates[best]))
        {
            var dependent = SelectBest(in state, candidates, CandidateScope.DestroyedInputs);
            if (dependent >= 0 && candidates[dependent].Gain > 0f)
            {
                choice = candidates[dependent];
                return true;
            }
        }

        // oGCD 车道"最优 ≤ 0 就不织"：收益为 0 的能力技不占动画锁，留给下一次。
        if (lane is PlanActionKind.Ogcd && candidates[best].Gain <= 0f)
            return false;

        choice = candidates[best];
        return true;
    }

    // 唯一的选择规则：软约束更少者优先（只在开了搜索排序档时）→ Gain 大者 → 目录序号小者。
    // 常规规则与依赖偏序共用它；`scope` 只决定看哪些候选，不改变比较方式。
    private int SelectBest(in PlannerState state, ReadOnlySpan<GreedyCandidate> candidates, CandidateScope scope)
    {
        var ordering = _constraints is not null && _profile.Allows(BardConstraintRole.SearchOrder);
        var best = -1;
        var bestRank = 0;
        for (var index = 0; index < candidates.Length; index++)
        {
            var candidate = candidates[index];
            if (scope is CandidateScope.DestroyedInputs && !ResourceDependency.IsDestroyedInput(in candidate))
                continue;

            if (best < 0)
            {
                best = index;
                bestRank = ordering ? SoftRank(in state, in candidate) : 0;
                continue;
            }

            if (ordering)
            {
                var rank = SoftRank(in state, in candidate);
                if (rank != bestRank)
                {
                    // 软约束更少的优先：它仍然合法，只是不该在同样收益下抢先。
                    if (rank < bestRank)
                    {
                        best = index;
                        bestRank = rank;
                    }

                    continue;
                }
            }

            var current = candidates[best];
            if (candidate.Gain > current.Gain
                || (candidate.Gain == current.Gain && candidate.Ordinal < current.Ordinal))
                best = index;
        }

        return best;
    }

    // 这一发挂着几条软禁令（搜索排序档读它；软禁令不进合法性判定）。
    private int SoftRank(in PlannerState state, in GreedyCandidate candidate)
    {
        var action = candidate.Action;
        return _constraints is null
            ? 0
            : _constraints.CountSoftProhibitions(state.NowMs, action.ActionId, action.Kind, action.Target.Enemy);
    }

    // 选择器要看的候选范围：常规规则看整个域，依赖偏序只比较被销毁的那几发。
    private enum CandidateScope
    {
        Domain,
        DestroyedInputs,
    }
}
