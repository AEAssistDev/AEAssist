using System.Globalization;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 原则 4（机制细节）与原则 5（外部控制）：鹰眼 proc 的覆盖 / 过期、AoE 选择、三量谱资源浪费、
/// 免疫窗里的爆发毫秒、控制违规。另产出 <c>control-blocked-gcds</c> 的未测行——它要同一状态下的
/// 反事实选择，采样集里没有第二条决策通道。
/// </summary>
internal static class BardKpiDetailCalculator
{
    // 绝峰箭要 80 点灵魂之声才算满档；完美音调要 2 层诗心。
    private const int ApexFullSoulVoice = 80;
    private const int PitchPerfectFullRepertoire = 2;

    // 纷乱箭的 proc 持续 10 秒（xivanalysis `BARRAGE` duration 10000）：下一格 GCD 必须是三种
    // 吃 proc 的武器技能之一；10 秒内没有下一格且战斗在这 10 秒内结束 = 没有机会，不判浪费。
    private const long BarrageProcWindowMs = 10_000;

    private static readonly BardAction[] BarrageFollowUpActions =
    [
        BardAction.RefulgentArrow,
        BardAction.Shadowbite,
        BardAction.BlastArrow,
    ];

    internal static void Calculate(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        ReportRefulgentProc(input, draft);
        ReportAoeChoice(input, draft);
        ReportResourceWaste(input, draft);
        ReportResultLedgers(input, draft);
    }

