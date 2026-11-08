using System.Globalization;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 原则 1（爆发与对齐）：三 buff 交叠窗、窗内 GCD / 逐动作期望，以及两条"高威力 GCD 落在
/// 队友支援窗 / 自己增伤窗"的威力加权占比。窗口定义与豁免照
/// <c>docs/contracts/brd-kpi-v1.md</c>：<c>ragingRemainingMs &gt; 0 ∧ battleVoiceRemainingMs &gt; 0
/// ∧ radiantFinaleRemainingMs &gt; 0</c> 的极大连续帧段；期望 GCD 恒 7（8 GCD 的军神变体未测）。
/// </summary>
internal static class BardKpiBurstCalculator
{
    private const string WindowKind = "burst-overlap";

    // 开场窗：窗起点 ≤ 60 秒，绝峰箭 / 爆破箭的期望各减 1（初窗没有量谱可花）。
    private const long OpeningLimitMs = 60_000;

    // 收尾窗：距本场结束 ≤ 20 秒，五件 oGCD 的期望各减 1。
    private const long RushedTailMs = 20_000;

    // 原则 1 的"高威力"门槛：基础威力 ≥ 600（爆破箭 / 共鸣箭 / 返场余音）。
    private const float HighPotencyThreshold = 600f;

    // "有威力"的门槛（buff-covered-*）：基础威力 ≥ 200；低于它的技能（风雅 / 歌 / 减伤）不计。
    private const float PowerfulPotencyThreshold = 200f;

    private static readonly string[] RushedReducedKeys =
    [
        "barrage",
        "iron-jaws",
        "empyreal-arrow",
        "sidewinder",
        "resonant-arrow",
        "radiant-encore",
    ];

    internal static void Calculate(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var windows = CollectWindows(input);
        for (var index = 0; index < windows.Count; index++)
            draft.AddWindow(windows[index]);

        ReportOverlap(input, windows, draft);
        ReportAlignment(input, draft);

        // 军神之 Muse 是 10 秒状态（id 1932），不在 BardState / 量谱字段里；用歌段代替会把 34 秒
        // 军神段当成 10 秒窗。v1 明写未测。
        draft.AddMetric(BardKpiMetric.Untested(
            "muse-gcds", BardKpiDirection.Higher, "count", BardKpiCalculator.MuseGcdsReason));
        draft.AddUntestedReason(BardKpiCalculator.MuseGcdVariantReason);

        // 有威力的 GCD / oGCD 落在任一增益（自身三件爆发 buff 或队伍支援窗）内的次数。
        ReportBuffCovered(input, draft);
    }

