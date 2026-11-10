using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// DoT 续期门：一次续期（伶牙俐齿或单条重铺）**净收益不为正**的时候不进候选域。
///
/// <para>
/// <b>判据是一笔每秒威力账，不是几条阈值</b>（用户 2026-11-10 口径）：目标身上这条 DoT 还剩
/// <c>t1</c> 毫秒、身上那份快照的倍率是 <c>s1</c>，此刻自己身上的增伤倍率是 <c>s2</c>。刷新之后
/// 未来 45 秒里这条 DoT 会按 <c>s2</c> 跳满 15 跳，不刷则只有剩下的那几跳按 <c>s1</c> 跳完就断；
/// 两者的差就是这一发买到的威力，再减掉它花掉的那个 GCD（填充 GCD 的期望威力，
/// 见 <see cref="FillerGcdPotency"/>）。这笔账为正才刷。
/// </para>
/// <para>
/// <b>为什么"越晚刷越好"不需要另一条规则。</b>在同一个 buff 窗里 <c>s2</c> 是常量，而剩余跳数
/// <c>n</c> 随时间下降，所以 <c>15·s2 − n·s1</c> 单调变大——账自己会在窗内越来越划算，早刷永远
/// 不如晚刷（早刷唯一多出来的东西，是把旧 DoT 还没跳完的那几跳作废）。这也是"窗内任何时刻刷新
/// 都能快照到完整 45 秒"这句话的算术后果：能快照多少秒与刷的时刻无关，只与被作废的存量有关。
/// </para>
/// <para>
/// <b>为什么不是"到她快断了才刷"。</b>只看剩余时长会在倍率没涨时白花一个 GCD（把旧存量挪个位置，
/// 一跳不多）；只看倍率比又会在窗刚开、旧 DoT 还剩 40 秒时把整段存量作废（实测 clip 21.3 s/min，
/// 参考 10.7）。两个量必须进同一笔账，才能同时回答"值不值"和"什么时候值"。
/// </para>
/// <para>
/// <b>只管"重铺"这一半。</b>目标身上没挂 / 已经掉了的那条不算续期，是在补缺口，一律放行：
/// 挡掉它会真的把 DoT 放掉。
/// </para>
/// </summary>
public static class BardDotRefreshGate
{
    /// <summary>
    /// 一个 GCD 拿去打填充的期望威力。爆发射击 220；它每次施放有 35% 概率给一发辉煌箭（280），
    /// 所以期望是 <c>220 + 0.35 × 60 ≈ 241</c>；扣掉"proc 偶尔被顶掉"的那一点，取 235
    /// （用户 2026-11-10：「filler 的期望收益是 230 多一点，考虑触发辉煌，比平均 220 高」）。
    /// </summary>
    public const float FillerGcdPotency = 235f;

    /// <summary>
    /// 剩余不足一个 GCD 时必须刷：再等这一发就掉了，而掉完要**两个** GCD 才能重铺
    /// （烈毒咬箭 + 狂风蚀箭各一次），比提前一格贵得多。这条是安全线，不是收益判据。
    /// </summary>
    public const long RefreshDeadlineMs = 3_000;

    /// <summary>事实表里挂在目标身上的状态用这个 <c>Side</c> 标记（自身状态是 <c>self</c>）。</summary>
    private const string StatusSideTarget = "target";