    // overwrote = 这一发**会给自己挂鹰眼**（带 35% / 20% proc 的武器技能），而提交前鹰眼已经挂着
    // ——新 proc 顶掉旧 proc，旧的那一发辉煌箭就没了。dropped = 鹰眼由真变假且这段里没有辉煌箭。
    //
    // **"手里有 proc 却打了别的 GCD"不算浪费**：鹰眼持续 30 秒、不会被别的武器技能吃掉，
    // 拿它当浪费会把"绝峰箭 / 返场余音 / 伶牙俐齿落在 proc 窗口里"整片记成欠账
    //（实测 lindwurm 的 15 里 13 条是这一类，真正的顶掉是 2 条）。
    private static void ReportRefulgentProc(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var trace = input.Trace;
        var overwrote = 0;
        foreach (var entry in trace)
        {
            if (!entry.IsGcd)
                continue;
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            if (action == BardAction.RefulgentArrow)
                continue;
            if (!GrantsHawksEye((int)entry.ActionId))
                continue;

            // **读提交之前那一帧**：这一发自己刚给出的 proc 会出现在"提交之后"的帧里，
            // 拿它判"顶掉"会把每一次 proc 的产生都记成一次浪费。提交时刻常常正好落在一个采样帧上
            //（采样器 100 ms 一拍、动作也落在整拍），那一帧已经是事后状态，所以要看它前一帧。
            var index = BardKpiCalculator.FrameIndexAt(frames, entry.AtMs);
            var before = index > 0 && frames[index].AtMs == entry.AtMs ? index - 1 : index;
            if (before >= 0 && frames[before].HasHawksEye)
                overwrote++;
        }

        var dropped = 0;
        for (var index = 1; index < frames.Count; index++)
        {
            if (!frames[index - 1].HasHawksEye || frames[index].HasHawksEye)
                continue;
            var fromMs = frames[index - 1].AtMs;
            var toMs = frames[index].AtMs;
            if (!ContainsRefulgent(trace, fromMs, toMs))
                dropped++;
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "refulgent-proc-waste",
            BardKpiDirection.Lower,
            overwrote + dropped,
            "count",
            string.Create(CultureInfo.InvariantCulture, $"overwrote={overwrote} dropped={dropped}")));
    }

    // 这一发会不会给自己挂鹰眼：事实表里带 `ProcPermille > 0` 的鹰眼状态才算。
    private static bool GrantsHawksEye(int actionId)
    {
        var spec = BardActionTable.Find(actionId);
        if (spec is null)
            return false;

        foreach (var status in spec.AppliedStatuses)
        {
            if (status.StatusId == BardStatusIds.HawksEye && status.ProcPermille > 0)
                return true;
        }

        return false;
    }

    // 区间 [fromMs, toMs] 里有没有辉煌箭提交。必须含 fromMs：消耗 proc 的那一发与
    // "鹰眼仍为真"的最后一帧同一时刻（trace 在帧采好之前落账），状态要到下一帧才翻假。
    private static bool ContainsRefulgent(IReadOnlyList<EpisodeTrace> trace, long fromMs, long toMs)
    {
        foreach (var entry in trace)
        {
            if (entry.AtMs < fromMs || entry.AtMs > toMs)
                continue;
            if (BardActions.TryFindByCanonicalId(entry.ActionId, out var action)
                && action == BardAction.RefulgentArrow)
                return true;
        }

        return false;
    }

    // 目标数 ≥ 2 且百首龙牙箭就绪时仍打单体填充 / 辉煌箭 = 违规。
    private static void ReportAoeChoice(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var samples = input.Samples;
        var eligible = 0;
        var violations = 0;
        foreach (var entry in input.Trace)
        {
            if (!entry.IsGcd)
                continue;
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            if (action is not (BardAction.BurstShot or BardAction.RefulgentArrow))
                continue;

            var frameIndex = BardKpiCalculator.FrameIndexAt(frames, entry.AtMs);
            if (frames[frameIndex].HostileCount < 2)
                continue;
            eligible++;
            if (samples.ActionSample(frameIndex, BardAction.Ladonsbite).Ready)
                violations++;
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "aoe-choice",
            BardKpiDirection.Lower,
            violations,
            "count",
            string.Create(CultureInfo.InvariantCulture, $"eligible={eligible} violations={violations}")));
    }

    // 三项分报：绝峰箭时灵魂之声 < 80、完美音调时诗心 < 2（按 0/1/2/3 层分桶）、
    // 纷乱箭之后的下一格 GCD 不是辉煌箭 / 影噬箭 / 爆破箭（或 3 秒内没有 GCD）。
    private static void ReportResourceWaste(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var trace = input.Trace;
        var apexLowSoulVoice = 0;
        var pitchPerfectLowRepertoire = 0;
        var barrageBadFollowUp = 0;
        var buckets = new int[4];

        for (var traceIndex = 0; traceIndex < trace.Count; traceIndex++)
        {
            var entry = trace[traceIndex];
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            switch (action)
            {
                case BardAction.ApexArrow:
                {
                    var frame = frames[BardKpiCalculator.FrameIndexAt(frames, entry.AtMs)];
                    if (frame.SoulVoice < ApexFullSoulVoice)
                        apexLowSoulVoice++;
                    break;
                }

                case BardAction.PitchPerfect:
                {
                    var frame = frames[BardKpiCalculator.FrameIndexAt(frames, entry.AtMs)];
                    var repertoire = frame.Repertoire;
                    buckets[Math.Clamp(repertoire, 0, 3)]++;
                    if (repertoire < PitchPerfectFullRepertoire)
                        pitchPerfectLowRepertoire++;
                    break;
                }

                case BardAction.Barrage:
                    if (!HasGoodBarrageFollowUp(trace, traceIndex, input.DurationMs))
                        barrageBadFollowUp++;
                    break;
            }
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "resource-waste",
            BardKpiDirection.Report,
            apexLowSoulVoice + pitchPerfectLowRepertoire + barrageBadFollowUp,
            "count",
            string.Create(
                CultureInfo.InvariantCulture,
                $"apexLowSoulVoice={apexLowSoulVoice} pitchPerfectLowRepertoire={pitchPerfectLowRepertoire} "
                + $"barrageBadFollowUp={barrageBadFollowUp} buckets={buckets[0]}/{buckets[1]}/{buckets[2]}/{buckets[3]}")));
        draft.AddAction("resource-waste", BardActions.Of(BardAction.ApexArrow).Key.Value, apexLowSoulVoice, "count");
        draft.AddAction(
            "resource-waste", BardActions.Of(BardAction.PitchPerfect).Key.Value, pitchPerfectLowRepertoire, "count");
        draft.AddAction("resource-waste", BardActions.Of(BardAction.Barrage).Key.Value, barrageBadFollowUp, "count");
    }

    // 纷乱箭之后的第一个 GCD 必须在 proc 的 10 秒窗内、且是三种吃 proc 的武器技能之一。
    // 窗内没有 GCD 时：战斗在窗结束前收场 = 没有机会（不算浪费），否则算一次浪费。
    private static bool HasGoodBarrageFollowUp(IReadOnlyList<EpisodeTrace> trace, int barrageIndex, long durationMs)
    {
        var barrageAtMs = trace[barrageIndex].AtMs;
        for (var index = barrageIndex + 1; index < trace.Count; index++)
        {
            if (!trace[index].IsGcd)
                continue;
            if (trace[index].AtMs - barrageAtMs > BarrageProcWindowMs)
                break;
            if (!BardActions.TryFindByCanonicalId(trace[index].ActionId, out var next))
                return false;
            for (var allowed = 0; allowed < BarrageFollowUpActions.Length; allowed++)
            {
                if (BarrageFollowUpActions[allowed] == next)
                    return true;
            }

            return false;
        }

        return durationMs - barrageAtMs < BarrageProcWindowMs;
    }

    // 这两条直接取 episode 结果的世界记账，不重算。
    private static void ReportResultLedgers(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        draft.AddMetric(BardKpiMetric.Measured(
            "wasted-burst-ms", BardKpiDirection.Lower, input.WastedBurstMs, "ms", "episode ledger"));
        draft.AddMetric(BardKpiMetric.Measured(
            "control-violations", BardKpiDirection.Lower, input.ControlViolations, "count", "episode ledger"));
        draft.AddMetric(BardKpiMetric.Untested(
            "control-blocked-gcds",
            BardKpiDirection.Lower,
            "count",
            BardKpiCalculator.ControlBlockedGcdsReason));
    }
}