    // buff-covered-gcds / buff-covered-ogcds：基础威力 ≥ 200 的技能，施放那一帧处于自身任一爆发 buff 内的次数。
    // "自身 buff"= 猛者 / 战斗之声 / 光明神任一在身。不计队伍支援窗：世界的窗口是合成相位，日志是真团辅，
    // 两侧不同源（见 negative-results.md §18），所以基线只用自身 buff，参考侧同口径可判。
    // 取施放时刻所在帧的事实（采样帧按 AtMs 二分查找）。
    private static void ReportBuffCovered(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        var gcd = new BuffCoverTally();
        var ogcd = new BuffCoverTally();
        foreach (var entry in input.Trace)
        {
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            if (BardActions.Of(action).BasePotency < PowerfulPotencyThreshold)
                continue;

            var frame = frames[BardKpiCalculator.FrameIndexAt(frames, entry.AtMs)];
            var own = frame.RagingRemainingMs > 0
                      || frame.BattleVoiceRemainingMs > 0
                      || frame.RadiantFinaleRemainingMs > 0;
            if (entry.IsGcd)
                gcd.Add(own);
            else
                ogcd.Add(own);
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "buff-covered-gcds",
            BardKpiDirection.Higher,
            gcd.Covered,
            "count",
            string.Create(CultureInfo.InvariantCulture, $"covered={gcd.Covered}/{gcd.Total} basis=own-buff")));
        draft.AddMetric(BardKpiMetric.Measured(
            "buff-covered-ogcds",
            BardKpiDirection.Higher,
            ogcd.Covered,
            "count",
            string.Create(CultureInfo.InvariantCulture, $"covered={ogcd.Covered}/{ogcd.Total} basis=own-buff")));
    }

    // 覆盖计数的累加器：总数与被自身 buff 覆盖的数。
    private struct BuffCoverTally
    {
        public int Total;
        public int Covered;

        public void Add(bool own)
        {
            Total++;
            if (own)
                Covered++;
        }
    }

    // 三 buff 同时有剩余的极大连续帧段；窗口行按时间顺序产出。
    private static List<BardKpiWindow> CollectWindows(BardKpiInput input)
    {
        var frames = input.Samples.Frames;
        var windows = new List<BardKpiWindow>(4);
        var index = 0;
        while (index < frames.Count)
        {
            if (!HasAllBuffs(frames[index]))
            {
                index++;
                continue;
            }

            var first = index;
            while (index + 1 < frames.Count && HasAllBuffs(frames[index + 1]))
                index++;

            windows.Add(BuildWindow(input, first, index));
            index++;
        }

        return windows;
    }

    private static bool HasAllBuffs(in BardKpiFrame frame) =>
        frame.RagingRemainingMs > 0 && frame.BattleVoiceRemainingMs > 0 && frame.RadiantFinaleRemainingMs > 0;

    private static BardKpiWindow BuildWindow(BardKpiInput input, int firstFrame, int lastFrame)
    {
        var frames = input.Samples.Frames;
        var startMs = frames[firstFrame].AtMs;
        // 窗终点 = 末帧 atMs + 末帧的 dt（最后一帧 dt = 0）。
        var endMs = frames[lastFrame].AtMs + BardKpiCalculator.Dt(frames, lastFrame);
        var opening = startMs <= OpeningLimitMs;
        var rushed = input.DurationMs - startMs <= RushedTailMs;

        var actions = EmptyActions();
        var gcds = 0;
        foreach (var entry in input.Trace)
        {
            if (entry.AtMs < startMs || entry.AtMs >= endMs)
                continue;
            if (entry.IsGcd)
                gcds++;
            if (BardActions.TryFindByCanonicalId(entry.ActionId, out var action) && TryTrackedKey(action, out var key))
                actions[key]++;
        }

        var expected = ExpectedActions(opening, rushed);
        var shortfall = 0;
        foreach (var pair in expected)
            shortfall += Math.Max(0, pair.Value - actions[pair.Key]);

        return new BardKpiWindow(
            WindowKind,
            startMs,
            endMs,
            opening,
            rushed,
            gcds,
            BardKpiCalculator.ExpectedGcdsPerBurstWindow,
            shortfall,
            actions,
            expected);
    }

    // 9 个被跟踪动作的窗内计数，先全部铺 0：报告里"没打"与"没有这一行"必须是两件事。
    // 顺序固定，报告 / JSON 的窗口行才能逐位复现。
    private static Dictionary<string, int> EmptyActions() => new(9, StringComparer.Ordinal)
    {
        ["blast-arrow"] = 0,
        ["iron-jaws"] = 0,
        ["apex-arrow"] = 0,
        ["resonant-arrow"] = 0,
        ["radiant-encore"] = 0,
        ["empyreal-arrow"] = 0,
        ["sidewinder"] = 0,
        ["barrage"] = 0,
        ["heartbreak-shot+rain-of-death"] = 0,
    };

    // 契约的窗内期望 + 两条豁免（开场 / 收尾），逐项下限 0。
    // 期望表按 evaluation.md 的 9 项：纷乱箭 / 伶牙俐齿 / 绝峰箭 / 爆破箭 / 返场余音 / 共鸣箭 /
    // 九天连箭 / 侧风诱导箭 / 碎心箭+死亡箭雨 3。辉煌箭不在窗内逐动作期望里（它由资源浪费那侧看）。
    private static Dictionary<string, int> ExpectedActions(bool opening, bool rushed)
    {
        var expected = new Dictionary<string, int>(9, StringComparer.Ordinal)
        {
            ["blast-arrow"] = 1,
            ["iron-jaws"] = 1,
            ["apex-arrow"] = 1,
            ["resonant-arrow"] = 1,
            ["radiant-encore"] = 1,
            ["empyreal-arrow"] = 1,
            ["sidewinder"] = 1,
            ["barrage"] = 1,
            ["heartbreak-shot+rain-of-death"] = 3,
        };

        if (opening)
        {
            Reduce(expected, "apex-arrow");
            Reduce(expected, "blast-arrow");
        }

        if (rushed)
        {
            for (var index = 0; index < RushedReducedKeys.Length; index++)
                Reduce(expected, RushedReducedKeys[index]);
        }

        return expected;
    }

    private static void Reduce(Dictionary<string, int> expected, string key) =>
        expected[key] = Math.Max(0, expected[key] - 1);

    private static void ReportOverlap(BardKpiInput input, List<BardKpiWindow> windows, BardKpiCalculator.Draft draft)
    {
        if (windows.Count == 0)
        {
            const string reason = "no burst overlap window in this fight";
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "burst-overlap-gcds", BardKpiDirection.Higher, "count", reason));
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "burst-window-actions", BardKpiDirection.Lower, "count", reason));
            return;
        }

        var gcds = 0;
        var gcdShortfall = 0;
        var actionShortfall = 0;
        for (var index = 0; index < windows.Count; index++)
        {
            gcds += windows[index].Gcds;
            gcdShortfall += Math.Max(0, windows[index].ExpectedGcds - windows[index].Gcds);
            actionShortfall += windows[index].Shortfall;
        }

        var mean = gcds / (double)windows.Count;
        draft.AddMetric(BardKpiMetric.Measured(
            "burst-overlap-gcds",
            BardKpiDirection.Higher,
            mean,
            "count",
            string.Create(
                CultureInfo.InvariantCulture,
                $"windows={windows.Count} gcds={gcds}/{windows.Count * BardKpiCalculator.ExpectedGcdsPerBurstWindow} shortfall={gcdShortfall}")));
        draft.AddMetric(BardKpiMetric.Measured(
            "burst-window-actions",
            BardKpiDirection.Lower,
            actionShortfall,
            "count",
            string.Create(
                CultureInfo.InvariantCulture,
                $"windows={windows.Count} shortfallActions={actionShortfall}")));
    }

    // party-align-share / own-buff-align-share：只数基础威力 ≥ 600 的 GCD，按威力加权。
    private static void ReportAlignment(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var frames = input.Samples.Frames;
        double partyWeight = 0;
        double partyCovered = 0;
        double ownWeight = 0;
        double ownCovered = 0;
        var casts = 0;
        foreach (var entry in input.Trace)
        {
            if (!entry.IsGcd)
                continue;
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
                continue;
            var potency = BardActions.Of(action).BasePotency;
            if (potency < HighPotencyThreshold)
                continue;

            casts++;
            var frame = frames[BardKpiCalculator.FrameIndexAt(frames, entry.AtMs)];
            partyWeight += potency;
            ownWeight += potency;
            if (frame.PartyBuffActive)
                partyCovered += potency;
            if (frame.RagingRemainingMs > 0)
                ownCovered += potency;
        }

        if (partyWeight <= 0)
        {
            const string reason = "no >= 600 potency GCD casts in this fight";
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "party-align-share", BardKpiDirection.Higher, "ratio", reason));
            draft.AddMetric(BardKpiMetric.NotApplicable(
                "own-buff-align-share", BardKpiDirection.Higher, "ratio", reason));
            return;
        }

        draft.AddMetric(BardKpiMetric.Measured(
            "party-align-share",
            BardKpiDirection.Higher,
            partyCovered / partyWeight,
            "ratio",
            string.Create(
                CultureInfo.InvariantCulture,
                $"casts={casts} covered={partyCovered:0.###} total={partyWeight:0.###}")));
        draft.AddMetric(BardKpiMetric.Measured(
            "own-buff-align-share",
            BardKpiDirection.Higher,
            ownCovered / ownWeight,
            "ratio",
            string.Create(
                CultureInfo.InvariantCulture,
                $"casts={casts} covered={ownCovered:0.###} total={ownWeight:0.###}")));
    }

    // 动作 → 窗内计数键；不在 9 项里的 GCD / oGCD 不计数。
    private static bool TryTrackedKey(BardAction action, out string key)
    {
        switch (action)
        {
            case BardAction.BlastArrow: key = "blast-arrow"; return true;
            case BardAction.IronJaws: key = "iron-jaws"; return true;
            case BardAction.ApexArrow: key = "apex-arrow"; return true;
            case BardAction.ResonantArrow: key = "resonant-arrow"; return true;
            case BardAction.RadiantEncore: key = "radiant-encore"; return true;
            case BardAction.EmpyrealArrow: key = "empyreal-arrow"; return true;
            case BardAction.Sidewinder: key = "sidewinder"; return true;
            case BardAction.Barrage: key = "barrage"; return true;
            case BardAction.HeartbreakShot:
            case BardAction.RainOfDeath:
                key = "heartbreak-shot+rain-of-death";
                return true;
            default:
                key = string.Empty;
                return false;
        }
    }
}