    /// <summary>
    /// 这一刻续期的**净收益**（威力单位，已扣掉那个 GCD）：这一发自己的直接威力，加上它买到的
    /// 跳伤增量，再减去同一格拿去做填充的期望威力。读不到快照 / 读不到目标时返回
    /// <see cref="float.NaN"/>——"不知道"不能当成"不赚"，调用方必须放行。
    /// </summary>
    /// <param name="state">当前规划状态。</param>
    /// <param name="spec">要施放的动作（决定它续的是哪几条 DoT）。</param>
    /// <param name="target">施放的目标（必须是敌人；自身动作用不到这门）。</param>
    /// <param name="effectiveAtMs">这一发生效的时刻（快照就是那一刻拍的，所以倍率也读那一刻）。</param>
    public static float NetGainAt(
        in PlannerState state, BardActionSpec spec, PlanTargetId target, long effectiveAtMs)
    {
        var gain = TickGainAt(in state, spec, target, effectiveAtMs);
        if (float.IsNaN(gain))
            return float.NaN;

        var multiplier = NewMultiplierAt(in state, effectiveAtMs);
        if (float.IsNaN(multiplier))
            return float.NaN;

        // 这一发自己的直接威力与填充那一发都按同一个倍率折算，才能和跳伤增量放在一条式子里。
        return ((spec.Potency - FillerGcdPotency) * multiplier) + gain;
    }

    /// <summary>
    /// 这一发买到的**跳伤增量**（威力单位，**不含**那个 GCD 的机会成本）：对每条要续的 DoT 算
    /// <c>单跳威力 × [15 × s2 − n × s1 − (15 − n)]</c>。三个括号项分别是：刷新后未来 45 秒按新快照
    /// 跳满的 15 跳、旧快照本来还能跳完的 n 跳、以及那 n 跳到期之后本来也会以基准倍率 1.0 重挂的
    /// 那部分（基准反事实，与 <see cref="BardExpectedGain"/> 的 DoT 差价同一口径——两处必须同源，
    /// 否则门放行的和估值推荐的会在同一帧给出相反答案）。
    /// <para>
    /// <b>为什么这条式子自然给出"窗内越晚刷越赚"</b>：窗内 <c>s2 = s1 = M</c> 时它退化成
    /// <c>(15 − n) × (M − 1)</c>——旧 DoT 剩余越多（<c>n</c> 越大，刚刷过），这一发越是白顶掉
    /// 一段已经按高倍率跳着的存量。而在窗外刷新（<c>s1 = 1</c>）时 <c>n</c> 恰好被约掉：
    /// 早刷晚刷一样值，只是白花一个 GCD。
    /// </para>
    /// </summary>
    public static float TickGainAt(
        in PlannerState state, BardActionSpec spec, PlanTargetId target, long effectiveAtMs)
    {
        var enemyIndex = state.IndexOfEnemy(target);
        if (enemyIndex < 0)
            return float.NaN;

        var multiplier = NewMultiplierAt(in state, effectiveAtMs);
        if (float.IsNaN(multiplier))
            return float.NaN;

        var total = 0f;
        var anyDotStatus = false;
        foreach (var status in spec.AppliedStatuses)
        {
            // 只看"会跳伤害的目标侧状态"：鹰眼之类自身 proc 与续期定价无关。
            if (status.Side != StatusSideTarget || status.PotencyPerTick <= 0f)
                continue;

            anyDotStatus = true;
            var slotIndex = IndexOfEnemyStatus(in state, enemyIndex, status.StatusId);
            if (slotIndex < 0)
            {
                // 没挂着：这一发在补缺口，整条 15 跳都是新赚的。
                total += status.PotencyPerTick * BardJobFacts.DotFullTicks * multiplier;
                continue;
            }

            var slot = state.Enemies[enemyIndex].Statuses[slotIndex];
            if (!slot.IsActiveAt(state.NowMs) || !slot.HasKnownExpiry)
            {
                total += status.PotencyPerTick * BardJobFacts.DotFullTicks * multiplier;
                continue;
            }

            var oldMultiplier = SnapshotMultiplierOf(in slot);
            if (float.IsNaN(oldMultiplier))
                return float.NaN;

            var ticksLeft = Math.Clamp(
                BardRewardModel.CountTicksOver(state.NowMs, slot.ExpiresAtMs), 0, BardJobFacts.DotFullTicks);
            total += status.PotencyPerTick
                     * ((BardJobFacts.DotFullTicks * multiplier)
                        - (ticksLeft * oldMultiplier)
                        - (BardJobFacts.DotFullTicks - ticksLeft));
        }

        // 压根没有目标侧 DoT 状态（不是 DoT 动作）⇒ 这门不管它，按 0 增量交给调用方。
        return anyDotStatus ? total : 0f;
    }

