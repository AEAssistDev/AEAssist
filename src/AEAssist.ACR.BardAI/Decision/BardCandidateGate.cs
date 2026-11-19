using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 候选资格门：**唯一**回答"这一发此刻能不能进候选域"的地方。
///
/// <para>
/// 两道门，对应约束集的两种作用，各自由 <see cref="BardConstraintProfile"/> 单独开关：
/// </para>
/// <list type="number">
/// <item><description>**启发式裁剪**（<see cref="BardConstraintRole.HeuristicPrune"/>）：读裁剪 ledger，
/// 剔掉"合法但不该轮到它"的那几件（恢复期按住的开关、被排班覆盖的换歌）。
/// ledger由 <see cref="BardPruneRules.Collect"/> 每帧算好，判定与名单都不在本类。</description></item>
/// <item><description>**硬过滤**（<see cref="BardConstraintRole.HardFilter"/>）：读约束集的硬禁令，
/// 剔掉机制上就打不出去的动作。判据本身在内核（<c>IsLegal</c> 里同一条），
/// 这里只是把挡住的**那一条**取出来，好在审计里说出"是哪个来源挡的"。</description></item>
/// </list>
/// <para>
/// 两道都不在本类<b>产生</b>任何知识：门的输入只有"当帧状态 + 约束集 + ledger + 档位"，输出只有
/// "放行 / 拒绝原因 / 来源族"。**唯一**的约束生产者是 <see cref="Runtime.BardConstraintSource"/>，
/// 不要在别处再写一份"哪些动作不许考虑"——那正是这次改造要拆掉的东西。
/// </para>
/// <para>
/// 顺序是先裁剪、后硬过滤：ledger里的是合法动作，硬过滤判不出来；反过来先判硬过滤再判裁剪，
/// 读数是"硬禁令挡了几条"，与"裁剪剔了几条"会互相吃掉，审计表就分不清是谁干的。
/// </para>
/// <para>
/// 三档全关（<see cref="BardConstraintProfile.Off"/>）时本门恒放行，于是候选域是**纯合法集**：
/// 这是"启发式裁剪关掉应该得到纯合法集"这条验收的可执行形式。
/// </para>
/// <para>
/// DoT 黑名单（时间轴声明"这个单位不可施加 DoT"）**不在这道门里**：它没有可承载的事实来源
/// （<c>PlanEnemySlot</c> 不记这个位，<see cref="PlanConstraintSet"/> 也没有"动作 × 目标"的合取禁令），
/// 而被它拦下的动作机制上仍然合法，所以它既不该进硬过滤、也不该在这里凭空判。
/// 改造前的 <c>AllowedByKnowledge</c> 那条判据在生产里从未被调用（死代码），行为上没有因此丢东西。
/// </para>
/// </summary>
internal static class BardCandidateGate
{
    /// <summary>
    /// 这一发能不能进候选域。
    /// </summary>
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

    // 爆发窗开着 = 三件 buff 任一还在。窗起点、死前相位分类、恢复期等放浪神与诊断的 Burst 标签
    // 读**同一份**判据。
    public static bool IsBurstWindowOpen(in BardState state) =>
        state.RagingRemainingMs > 0 || state.BattleVoiceRemainingMs > 0 || state.RadiantFinaleRemainingMs > 0;
}
