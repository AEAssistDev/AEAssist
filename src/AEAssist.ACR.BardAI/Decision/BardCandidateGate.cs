using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 候选资格与目标投影。**只回答候选资格 / 目标投影，不改估值、不写跨帧状态**：这里没有字段、
/// 不读时钟、不碰 <see cref="BardPolicy"/> 的实例状态；帧事实与玩家控制都按参数传入。
/// <list type="bullet">
/// <item>候选资格：<see cref="AllowedByKnowledge"/>（`Ready` + 玩家控制 + DoT 黑名单）、
/// <see cref="ActionInRange"/>、<see cref="IsDotAction"/>、<see cref="RequiredDotTicks"/>；</item>
/// <item>目标投影：<see cref="PickSecondaryTarget"/> 挑第二个焦点，<see cref="ProjectTargetState"/>
/// 把一帧状态换成"以这个目标为准"的那一份。</item>
/// </list>
/// 打分在 `BardExpectedGain`，候选面输出在决策循环里。
/// </summary>
internal static class BardCandidateGate
{
    /// <summary>
    /// 动作 mask：**只剩"能不能用"与"玩家要不要用"**。
    /// `view.Ready` 已包含等级 / 复唱 / 射程 / `PreconditionsMet`（后者才是"诗心够了没、proc 在不在"
    /// 这类**能不能放**的事实，见 `test/AEAssist4.Simulation/SimulatedCombatWorld.Action.cs:31`）。
    /// 除此之外**这条判据只管"能不能用"**：防御技、爆发时机、诗心层数、伶牙俐齿的到期/快照、换歌时机这些
    /// 战术判断不在这里，它们在 <see cref="GreedyCandidates"/> 的候选域门与 <see cref="BardExpectedGain"/> 的收益算术里。
    /// 为什么不能靠 mask 兜底：mask 是"人写的硬规则"，它让模型永远学不到"这一发现在不划算"——
    /// 一旦估值与掩码打架，读数就看不出是哪一边错了（把 PP / 伶牙俐齿 / 歌轴写进 mask 就会这样把它们冻住）。
    /// </summary>
    internal static bool AllowedByKnowledge(
        BardAction action,
        in BardActionView view,
        in BardState state,
        BardControl control)
        => AllowedByKnowledge(action, view, state, control, constraints: null, atMs: 0);

    /// <summary>
    /// 同一条候选资格，再加**规划器约束**这一道。
    ///
    /// <para>
    /// 为什么不把约束并进 <see cref="BardControl.IsBlocked"/>：控制层是"玩家按了什么"，
    /// 约束是"这一刻整个搜索域里什么不许做"——后者还包括时间轴窗口、行动锁这些玩家没按过的。
    /// 两者压成一个，<see cref="PlanConstraintOwnership"/> 的三档归属就永远没有读者。
    /// </para>
    /// <para>
    /// <paramref name="constraints"/> 为 null 时**逐位等同于**不给约束时的行为。
    /// 这条"不给就等于不存在"的形状是有意的：约束接进来不能顺便改掉默认行为，
    /// 否则"接了约束"与"改了策略"两件事会同时发生，读数分不开。
    /// </para>
    /// </summary>
    internal static bool AllowedByKnowledge(
        BardAction action,
        in BardActionView view,
        in BardState state,
        BardControl control,
        PlanConstraintSet? constraints,
        long atMs)
    {
        if (!view.Ready || control.IsBlocked(action))
            return false;
        // DoT 黑名单是**环境硬约束**，不是估值：被时间轴声明为不可施加 DoT 的单位，
        // 三条 DoT 动作直接不进候选（世界侧也会拒绝）。没有目标表时这个位恒 false。
        if (IsDotAction(action) && state.CurrentTarget.IsDotBlacklisted)
            return false;
        if (constraints is null)
            return true;

        // 规划侧的动作种类：诗人的 GCD / oGCD 与 `PlanActionKind` 一一对应。
        var kind = (BardActions.Of(action).Tags & BardActionTag.Gcd) != 0
            ? PlanActionKind.Gcd
            : PlanActionKind.Ogcd;
        return !constraints.IsProhibited(atMs, (int)BardActions.Of(action).CanonicalId, kind, PlanTargetId.None);
    }

    // 第二个焦点的搜索只换“目标相关状态”：当前目标、两条 DoT、快照与寿命。资源/歌/proc/GCD
    // 仍然是同一帧的事实，不能另造一份。
    internal static BardState ProjectTargetState(in BardState state, in BardTarget target) => state with
    {
        CurrentTarget = target,
        CausticRemainingMs = target.CausticRemainingMs,
        StormRemainingMs = target.StormRemainingMs,
        CausticSnapshotMultiplier = target.CausticSnapshotMultiplier,
        StormSnapshotMultiplier = target.StormSnapshotMultiplier,
    };

    internal static int RequiredDotTicks(BardAction action) => action switch
    {
        BardAction.CausticBite => 4,
        BardAction.Stormbite => 5,
        _ => 0,
    };

    internal static BardTarget? PickSecondaryTarget(in BardState state)
    {
        if (state.FocusTargetCount < 2)
            return null;
        for (var index = 0; index < 2; index++)
        {
            var candidate = index == 0 ? state.FocusTargetA : state.FocusTargetB;
            if (!candidate.IsAttackable
                || candidate.IsDotBlacklisted
                || candidate.ObjectId == state.CurrentTarget.ObjectId)
                continue;
            return candidate;
        }

        return null;
    }

    // 射程读观测层的 `RangeYalms`（观测层是策略的实例字段，按参数显式传入）；判据顺序与内联版逐字一致。
    internal static bool ActionInRange(BardAction action, in BardTarget target, BardObservation observation)
    {
        ref readonly var def = ref BardActions.Of(action);
        if (def.Target != ActionTargetCompatibility.Hostile)
            return true;
        var range = observation.View(action).RangeYalms;
        if (range is not { } maxRange || target.DistanceYalms is not { } distance)
            return true;
        return distance <= maxRange;
    }

    internal static bool IsDotAction(BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        return (def.Tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0;
    }

    // 爆发窗开着 = 三件 buff 任一还在。窗起点、死前相位分类、恢复期等放浪神与诊断的 Burst 标签
    // 读**同一份**判据。
    public static bool IsBurstWindowOpen(in BardState state) =>
        state.RagingRemainingMs > 0 || state.BattleVoiceRemainingMs > 0 || state.RadiantFinaleRemainingMs > 0;
}

