using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>一个 GCD 周期的提前量样本（毫秒，全部相对该场起点）。</summary>
public sealed record LeadTimeSample(
    long SubmitMs,
    long GcdReadyMs,
    long DecisionReadyMs,
    long FinalDecisionMs,
    long LeadMs,
    long FinalLeadMs,
    bool SpeedChangedDuringCycle);

/// <summary>nearest-rank 分位数；空集 N=0、其余为 0。</summary>
public sealed record LeadTimeStats(
    int N,
    double P50,
    double P90,
    double P99,
    long Min,
    long Max);

/// <summary>B4 提交提前量报告：一个场景/整族 + 定义 + 排除计数。</summary>
public sealed record LeadTimeReport(
    string Scope,
    string Definition,
    bool Truncated,
    LeadTimeStats Stats,
    LeadTimeStats FinalLeadStats,
    IReadOnlyList<LeadTimeSample> Samples,
    IReadOnlyDictionary<string, int> Exclusions,
    int SpeedChangedSamples);

/// <summary>多个场景的报告合并（`--suite` 汇总）。</summary>
public static class LeadTimeReportMerge
{
    public static LeadTimeReport Merge(
        string scope,
        string definition,
        IReadOnlyList<LeadTimeReport> reports)
    {
        var samples = reports.SelectMany(report => report.Samples).ToArray();
        var exclusions = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var speedChanged = 0;
        var truncated = false;
        foreach (var report in reports)
        {
            speedChanged += report.SpeedChangedSamples;
            truncated |= report.Truncated;
            foreach (var pair in report.Exclusions)
                exclusions[pair.Key] = exclusions.GetValueOrDefault(pair.Key) + pair.Value;
        }

        return new LeadTimeReport(
            scope,
            definition,
            truncated,
            LeadTimeAnalyzer.Stats(samples.Select(sample => sample.LeadMs)),
            LeadTimeAnalyzer.Stats(samples.Select(sample => sample.FinalLeadMs)),
            samples,
            exclusions,
            speedChanged);
    }
}

/// <summary>读取单场 `EpisodeResult` 的输入；纯函数，不碰文件/世界。</summary>
public static class LeadTimeAnalyzer
{
    /// <summary>报告里的定义原文（代码不能写中文字面量，中文定义见 `readings.md`）。</summary>
    public const string Definition =
        "A GCD cycle is the interval between two successful GCD submissions. gcdReadyMs = the last "
        + "frame's ExecutionWindow.AtMs + GcdRemainingMs in the cycle (last value if it changed). "
        + "decisionReadyMs = the first frame of the final contiguous run whose GcdCandidate equals the "
        + "submitted action; finalDecisionMs = the last frame before submission; "
        + "leadMs = gcdReadyMs - decisionReadyMs; finalLeadMs = gcdReadyMs - finalDecisionMs. "
        + "Excluded: first cycle, gaps >5000 ms, resurrection, missing decisions/window, final mismatch, "
        + "unresolved action. All exclusions are counted and printed.";

    private const long GapThresholdMs = 5_000;

    public static LeadTimeReport Analyze(
        string scope,
        IReadOnlyList<DecisionTrace> decisions,
        IReadOnlyList<EpisodeTrace> trace,
        long resurrectedAtMs = 0,
        bool decisionsTruncated = false)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentNullException.ThrowIfNull(trace);

        var exclusions = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var samples = new List<LeadTimeSample>();
        var gcds = trace
            .Where(entry => entry.IsGcd && entry.ActionId != 0)
            .OrderBy(entry => entry.AtMs)
            .ToArray();
        if (gcds.Length <= 1)
        {
            if (gcds.Length == 1)
                Count(exclusions, "first-cycle");
            return new LeadTimeReport(scope, Definition, decisionsTruncated, Stats([]), Stats([]), samples, exclusions, 0);
        }

        Count(exclusions, "first-cycle");
        var orderedDecisions = decisions.OrderBy(entry => entry.AtMs).ToArray();
        var speedChanged = 0;
        for (var index = 1; index < gcds.Length; index++)
        {
            var previous = gcds[index - 1];
            var submitted = gcds[index];
            if (submitted.AtMs - previous.AtMs > GapThresholdMs)
            {
                Count(exclusions, "gap");
                continue;
            }

            if (resurrectedAtMs > 0
                && previous.AtMs < resurrectedAtMs
                && submitted.AtMs >= resurrectedAtMs)
            {
                Count(exclusions, "resurrection");
                continue;
            }

            var frames = orderedDecisions
                .Where(entry => entry.AtMs > previous.AtMs && entry.AtMs < submitted.AtMs)
                .ToArray();
            if (frames.Length == 0)
            {
                Count(exclusions, "missing-decisions");
                continue;
            }

            var ready = frames
                .Where(entry => entry.GcdRemainingMs > 0)
                .Select(entry => entry.AtMs + entry.GcdRemainingMs)
                .ToArray();
            if (ready.Length == 0)
            {
                ready = frames
                    .Where(entry => entry.GcdRemainingMs >= 0)
                    .Select(entry => entry.AtMs + entry.GcdRemainingMs)
                    .ToArray();
            }
            if (ready.Length == 0)
            {
                Count(exclusions, "missing-window");
                continue;
            }

            if (!BardActions.TryFindByCanonicalId(submitted.ActionId, out var action))
            {
                Count(exclusions, "unresolved-action");
                continue;
            }

            var final = frames[^1];
            if (final.GcdCandidate != action)
            {
                Count(exclusions, "final-mismatch");
                continue;
            }

            var start = frames.Length - 1;
            while (start > 0 && frames[start - 1].GcdCandidate == action)
                start--;

            var gcdReady = ready[^1];
            var decisionReady = frames[start].AtMs;
            var finalDecision = final.AtMs;
            var changed = ready.Max() - ready.Min() > 50;
            if (changed)
                speedChanged++;
            samples.Add(new LeadTimeSample(
                submitted.AtMs,
                gcdReady,
                decisionReady,
                finalDecision,
                gcdReady - decisionReady,
                gcdReady - finalDecision,
                changed));
        }

        return new LeadTimeReport(
            scope,
            Definition,
            decisionsTruncated,
            Stats(samples.Select(sample => sample.LeadMs)),
            Stats(samples.Select(sample => sample.FinalLeadMs)),
            samples,
            exclusions,
            speedChanged);
    }

    /// <summary>nearest-rank：p50/p90/p99 取排序后 `ceil(p/100*n)-1`。</summary>
    public static LeadTimeStats Stats(IEnumerable<long> values)
    {
        var ordered = values.OrderBy(value => value).ToArray();
        if (ordered.Length == 0)
            return new LeadTimeStats(0, 0, 0, 0, 0, 0);
        return new LeadTimeStats(
            ordered.Length,
            Percentile(ordered, 50),
            Percentile(ordered, 90),
            Percentile(ordered, 99),
            ordered[0],
            ordered[^1]);
    }

    private static double Percentile(long[] ordered, int percent)
    {
        var rank = (int)Math.Ceiling(percent / 100d * ordered.Length);
        return ordered[Math.Clamp(rank - 1, 0, ordered.Length - 1)];
    }

    private static void Count(SortedDictionary<string, int> exclusions, string key) =>
        exclusions[key] = exclusions.GetValueOrDefault(key) + 1;
}

