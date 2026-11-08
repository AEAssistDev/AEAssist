using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// DoT 续期门：只续期的动作（伶牙俐齿）在**不值得续**的时候不进候选域。
///
/// <para>
/// <b>为什么这不是第二套策略判据。</b>候选域里已经有同形状的剪枝——爆发开关在窗外不进候选
/// （见 <see cref="BardPlanningKernel.CandidateActions"/> 里的「开关层」）。那里的理由是
/// "窗外交出去的乘区状态没有东西可乘"，这里的理由是"被顶掉的有效剩余时长没有东西可换"。
/// 两者都**合法**（玩家手按照样打得出），只是不该由规划器挑；所以判据放在候选域而不是
/// <see cref="BardPlanningKernel.IsLegal"/>，世界一致性测试因此不受影响。
/// </para>
/// <para>
/// <b>实测缺口（2026-11-05）。</b>150 s 的 lindwurm 里 21 次伶牙俐齿，每次都在
/// 剩余 17–35 秒时续，即"还早得很"。把它禁掉之后同一场：
/// <c>objective 86619 → 87270</c>、<c>direct 59845 → 60585</c>、而 <c>dot 5670 → 5670</c>
/// **一位都没变**。也就是说这 21 次续期换来的 DoT 收益恰好是零，只花掉了 GCD。
/// </para>
/// <para>
/// <b>为什么"零收益"却会被搜索挑中。</b>搜索的视界是截断式的（
/// <see cref="BardPlanningKernel"/> 那一侧给的 lookahead）：<c>HorizonScore</c> 只把
/// <c>[now, horizon]</c> 里**落在槽位存续期内**的跳算进来。DoT 还剩 27.5 秒、视界 37.5 秒时，
/// 续期会让原本"之后才跳"的 3 跳落进视界，于是账面多了 3 跳；而"这 3 跳本来也会跳，
/// 只是晚一点"这笔账在视界之外，看不见。快照倍率不变时，这纯粹是把未来的存量搬到现在，
/// 记账却像是新赚的——这就是"按被顶掉的剩余时长定价"要修的东西。
/// </para>
/// <para>
/// <b>判据取两条，各自对应一种真的该续的情形：</b>
/// <list type="number">
/// <item><description><b>快断了</b>（剩余 ≤ <see cref="RefreshDeadlineMs"/>）：不续就掉，
/// 掉完要重新铺两条（烈毒咬箭 150 + 狂风蚀箭 100 = 250 威力），比重续（100 威力）贵。</description></item>
/// <item><description><b>能换到更高的快照</b>（新倍率 / 旧倍率 &gt; <see cref="RefreshRatioThreshold"/>）：
/// 爆发窗里续一次，之后 45 秒每一跳都按窗内倍率结算，这是诗人最值钱的一次决策，
/// 也正是 <see cref="BardDotValuation.RefreshRatioThreshold"/> 记着的同一条线。</description></item>
/// </list>
/// 两条都不满足 ⇒ 这一发既不会多跳、也不会跳得更疼，只是把存量挪了个位置。
/// </para>
/// <para>
/// <b>只管"只续期"的动作。</b>烈毒咬箭 / 狂风蚀箭会**新挂**一条 DoT（<c>RefreshOnly == false</c>），
/// 那是在补缺口不是续期，一律放行——把它们也挡掉会让 DoT 真的掉光。
/// </para>
/// </summary>
public static class BardDotRefreshGate
{
    /// 剩余多久算"快断了"。取 1.2 个 GCD 槽：短到必须马上行动，长到不会因为一帧的排队误差误判。
    /// </summary>
    public const long RefreshDeadlineMs = 3_000;

