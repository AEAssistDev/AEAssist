using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// R 读数的单份 parse 运行器：`DirectWorldReplay`（FightSchedule.Free）只读观察 → 三 buff 交叠窗 → 窗起点读数、
/// IJ 覆盖浪费、窗前放血满层（溢出损失）、oGCD 距溢出/距窗口比、窗内威力占比、团辅快照命中。不改世界与生产路径。
/// </summary>
internal static class RReadParseRunner
{
    /// <summary>溢出损失的回看窗（ms）：每个爆发窗起点之前这段时长内放血满层的时长计为溢出损失。</summary>
    public const long OverflowLeadMs = 30_000;

    // 开场窗 / 收尾窗的判定阈值（与 BardKpiBurstCalculator 同口径）。
    private const long OpeningLimitMs = 60_000;
    private const long RushedTailMs = 20_000;

    // 烈毒咬箭 / 狂风蚀箭共享的 IJ 动作 id。
    private const uint IronJawsId = 3560;

    /// <summary>快照倍率读不出的原因（写入每份 parse 的 unread）。</summary>
    public const string SnapshotMultiplierUnread =
        "DoT snapshot multiplier: StatusRuntime is internal to AEAssist4.Simulation and not visible to the Trainer "
        + "(InternalsVisibleTo covers only Fidelity and CombatRoutine.Tests); snapshot-hit uses the party-support flag at cast time instead.";

    /// <summary>重放一份 parse 并算出它的 R 读数。</summary>
    public static RReadParseLine Run(FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var gcd = ReferenceCadence.MedianGcd(parse.Actions);
        var recorder = new RReadRowRecorder();
        var result = DirectWorldReplay.Run(
            parse,
            FightSchedule.Free,
            gcdDurationMs: gcd,
            dotPhaseMs: 0,
            stepMs: 10,
            statusTimeline: true,
            observer: recorder);

        var samples = recorder.Samples;
        var windows = BurstWindows(result.StatusTimeline, parse.DurationMs);
        var potency = new List<(long AtMs, double Potency)>(result.DamageLog.Count);
        foreach (var damage in result.DamageLog)
            potency.Add((damage.AtMs, (double)damage.Potency));

        var unread = new List<string> { SnapshotMultiplierUnread };
        if (windows.Count == 0)
            unread.Add("no burst window: the three-buff overlap never formed in this replay");

        var windowLines = new List<RReadWindowLine>(windows.Count);
        var overflowLoss = 0L;
        foreach (var window in windows)
        {
            var line = BuildWindow(parse, window, samples, potency);
            windowLines.Add(line);
            if (line.UnreadReason is { } reason)
                unread.Add($"window@{window.StartMs}: {reason}");
            overflowLoss += RReadMath.AtCapMs(samples, Math.Max(0L, window.StartMs - OverflowLeadMs), window.StartMs);
        }

        var accepted = new HashSet<(long AtMs, uint ActionId)>();
        var acceptedCount = 0;
        foreach (var attempt in result.Attempts)
        {
            if (!attempt.Accepted)
                continue;
            acceptedCount++;
            accepted.Add((attempt.RecordedAtMs, attempt.ActionId));
        }

        var ijCasts = new List<RReadIjCastLine>();
        foreach (var sample in samples)
        {
            if (sample.ActionId != IronJawsId || !accepted.Contains((sample.RowT, sample.ActionId)))
                continue;
            ijCasts.Add(BuildIjCast(sample));
        }

        var ijWaste = 0L;
        var supportHits = 0;
        foreach (var cast in ijCasts)
        {
            ijWaste += cast.WasteMs;
            if (cast.SupportActive)
                supportHits++;
        }

        var totalPotency = 0d;
        foreach (var (_, value) in potency)
            totalPotency += value;
        var windowPotency = 0d;
        foreach (var window in windowLines)
            windowPotency += window.WindowPotency;

        var ratioMedian = OgcdOverflowToWindowMedian(samples, windows, out var ogcdSamples);

        return new RReadParseLine
        {
            Rank = parse.Rank,
            Player = parse.Player,
            ReportId = parse.ReportId,
            FightId = parse.FightId,
            DurationMs = parse.DurationMs,
            GcdMs = gcd,
            AcceptedActions = acceptedCount,
            RejectedActions = result.Attempts.Count - acceptedCount,
            WindowCount = windows.Count,
            Windows = windowLines,
            TotalPotency = totalPotency,
            WindowPotency = windowPotency,
            WindowPotencyShare = RReadMath.PotencyInWindowShare(windows, potency),
            IjCasts = ijCasts,
            IjWasteMs = ijWaste,
            SupportHitShare = RReadMath.SupportHitShare(ijCasts.Select(cast => cast.SupportActive).ToList()),
            OverflowLossMs = overflowLoss,
            BloodletterAtCapMs = RReadMath.AtCapMs(samples, 0L, parse.DurationMs),
            OgcdOverflowToWindowMedian = ratioMedian,
            OgcdSamples = ogcdSamples,
            Unread = unread,
        };
    }

