using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// 候选资格与目标投影。**只回答候选资格 / 目标投影，不改估值、不写跨帧状态**：这里没有字段、
/// 不读时钟、不碰 <see cref="BardPolicy"/> 的实例状态；帧事实与玩家控制都按参数传入。
/// <list type="bullet">
/// <item>候选资格：<see cref="AllowedByKnowledge"/>（`Ready` + 玩家控制 + DoT 黑名单）、
/// <see cref="ActionInRange"/>、<see cref="IsDotAction"/>、<see cref="RequiredDotTicks"/>；</item>
/// <item>目标投影：<see cref="PickSecondaryTarget"/> 挑第二个焦点，<see cref="ProjectTargetState"/>
/// 把一帧状态换成"以这个目标为准"的那一份。</item>
/// </list>
/// 打分在 `BardDamageModel`，搜索在 <see cref="BardSequenceSearch"/>，候选面输出在决策循环里。
/// </summary>
internal static class BardCandidateGate
{
    /// <summary>
    /// 动作 mask：**只剩"能不能用"与"玩家要不要用"**（objective v2 §5，owner 第 4 条）。
    /// `view.Ready` 已包含等级 / 复唱 / 射程 / `PreconditionsMet`（后者才是"诗心够了没、proc 在不在"
    /// 这类**能不能放**的事实，见 `test/AEAssist4.Simulation/SimulatedCombatWorld.Action.cs:31`）。
    /// 除此之外**一条战术判据都不留**：防御技、爆发时机、诗心层数、伶牙俐齿的到期/快照、换歌时机、
    /// AoE 命中数——v2 起全部由 <see cref="BardObservation.ExpectedPotency"/> 定价。
    /// 为什么不能靠 mask 兜底：mask 是"人写的硬规则"，它让模型永远学不到"这一发现在不划算"——
    /// 一旦估值与掩码打架，读数就看不出是哪一边错了（v1 的 PP / 伶牙俐齿 / 歌轴都是这么被冻住的）。
    /// </summary>
    internal static bool AllowedByKnowledge(
        BardAction action,
        in BardActionView view,
        in BardState state,
        BardControl control)
    {
        if (!view.Ready || control.IsBlocked(action))
            return false;
        // DoT 黑名单是**环境硬约束**，不是估值：被时间轴声明为不可施加 DoT 的单位，
        // 三条 DoT 动作直接不进候选（世界侧也会拒绝）。没有目标表时这个位恒 false。
        return !IsDotAction(action) || !state.CurrentTarget.IsDotBlacklisted;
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
    // 读**同一份**判据（A4/A5-lite 之前后两处各有一份同值 private 副本，已删）。
    public static bool IsBurstWindowOpen(in BardState state) =>
        state.RagingRemainingMs > 0 || state.BattleVoiceRemainingMs > 0 || state.RadiantFinaleRemainingMs > 0;
}
