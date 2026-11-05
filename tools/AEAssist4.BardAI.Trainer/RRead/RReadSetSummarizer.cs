namespace AEAssist4.BardAI.Trainer;

/// <summary>R 读数的集合汇总：把逐 parse 行折成各项分布（窗起点项按窗汇总，其余按 parse 汇总）。</summary>
public static class RReadSetSummarizer
{
    /// <summary>对一个集合的逐行结果求汇总。</summary>
    public static List<RReadMetricSummary> Summarize(IReadOnlyList<RReadParseLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var windows = lines.SelectMany(line => line.Windows).ToList();
        return
        [
            RReadStats.Summarize("window-count", "count", lines.Select(line => (double?)line.WindowCount).ToList()),
            RReadStats.Summarize("window-start-soul-voice", "SV", windows.Select(window => (double?)window.SoulVoice).ToList()),
            RReadStats.Summarize("window-start-repertoire", "stacks", windows.Select(window => (double?)window.Repertoire).ToList()),
            RReadStats.Summarize("window-start-coda-count", "count", windows.Select(window => (double?)window.CodaCount).ToList()),
            RReadStats.Summarize("window-start-bloodletter-charges", "charges", windows.Select(window => (double?)window.BloodletterCharges).ToList()),
            RReadStats.Summarize("window-start-caustic-remaining", "ms", windows.Select(window => (double?)window.CausticRemainingMs).ToList()),
            RReadStats.Summarize("window-start-stormbite-remaining", "ms", windows.Select(window => (double?)window.StormbiteRemainingMs).ToList()),
            RReadStats.Summarize("window-start-read-delay", "ms", windows.Select(window => (double?)window.ReadDelayMs).ToList()),
            RReadStats.Summarize("overflow-loss", "ms", lines.Select(line => (double?)line.OverflowLossMs).ToList()),
            RReadStats.Summarize("bloodletter-at-cap", "ms", lines.Select(line => (double?)line.BloodletterAtCapMs).ToList()),
            RReadStats.Summarize("window-potency-share", "ratio", lines.Select(line => line.WindowPotencyShare).ToList()),
            RReadStats.Summarize("ij-waste", "ms", lines.Select(line => (double?)line.IjWasteMs).ToList()),
            RReadStats.Summarize("ij-casts", "count", lines.Select(line => (double?)line.IjCasts.Count).ToList()),
            RReadStats.Summarize("support-hit-share", "ratio", lines.Select(line => line.SupportHitShare).ToList()),
            RReadStats.Summarize("ogcd-overflow-to-window-median", "ratio", lines.Select(line => line.OgcdOverflowToWindowMedian).ToList()),
        ];
    }
}