    /// <summary>
    /// "为了换更高的快照而提前续期"允许提前到剩余多少毫秒。
    ///
    /// <para>
    /// 为什么换快照也要有距离限制：快照升级换来的是**剩余那几跳**按更高倍率结算，
    /// 而剩余越长、这几跳越多，看上去越赚——但真实玩法里多出来的那部分并不在多跳，
    /// 而在"下一次续期的时机"。实测（2026-11-05）只按倍率比 1.216 放行时，
    /// 续期点落在剩余 17.5 秒、10 秒处：倍率确实涨了，可那几跳本来也会跳，
    /// 而参考序列在同一条战里 `clip = 10.7 s/min`，我们 `21.3`。
    /// </para>
    /// <para>
    /// 8 000 与 <see cref="BardTuning.DotRefreshWindowMs"/> 的默认值相同：那条参数虽然
    /// 在决策链上没有消费者，但它记录的**意图**（"在到期前 8 秒内才考虑续期"）正是这里要的。
    /// </para>
    /// </summary>
    public const long SnapshotRefreshWindowMs = 8_000;

    /// <summary>
    /// 快照倍率涨到多少倍才值得提前续期。
    ///
    /// <para>
    /// 1.216 不是拍的：续期的机会成本是"少打一发 ~220 威力 GCD"，收益是
    /// <c>675 × (1 − M_old / M)</c>（两条 DoT 满 15 跳的合计威力 675），
    /// 两者相等解出 <c>M / M_old ≈ 1.216</c>。与 <see cref="BardDotValuation.RefreshRatioThreshold"/>
    /// 同一条线——那边是 AI 侧估值用的，这边是内核候选域用的，口径必须一致，
    /// 否则"搜索挑的"和"估值推荐的"会在同一帧给出相反答案。
    /// </para>
    /// </summary>
    public const float RefreshRatioThreshold = 1.216f;

    /// <summary>事实表里挂在目标身上的状态用这个 <c>Side</c> 标记（自身状态是 <c>self</c>）。</summary>
    private const string StatusSideTarget = "target";

    /// <summary>
    /// 这一发要不要进候选域。<paramref name="target"/> 必须是敌方目标的身份（自身动作用不到这个门）。
    /// </summary>
    /// <remarks>
    /// **判据按"这一发会不会clip"而不是按动作区分。** 第一版只挡 <c>RefreshOnly == true</c>
    /// 的伶牙俐齿，结果搜索改用烈毒咬箭 / 狂风蚀箭去续同样的 DoT——两发都是"目标身上已经挂着、
    /// 续一次而已"，clip 一模一样，只是动作换了名字。实测那一版把伶牙俐齿 21 → 4、烈毒咬箭
    /// 2 → 17、狂风蚀箭 1 → 12，`objective` 反而从 86619 掉到 85784（烈的直伤 150 &gt; 伶牙 100，
    /// 却没换来更多的跳伤）。所以判据只看"这一发施加的 DoT 是不是全都已经在跳"，与动作无关。
    /// </remarks>
    public static bool ShouldOffer(in PlannerState state, BardActionSpec spec, PlanTargetId target)
    {
        var enemyIndex = state.IndexOfEnemy(target);
        if (enemyIndex < 0)
            return true;

        var effectiveAtMs = state.NowMs + spec.CastMs;
        var newMultiplierMilli = BardMechanics.PlanStatusBonus.At(in state, effectiveAtMs).DamageMultiplierMilli;

        var anyDotStatus = false;
        var establishes = false;
        var worth = false;
        foreach (var status in spec.AppliedStatuses)
        {
            // 只看"会跳伤害的目标侧状态"：鹰眼之类自身 proc 与续期定价无关。
            if (status.Side != StatusSideTarget || status.PotencyPerTick <= 0f)
                continue;

            anyDotStatus = true;
            var slotIndex = IndexOfEnemyStatus(in state, enemyIndex, status.StatusId);

            // 没挂着 / 已经掉了 ⇒ 这一发在补缺口，不是续期。放行。
            if (slotIndex < 0 || !state.Enemies[enemyIndex].Statuses[slotIndex].IsActiveAt(state.NowMs))
            {
                establishes = true;
                continue;
            }

            var slot = state.Enemies[enemyIndex].Statuses[slotIndex];
            var remainingMs = slot.RemainingAtMs(state.NowMs);

            // ① 快断了：不续就掉。
            if (remainingMs <= RefreshDeadlineMs)
            {
                worth = true;
                continue;
            }

            // ② 进窗了、而且能换到更高的快照：这才是"提前续期"唯一说得通的情形。
            //
            // 两条都要：只看倍率会把续期点推到剩余十几秒（实测 clip 21.3 vs 参考 10.7），
            // 只看时间则会在倍率没涨时白续一次。
            if (remainingMs <= SnapshotRefreshWindowMs && IsSnapshotGain(slot, newMultiplierMilli))
                worth = true;
        }

        // 压根没有目标侧 DoT 状态（不是 DoT 动作）⇒ 这门不管它。
        if (!anyDotStatus)
            return true;

        // 只要有一条 DoT 要新挂，这一发就不只是续期：缺口必须补，clip 与否都得放行。
        if (establishes)
            return true;

        return worth;
    }