    /// <summary>
    /// 这一发要不要进候选域。<paramref name="target"/> 必须是敌方目标的身份（自身动作用不到这个门）。
    /// </summary>
    public static bool ShouldOffer(in PlannerState state, BardActionSpec spec, PlanTargetId target)
    {
        var enemyIndex = state.IndexOfEnemy(target);
        if (enemyIndex < 0)
            return true;

        var anyDotStatus = false;
        var establishes = false;
        var expiring = false;
        var present = 0;
        foreach (var status in spec.AppliedStatuses)
        {
            if (status.Side != StatusSideTarget || status.PotencyPerTick <= 0f)
                continue;

            anyDotStatus = true;
            var slotIndex = IndexOfEnemyStatus(in state, enemyIndex, status.StatusId);
            if (slotIndex < 0)
            {
                // **只续期**的状态（伶牙俐齿的两条 `RefreshOnly`）没挂着时这一发什么也不会发生；
                // 会新挂的状态（烈毒咬箭 / 狂风蚀箭）没挂着时是在补缺口。
                if (!status.RefreshOnly)
                    establishes = true;
                continue;
            }

            var slot = state.Enemies[enemyIndex].Statuses[slotIndex];
            if (!slot.IsActiveAt(state.NowMs) || !slot.HasKnownExpiry)
            {
                if (!status.RefreshOnly)
                    establishes = true;
                continue;
            }

            present++;
            if (slot.RemainingAtMs(state.NowMs) <= RefreshDeadlineMs)
                expiring = true;
        }

        // 压根没有目标侧 DoT 状态（不是 DoT 动作）⇒ 这门不管它。
        if (!anyDotStatus)
            return true;

        // 一条都续不上（纯续期动作而目标身上本来就没挂）⇒ 这一发是空转，不进域。
        if (present == 0 && !establishes)
            return false;

        // 有一条要新挂 ⇒ 这一发不只是续期，缺口必须补。
        if (establishes)
            return true;

        // 有一条快断了 ⇒ 安全线，收益为负也要刷（掉完要花两个 GCD 重铺）。
        if (expiring)
            return true;

        var net = NetGainAt(in state, spec, target, state.NowMs + spec.CastMs);
        return float.IsNaN(net) || net > 0f;
    }

    /// <summary>
    /// 这一发要挂的**那一条**目标侧 DoT 在目标身上还剩多少毫秒。
    ///
    /// <para>
    /// 没挂着 / 已经掉了返回 0（调用方按"到期"处理，即"这一发是在补缺口"），
    /// 目标不在帧里返回 -1（调用方当作"读不到"，不要据此剪掉候选）。
    /// </para>
    /// </summary>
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

    // 刷新的那一刻会锁进去的倍率（自身增伤 × 队伍支援），千分比折成倍数。
    private static float NewMultiplierAt(in PlannerState state, long effectiveAtMs) =>
        BardMechanics.PlanStatusBonus.At(in state, effectiveAtMs).DamageMultiplierMilli
        / BardRewardModel.MilliScale;

    // 旧快照锁着的倍率。**未锁定返回 NaN**："读不到"与"锁到 1.0"是两回事，
    // 按 1.0 兜底会把"不知道"算成"知道它没加成"。
    private static float SnapshotMultiplierOf(in PlanStatusSlot slot)
    {
        var snapshot = slot.DotSnapshot;
        if (!snapshot.IsLocked || snapshot.DamageMultiplierMilli == PlanDotSnapshot.UnknownMilli)
            return float.NaN;
        return snapshot.DamageMultiplierMilli / BardRewardModel.MilliScale;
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
