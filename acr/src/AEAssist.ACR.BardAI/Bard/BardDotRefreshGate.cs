using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>续期这件事共用的两样东西：安全线常量与「这条 DoT 还剩多少」的读法。</summary>
/// <para>收益判据不在这里：一次续期值不值，唯一口径是 <c>BardExpectedGain.RefreshSlotGain</c>——把手里那条 DoT 剩余的跳从旧快照倍率换成这一发会锁进去的新倍率，
/// 差价够不够付这一发 GCD。本类型只回答「还剩多少」，不回答「该不该续」：两套并行判据会在同一次续期上给出不同答案，而这类分歧两边都不抛异常。</para>
/// <para>留下的只有 uptime 地板：剩余不足一个 GCD 时必须刷，由 <see cref="BardSafetyPolicy.TryGetForcedRefresh"/> 的安全线执行、不经过候选打分。</para>
public static class BardDotRefreshGate
{
    /// <summary>剩余不足一个 GCD 时必须刷：再等这一发就掉了，而掉完要两个 GCD 才能重铺（烈毒咬箭 + 狂风蚀箭各一次）。这条是安全线，不是收益判据。</summary>
    public const long RefreshDeadlineMs = 3_000;

    /// <summary>事实表里挂在目标身上的状态用这个 <c>Side</c> 标记（自身状态是 <c>self</c>）。</summary>
    private const string StatusSideTarget = "target";

    /// <summary>这一发要挂的那一条目标侧 DoT 在目标身上还剩多少毫秒。</summary>
    /// <para>没挂着 / 已经掉了返回 0（调用方按「到期」处理，即「这一发是在补缺口」）；目标不在帧里返回 -1（调用方当作「读不到」，不要据此剪掉候选）。</para>
    public static long DotRemaining(in PlannerState state, BardActionSpec spec, PlanTargetId target)
    {
        var enemyIndex = state.IndexOfEnemy(target);
        if (enemyIndex < 0)
            return -1;

        foreach (var status in spec.AppliedStatuses)
        {
            if (status.Side != StatusSideTarget || status.PotencyPerTick <= 0f)
                continue;

            var slotIndex = IndexOfEnemyStatus(in state, enemyIndex, status.StatusId);
            if (slotIndex < 0)
                return 0;

            var slot = state.Enemies[enemyIndex].Statuses[slotIndex];
            return slot.IsActiveAt(state.NowMs) ? slot.RemainingAtMs(state.NowMs) : 0;
        }

        return -1;
    }

    private static int IndexOfEnemyStatus(in PlannerState state, int enemyIndex, uint statusId)
    {
        var statuses = state.Enemies[enemyIndex].Statuses;
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            if (statuses[index].IsUsed && statuses[index].StatusId == statusId)
                return index;
        }

        return -1;
    }
}