    /// <summary>
    /// 三 buff（猛者 ∧ 战斗之声 ∧ 光明神）同时在场的极大段，按时间升序。只认 <see cref="TrainingWorld.PartyMemberObjectId"/>
    /// 上的状态事件（自身与队友 buff 的落点都是玩家自己的 object id）。
    /// </summary>
    internal static List<(long StartMs, long EndMs)> BurstWindows(
        IReadOnlyList<DiagnosticStatusEvent> timeline,
        long endMs)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var rage = StatusIntervals(timeline, BardStatusIds.RagingStrikes, endMs);
        var voice = StatusIntervals(timeline, BardStatusIds.BattleVoice, endMs);
        var finale = StatusIntervals(timeline, BardStatusIds.RadiantFinale, endMs);
        return RReadMath.Intersect(RReadMath.Intersect(rage, voice), finale);
    }

    // 某个状态在玩家身上的在场区间（按时间升序的 Applied/Removed 配对）。
    private static List<(long StartMs, long EndMs)> StatusIntervals(
        IReadOnlyList<DiagnosticStatusEvent> timeline,
        uint statusId,
        long endMs)
    {
        var events = new List<(long AtMs, DiagnosticStatusChange Change)>();
        foreach (var entry in timeline)
        {
            if (entry.StatusId == statusId && entry.TargetObjectId == TrainingWorld.PartyMemberObjectId)
                events.Add((entry.AtMs, entry.Change));
        }

        events.Sort(static (left, right) => left.AtMs.CompareTo(right.AtMs));
        return RReadMath.ActiveIntervals(events, endMs);
    }

    // 窗起点读数：窗内第一条已映射施法行提交前的世界状态（读数时刻与窗起点的差即 ReadDelayMs）。
    private static RReadWindowLine BuildWindow(
        FflogsReferenceSequence parse,
        (long StartMs, long EndMs) window,
        IReadOnlyList<RReadRowSample> samples,
        IReadOnlyList<(long AtMs, double Potency)> potency)
    {
        var line = new RReadWindowLine
        {
            StartMs = window.StartMs,
            EndMs = window.EndMs,
            Opening = window.StartMs <= OpeningLimitMs,
            Rushed = parse.DurationMs - window.StartMs <= RushedTailMs,
            WindowPotency = RReadMath.PotencyWithin(window.StartMs, window.EndMs, potency),
        };

        var sample = FirstSampleInside(samples, window);
        if (sample is null)
        {
            return line with { UnreadReason = "no replayed row inside the window; window-start readings unavailable" };
        }

        var missingGauge = sample.SoulVoice is null || sample.Repertoire is null;
        return line with
        {
            ReadAtMs = sample.WorldMs,
            ReadDelayMs = sample.WorldMs - window.StartMs,
            SoulVoice = sample.SoulVoice,
            Repertoire = sample.Repertoire,
            CodaCount = sample.CodaCount,
            Codas = sample.Codas,
            Song = sample.Song,
            BloodletterCharges = sample.Charges,
            BloodletterMaxCharges = sample.MaxCharges,
            CausticRemainingMs = sample.CausticRemainingMs,
            StormbiteRemainingMs = sample.StormbiteRemainingMs,
            UnreadReason = missingGauge ? "bard gauge unreadable at the window-start sample" : null,
        };
    }

    private static RReadRowSample? FirstSampleInside(IReadOnlyList<RReadRowSample> samples, (long StartMs, long EndMs) window)
    {
        foreach (var sample in samples)
        {
            if (sample.WorldMs >= window.StartMs && sample.WorldMs < window.EndMs)
                return sample;
        }

        return null;
    }

    // 一次被接受的 IJ：两条 DoT 施放前剩余各自被重写到满时长时丢掉的部分之和；快照团辅标记取施放时的支援窗。
    private static RReadIjCastLine BuildIjCast(RReadRowSample sample) => new()
    {
        CastAtMs = sample.WorldMs,
        CausticRemainingMs = sample.CausticRemainingMs,
        StormbiteRemainingMs = sample.StormbiteRemainingMs,
        WasteMs = RReadMath.OverwrittenMs(sample.CausticRemainingMs) + RReadMath.OverwrittenMs(sample.StormbiteRemainingMs),
        SupportActive = sample.SupportActive,
    };

    // oGCD 行的 距溢出 ÷ 距窗口 比值中位数（距窗口 = 到下一个爆发窗起点，窗内为 0；之后无窗 = long.MaxValue）。
    private static double? OgcdOverflowToWindowMedian(
        IReadOnlyList<RReadRowSample> samples,
        IReadOnlyList<(long StartMs, long EndMs)> windows,
        out int count)
    {
        var ratios = new List<double>();
        foreach (var sample in samples)
        {
            if (sample.IsGcd)
                continue;
            var toOverflow = RReadMath.MsUntilOverflow(sample.Charges, sample.MaxCharges, sample.NextChargeMs, sample.PerChargeMs);
            var toWindow = RReadMath.MsUntilWindowStart(sample.WorldMs, windows);
            ratios.Add(LearnedOverflowFeature.OverflowToWindowRatio(toOverflow, toWindow));
        }

        count = ratios.Count;
        if (ratios.Count == 0)
            return null;
        ratios.Sort();
        return RReadStats.Quantile(ratios, 0.5);
    }
}