    /// <summary>
    /// 这一发要挂的**每一条**目标侧 DoT 都还挂着、而且剩余都不超过 <paramref name="windowMs"/>。
    ///
    /// <para>
    /// 合并重铺（伶牙俐齿）的代价是"两条 DoT 的剩余整段作废"，所以只有当两条都已进入快要重铺的
    /// 那一段时，它省下的那一格 GCD 才是净赚。`ShouldOffer` 判"值不值得续"，这一个判"合并划不划算"。
    /// </para>
    /// </summary>
    /// <summary>
    /// 这一发要挂的**那一条**目标侧 DoT 在目标身上还剩多少毫秒。
    ///
    /// <para>
    /// 没挂着 / 已经掉了返回 0（调用方按"到期"处理，即"这一发是在补缺口"），
    /// 目标不在帧里返回 -1（调用方当作"读不到"，不要据此剪掉候选）。
    /// 单条 DoT 的提前重铺会同时付出 clip 与相位错位的代价，判据需要这个读数；
    /// 伶牙俐齿要挂两条，用 <see cref="AllDotsWithin"/>。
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

    public static bool AllDotsWithin(
        in PlannerState state, BardActionSpec spec, PlanTargetId target, long windowMs)
    {
        var enemyIndex = state.IndexOfEnemy(target);
        if (enemyIndex < 0)
            return false;

        var anyDotStatus = false;
        foreach (var status in spec.AppliedStatuses)
        {
            if (status.Side != StatusSideTarget || status.PotencyPerTick <= 0f)
                continue;

            anyDotStatus = true;
            var slotIndex = IndexOfEnemyStatus(in state, enemyIndex, status.StatusId);
            if (slotIndex < 0)
                return false;

            var slot = state.Enemies[enemyIndex].Statuses[slotIndex];
            if (!slot.IsActiveAt(state.NowMs) || slot.RemainingAtMs(state.NowMs) > windowMs)
                return false;
        }

        return anyDotStatus;
    }

    /// <summary>
    /// 新快照是否值得顶上旧快照。旧快照未锁定时**不能判**——"读不到"与"锁到 1.0"是两回事
    /// （见 <see cref="PlanDotSnapshot.UnknownMilli"/> 的文档），拿不准就放行，让估值去算。
    /// </summary>
    private static bool IsSnapshotGain(PlanStatusSlot slot, int newMultiplierMilli)
    {
        var snapshot = slot.DotSnapshot;
        if (!snapshot.IsLocked || snapshot.DamageMultiplierMilli == PlanDotSnapshot.UnknownMilli)
            return true;
        if (newMultiplierMilli == PlanDotSnapshot.UnknownMilli)
            return true;

        var oldMilli = snapshot.DamageMultiplierMilli;
        if (oldMilli <= 0)
            return true;

        return newMultiplierMilli > oldMilli * RefreshRatioThreshold;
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
