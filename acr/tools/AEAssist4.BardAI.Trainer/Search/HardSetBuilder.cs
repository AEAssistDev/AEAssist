using AEAssist4.BardAI.Trainer.Analysis;

namespace AEAssist4.BardAI.Trainer.Search;

/// <summary>
/// 从 `analyze deviation` 报告里挑硬点：每个决策点取它最贵的那条可信用偏离，按 Δ 降序取前 N。
///
/// <para>
/// 只用 `ForceApplied` 的偏离——按目录兜底命中（`ForceApproximated`）换掉的不一定是同一个动作，
/// 它的 Δ 不能当作"这一格值多少"的证据；`ForceMissed` 与带 error 的条直接丢。
/// 低于效应量下限（0.3%，历史命名 NoiseLine）的点也不进 hard set：它们换掉的不是"已知难点"，只是抖动。
/// </para>
/// </summary>
internal static class HardSetBuilder
{
    /// <summary>默认取几个点：够覆盖几类失败，又不至于让 G4 变成第二个全量门。</summary>
    public const int DefaultMaxPoints = 8;

    /// <summary>构造一份 hard set。</summary>
    /// <param name="report">`analyze deviation` 报告。</param>
    /// <param name="sourceReport">报告路径（写进快照）。</param>
    /// <param name="tag">标签。</param>
    /// <param name="generatedAt">生成时刻（显式给）。</param>
    /// <param name="maxPoints">最多取几个点。</param>
    public static HardSet Build(
        DeviationReport report,
        string sourceReport,
        string tag,
        string generatedAt,
        int maxPoints = DefaultMaxPoints)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoints, 1);

        var candidates = new List<HardSetEntry>();
        foreach (var point in report.Points)
        {
            HardSetEntry? best = null;
            foreach (var deviation in point.Deviations)
            {
                if (deviation.Error is not null || !deviation.ForceApplied || deviation.ForceMissed)
                    continue;

                if (best is not null && deviation.DeltaPercent <= best.DeltaPercent)
                    continue;

                best = new HardSetEntry(
                    point.Set,
                    point.Rank,
                    point.Category,
                    point.Lane,
                    point.LaneIndex,
                    point.AtMs,
                    deviation.DeltaPercent,
                    deviation.Action);
            }

            if (best is not null && best.DeltaPercent > report.NoiseLinePercent)
                candidates.Add(best);
        }

        var entries = candidates
            .OrderByDescending(entry => entry.DeltaPercent)
            .ThenBy(entry => entry.Set, StringComparer.Ordinal)
            .ThenBy(entry => entry.Rank)
            .ThenBy(entry => entry.Lane, StringComparer.Ordinal)
            .ThenBy(entry => entry.LaneIndex)
            .Take(maxPoints)
            .ToList();

        var hardSet = new HardSet(
            generatedAt,
            tag,
            sourceReport,
            report.Command,
            report.PrefixMs,
            entries);
        hardSet.Validate();
        return hardSet;
    }
}
