using AEAssist.ACR.BardAI.Policy;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一个爆发窗估计能为攒下的层腾出几个织入格——给缺口队列排序用的估计值，既不是严格上界也不是严格下界。
/// <para>
/// 公式：<c>floor(窗长 / GcdSlotMs) × MaxOgcdsPerGcdSlot − 窗内排班强制要交的 oGCD 件数</c>。槽长读职业事实
/// （<see cref="BardJobFacts.GcdSlotMs"/>），每槽几发读 <see cref="BardScheduler.MaxOgcdsPerGcdSlot"/>，减掉的按
/// <see cref="SchedulePlan.Default"/> 的 <see cref="SchedulePlan.BurstHead"/> 折算落点，只数落在窗内的。
/// </para>
/// <para>
/// 三处偏差：窗尾不完整的槽被丢掉（偏小，最多两格）；整数槽从窗头起算而真实 GCD 网格锚在
/// <see cref="BardScheduler.BurstAnchorMs"/>、每圈重写（偏大，最多两格）；同窗其它 oGCD 的实际占用不在这里扣
/// （偏大，三项里最大的一项，按资源逐行扣，见 <see cref="InventoryWeaveOccupancy"/>）。
/// </para>
/// <para>生产侧的织入预算由 <c>WeaveCapacityFact</c> 逐帧给，那是「本 GCD 还剩几发」的当帧读数，两条算术刻意不共用。</para>
/// </summary>
internal static class InventoryWeaveCapacity
{
    /// <summary>这一窗的织入格估计，下限 0；偏差方向见类型注释。</summary>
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
