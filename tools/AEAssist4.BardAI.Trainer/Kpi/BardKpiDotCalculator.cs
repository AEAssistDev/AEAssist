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
        ReportSnapshotNet(draft, causticNet, stormNet, refreshes, input.ActiveMs);
        ReportDotCasts(input, draft);
    }

    // dot-casts：三个 DoT 动作（烈毒咬箭 / 狂风蚀箭 / 伶牙俐齿）的施放次数，报告方向。
    // 伶牙俐齿是刷新动作，次数多不一定坏；这里只给读数，判据另议。
    // detail 拆出"落在自身爆发 buff 内"的次数（猛者 / 战斗之声 / 光明神），与 buff-covered-* 同口径（不计队伍窗）。
    private static void ReportDotCasts(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var perAction = new Dictionary<BardAction, int>();
        var inBuff = 0;
        var total = 0;
        foreach (var entry in input.Trace)
        {
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action) || !IsDotAction(action))
                continue;

            total++;
            perAction[action] = perAction.TryGetValue(action, out var count) ? count + 1 : 1;
            var frame = frames[BardKpiCalculator.FrameIndexAt(frames, entry.AtMs)];
            if (frame.RagingRemainingMs > 0 || frame.BattleVoiceRemainingMs > 0
                || frame.RadiantFinaleRemainingMs > 0)
            {
                inBuff++;
            }
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "dot-casts",
            BardKpiDirection.Report,
            total,
            "count",
            string.Create(CultureInfo.InvariantCulture, $"casts={total} inBuff={inBuff}")));
        foreach (var action in DotActions)
        {
            var count = perAction.TryGetValue(action, out var value) ? value : 0;
            draft.AddAction("dot-casts", BardActions.Of(action).Key.Value, count, "count");
        }
    }

    private static readonly BardAction[] DotActions =
    [
        BardAction.CausticBite,
        BardAction.Stormbite,
        BardAction.IronJaws,
    ];

    private static bool IsDotAction(BardAction action) => Array.IndexOf(DotActions, action) >= 0;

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
        BardKpiCalculator.Draft draft, double causticNet, double stormNet, int refreshes, long activeMs)
    {
        if (activeMs <= 0)
        {
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "dot-snapshot-net",
                BardKpiDirection.Higher,
                "potency/min",
                "active time is 0; per-minute snapshot net is undefined"));
            return;
        }

        // **按有效分钟归一**（2026-11-09 第 44 轮，`brd-kpi-v2`）：净值是"每次刷新换进多少威力"，
        // 顺手也随刷新次数（= 战长）增长。旧口径直接把净值相加，于是 380 秒的 parse 与 420 秒的
        // parse 值域差出 30 %，门却拿我们的单场读数比这堆混合时长的均值——lindwurm 582 vs 653
        // 那条"回归"里有一半是这个分母造成的假差距。按分钟归一后所有场次同一把尺，
        // 与相邻的 `dot-clip-per-min` 也同量纲。
        var minutes = activeMs / 60_000d;
        var causticPerMinute = causticNet / minutes;
        var stormPerMinute = stormNet / minutes;
        var totalPerMinute = causticPerMinute + stormPerMinute;
        var detail = refreshes == 0
            ? "refreshes=0"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"refreshes={refreshes} net={causticNet + stormNet:0.###} perMin={totalPerMinute:0.###}");
        draft.AddMetric(BardKpiMetric.Measured(
            "dot-snapshot-net", BardKpiDirection.Higher, totalPerMinute, "potency/min", detail));
        draft.AddAction("dot-snapshot-net", CausticKey, causticPerMinute, "potency/min");
        draft.AddAction("dot-snapshot-net", StormKey, stormPerMinute, "potency/min");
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

