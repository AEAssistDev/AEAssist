using System.Globalization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 原则 3（DoT）：世界 ledger 的覆盖率、提前刷新造成的裁剪（折算到每分钟），以及按
/// <c>tickPotency × [15·M_new − n·M_old − (15 − n)] / M_new</c> 求和的刷新净收益。
/// 刷新判定：某条 DoT 的剩余在相邻两帧之间抬升且新剩余 ≥ 40 秒（施加 / 刷新），旧剩余取抬升前一帧；
/// 只有旧剩余 &gt; 0 才算刷新（"重新铺"不是刷新，不计快照收益）。
/// </summary>
internal static class BardKpiDotCalculator
{
    // 新剩余达到共享阈值（44 秒）即视为"刚被拍满"：帧在提交前采好，套用之后第一次看到时约 44_900ms。
    private const long FreshApplyThresholdMs = BardKpiDotConstants.FreshApplyThresholdMs;

    private static readonly string CausticKey = BardActions.Of(BardAction.CausticBite).Key.Value;
    private static readonly string StormKey = BardActions.Of(BardAction.Stormbite).Key.Value;

    internal static void Calculate(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        draft.AddMetric(BardKpiMetric.Measured(
            "dot-uptime",
            BardKpiDirection.Higher,
            input.DotUptime,
            "ratio",
            input.DotUptimeSource));
        ReportRefreshes(input, draft);
    }

    // 一次遍历同时算两条 DoT 的裁剪与快照净收益（两者的"刷新"定义完全相同）。
    private static void ReportRefreshes(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var causticClipMs = 0L;
        var stormClipMs = 0L;
        var causticNet = 0d;
        var stormNet = 0d;
        var refreshes = 0;

        for (var index = 1; index < frames.Count; index++)
        {
            var previous = frames[index - 1];
            var current = frames[index];

            if (current.CausticRemainingMs > previous.CausticRemainingMs
                && previous.CausticRemainingMs > 0
                && current.CausticRemainingMs >= FreshApplyThresholdMs)
            {
                refreshes++;
                causticClipMs += previous.CausticRemainingMs;
                causticNet += SnapshotTerm(
                    previous.CausticRemainingMs,
                    previous.CausticSnapshotMultiplier,
                    current.CausticSnapshotMultiplier,
                    BardDotValuation.CausticTickPotency);
            }

            if (current.StormRemainingMs > previous.StormRemainingMs
                && previous.StormRemainingMs > 0
                && current.StormRemainingMs >= FreshApplyThresholdMs)
            {
                refreshes++;
                stormClipMs += previous.StormRemainingMs;
                stormNet += SnapshotTerm(
                    previous.StormRemainingMs,
                    previous.StormSnapshotMultiplier,
                    current.StormSnapshotMultiplier,
                    BardDotValuation.StormTickPotency);
            }
        }

        ReportClip(input, draft, causticClipMs, stormClipMs, refreshes);
        ReportSnapshotNet(draft, causticNet, stormNet, refreshes);
    }

    private static void ReportClip(
        BardKpiInput input, BardKpiCalculator.Draft draft, long causticClipMs, long stormClipMs, int refreshes)
    {
        if (input.ActiveMs <= 0)
        {
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "dot-clip-per-min",
                BardKpiDirection.Lower,
                "seconds/min",
                "active time is 0; per-minute clipping is undefined"));
            return;
        }

        var minutes = input.ActiveMs / 60_000d;
        var causticPerMinute = (causticClipMs / 1000d) / minutes;
        var stormPerMinute = (stormClipMs / 1000d) / minutes;
        var totalClipMs = causticClipMs + stormClipMs;
        var totalPerMinute = (totalClipMs / 1000d) / minutes;

        draft.AddMetric(BardKpiMetric.Measured(
            "dot-clip-per-min",
            BardKpiDirection.Lower,
            totalPerMinute,
            "seconds/min",
            string.Create(
                CultureInfo.InvariantCulture,
                $"refreshes={refreshes} clipMs={totalClipMs} perMin={totalPerMinute:0.###}")));
        draft.AddAction("dot-clip-per-min", CausticKey, causticPerMinute, "seconds/min");
        draft.AddAction("dot-clip-per-min", StormKey, stormPerMinute, "seconds/min");
    }

    private static void ReportSnapshotNet(
        BardKpiCalculator.Draft draft, double causticNet, double stormNet, int refreshes)
    {
        var total = causticNet + stormNet;
        var detail = refreshes == 0
            ? "refreshes=0"
            : string.Create(CultureInfo.InvariantCulture, $"refreshes={refreshes} net={total:0.###}");
        draft.AddMetric(BardKpiMetric.Measured(
            "dot-snapshot-net", BardKpiDirection.Higher, total, "potency", detail));
        draft.AddAction("dot-snapshot-net", CausticKey, causticNet, "potency");
        draft.AddAction("dot-snapshot-net", StormKey, stormNet, "potency");
    }

    // tickPotency × (15·M_new − n·M_old − (15 − n)) / M_new；n 用 ceil 口径（TicksLeft）。
    // 倍率读不到（≤ 0 / 非有限）时这一跳记 0，不拿 NaN 去比较。
    private static double SnapshotTerm(
        long oldRemainingMs, float oldMultiplier, float newMultiplier, float tickPotency)
    {
        if (!float.IsFinite(newMultiplier) || newMultiplier <= 0f)
            return 0d;
        var ticks = BardDotValuation.TicksLeft(oldRemainingMs);
        var full = BardDotValuation.DotFullTicks;
        return tickPotency
               * ((full * (double)newMultiplier) - (ticks * (double)oldMultiplier) - (full - ticks))
               / newMultiplier;
    }
}

