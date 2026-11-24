using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>候选资格门：唯一回答「这一发此刻能不能进候选域」的地方；两道门对应约束集的两种作用，各自由 <see cref="BardConstraintProfile"/> 单独开关。</summary>
/// <para>先启发式裁剪（<see cref="BardConstraintRole.HeuristicPrune"/>）：读 ledger，剔掉「合法但不该轮到它」的那几件；ledger 由 <see cref="BardPruneRules.Collect"/> 每帧算好，判定与名单都不在本类。</para>
/// <para>后硬过滤（<see cref="BardConstraintRole.HardFilter"/>）：读约束集的硬禁令，剔掉机制上就打不出去的动作；判据本身在内核 <c>IsLegal</c> 里，
/// 这里只是把挡住的那一条取出来，好在审计里说出「是哪个来源挡的」。</para>
/// <para>顺序不能反：ledger 里的是合法动作，硬过滤判不出来；反过来会让「硬禁令挡了几条」与「裁剪剔了几条」互相吃掉。</para>
/// <para>三档全关（<see cref="BardConstraintProfile.Off"/>）时本门恒放行，候选域就是纯合法集。唯一的约束生产者是 <see cref="Runtime.BardConstraintSource"/>。</para>
/// <para>DoT 黑名单不在这道门里：没有可承载的事实来源（<c>PlanEnemySlot</c> 不记这个位，<see cref="PlanConstraintSet"/> 也没有「动作 × 目标」的合取禁令），被它拦下的动作机制上仍然合法。</para>
internal static class BardCandidateGate
{
    /// <summary>这一发能不能进候选域；被挡住时给出拒绝原因与来源族。</summary>
    /// <param name="state">当帧规划状态（只读时刻用）。</param>
    /// <param name="action">候选动作（已过机制合法性）。</param>
    /// <param name="scope">当帧的约束作用域（集合、ledger、档位、审计）。</param>
    /// <param name="rejection">被挡住的原因；放行时为 <see cref="BardCandidateRejection.None"/>。</param>
    /// <param name="tag">挡住的来源族；放行时为 <see cref="BardConstraintTag.None"/>。</param>
    public static bool Allows(
        in PlannerState state,
        in PlanAction action,
        in BardConstraintScope scope,
        out BardCandidateRejection rejection,
        out BardConstraintTag tag)
    {
        rejection = BardCandidateRejection.None;
        tag = BardConstraintTag.None;

        if (scope.Profile.Allows(BardConstraintRole.HeuristicPrune)
            && scope.Ledger is { } ledger
            && ledger.Count > 0
            && ledger.TryMatch(action.ActionId, out var pruneTag))
        {
            rejection = BardCandidateRejection.HeuristicPrune;
            tag = pruneTag;
            return false;
        }

        if (scope.Constraints is { } constraints
            && scope.Profile.Allows(BardConstraintRole.HardFilter)
            && constraints.TryFindProhibition(
                state.NowMs, action.ActionId, action.Kind, action.Target.Enemy, out var prohibition))
        {
            rejection = BardCandidateRejection.HardFilter;
            tag = BardConstraintRoleMap.TagOf(prohibition.Source);
            return false;
        }

        return true;
    }

    // 爆发窗开着 = 三件 buff 任一还在。窗起点、死前相位分类、恢复期等放浪神与诊断的 Burst 标签读同一份判据。
    public static bool IsBurstWindowOpen(in BardState state) =>
        state.RagingRemainingMs > 0 || state.BattleVoiceRemainingMs > 0 || state.RadiantFinaleRemainingMs > 0;
}
