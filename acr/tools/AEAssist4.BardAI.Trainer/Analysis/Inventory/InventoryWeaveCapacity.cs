using AEAssist.ACR.BardAI.Policy;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个爆发窗**估计能为攒下的层腾出几个织入格**——给缺口队列排序用的估计值，
/// **既不是严格上界也不是严格下界**。
///
/// <para>
/// 公式：<c>floor(窗长 / GcdSlotMs) × MaxOgcdsPerGcdSlot − 窗内排班强制要交的 oGCD 件数</c>。
/// 槽长读职业事实（<see cref="BardJobFacts.GcdSlotMs"/>），每槽几发读入口包执行层的宿主策略默认值
/// （<see cref="BardScheduler.MaxOgcdsPerGcdSlot"/>，不是 FFXIV 规则）；减掉的那些按
/// <see cref="SchedulePlan.Default"/> 的 <see cref="SchedulePlan.BurstHead"/> 折算落点
/// （窗头 + 槽偏移 × GCD + 织入格偏移 × <see cref="BardScheduler.WeaveLockBudgetMs"/>），只数落在窗内的。
/// </para>
/// <para>
/// <b>三个方向的偏差</b>：
/// <list type="number">
/// <item>窗长按整槽 <c>floor</c> 取整，丢掉窗尾那个不完整的槽——偏小，最多差两格
/// （丢掉的那一槽本身能装两发）。</item>
/// <item>整数槽从窗头起算，而真实的 GCD 网格锚在 <see cref="BardScheduler.BurstAnchorMs"/>（每圈重写）：
/// 窗头通常落在某个 GCD 槽的中间，那一槽的两格可能已经有几格在窗头之前用掉了，这里仍按两格计——偏大，
/// 最多差两格；它和第 1 项的偏小常常互相抵消，但不保证。</item>
/// <item>只扣了排班强制交出的那几件，**没扣同一窗里其它 oGCD 的实际占用**——偏大，而且是三项里最大的一项。
/// 那一项按资源逐行扣（见 <see cref="InventoryWeaveOccupancy"/>），不在这里扣：本方法只回答
/// "整窗一共几格"，占用是每一行自己的事。</item>
/// </list>
/// </para>
/// <para>
/// 余下的偏差也不构成承诺：目标切换、让位规则（<c>BardScheduleArbiter.MinWeaveSlotsToYield</c> = 2）、
/// 玩家手速与网络延迟、动作队列提前接受（500 ms 窗口里放行的那一发跨在两拍之间）都会让真实可用的格更少。
/// </para>
/// <para>
/// <b>不影响生产</b>：生产侧的织入预算由 <c>WeaveCapacityFact</c> 逐帧给，那是"本 GCD 还剩几发"的当帧读数；
/// 这里是"整窗有几格"的窗级估计，两条算术刻意不共用。
/// </para>
/// </summary>
internal static class InventoryWeaveCapacity
{
    /// <summary>
    /// 这一窗的织入格估计：整 GCD 槽 × 每槽两发，减去窗内已被窗头排班占掉的件数，下限 0。
    /// 不是严格上界也不是严格下界，偏差方向见类型注释。
    /// </summary>
    public static int EstimateOf(long startMs, long endMs)
    {
        var lengthMs = endMs - startMs;
        if (lengthMs <= 0)
            return 0;

        var slots = (lengthMs / BardJobFacts.GcdSlotMs) * BardScheduler.MaxOgcdsPerGcdSlot;
        var scheduled = ScheduledBurstHeadWithin(startMs, endMs);
        return (int)Math.Max(0, slots - scheduled);
    }

    // 窗头排班里有几件落在 [startMs, endMs)：落点与 `BardScheduler` 的交出时刻同一算式
    // （槽偏移 × GCD + 织入格偏移 × 动画锁预算），这样第二格的排班也不会被漏数。
    private static int ScheduledBurstHeadWithin(long startMs, long endMs)
    {
        var count = 0;
        foreach (var step in SchedulePlan.Default.BurstHead)
        {
            var atMs = startMs
                + (step.GcdOffset * BardJobFacts.GcdSlotMs)
                + (Math.Max(0, step.WeaveSlot) * BardScheduler.WeaveLockBudgetMs);
            if (atMs >= startMs && atMs < endMs)
                count++;
        }

        return count;
    }
}
