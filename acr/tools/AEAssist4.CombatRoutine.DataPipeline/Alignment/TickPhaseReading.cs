namespace AEAssist4.CombatRoutine.DataPipeline.Alignment;

/// <summary>
/// 3 s 全局跳伤相位读数：同一目标上两条 DoT 的跳伤相位（mod 3000）是否相同；相邻跳伤间隔是否落在 3000 整数倍；
/// 施加/刷新到第一跳是否 ≤ 3 s。全局钟下三者都必然成立，任一不成立即偏差。
/// </summary>
public static class TickPhaseReading
{
    private static readonly long Period = AlignmentIds.GlobalTickMs;
    private const long MaxFirstDelayMs = 6_000;
    private const long FirstTickBoundMs = 3_050;

    /// <summary>对 `parses` 出相位探针。</summary>
    public static TickPhaseProbe Probe(IReadOnlyList<AlignmentParse> parses)
    {
        ArgumentNullException.ThrowIfNull(parses);
        var diffs = new List<double>();
        var resultants = new List<double>();
        var delays = new List<double>();
        var cadenceTotal = 0;
        var cadenceOnGrid = 0;

        foreach (var parse in parses)
        {
            var ticks = new Dictionary<(ulong Target, uint Guid), List<long>>();
            var applies = new Dictionary<(ulong Target, uint Guid), List<long>>();
            foreach (var item in parse.Events.OrderBy(e => e.Timestamp).ThenBy(e => e.Order))
            {
                if (item.Target is not { } target || item.Source != parse.BardActorId || !AlignmentIds.IsDot(item.Guid))
                    continue;
                var key = (target, item.Guid);
                if (item.Type == "damage")
                    Append(ticks, key, item.Timestamp, distinct: true);
                else if (item.Type == "applydebuff" || item.Type == "refreshdebuff")
                    Append(applies, key, item.Timestamp, distinct: false);
            }

            foreach (var list in ticks.Values)
            {
                for (var index = 0; index + 1 < list.Count; index++)
                {
                    cadenceTotal++;
                    if (IsOnGrid(list[index + 1] - list[index]))
                        cadenceOnGrid++;
                }
            }

            foreach (var target in ticks.Keys.Select(key => key.Target).Distinct())
            {
                if (!ticks.TryGetValue((target, AlignmentIds.CausticBiteDot), out var first)
                    || !ticks.TryGetValue((target, AlignmentIds.StormbiteDot), out var second)
                    || first.Count < 3 || second.Count < 3)
                {
                    continue;
                }

                var (phaseA, resultantA) = CircularMean(first);
                var (phaseB, resultantB) = CircularMean(second);
                diffs.Add(Math.Abs(WrapHalf(phaseA - phaseB)));
                resultants.Add(resultantA);
                resultants.Add(resultantB);
            }

            foreach (var (key, starts) in applies)
            {
                if (!ticks.TryGetValue(key, out var list))
                    continue;
                foreach (var start in starts)
                {
                    var next = list.Where(t => t > start).Cast<long?>().FirstOrDefault();
                    if (next is { } tick && tick - start <= MaxFirstDelayMs)
                        delays.Add(tick - start);
                }
            }
        }

        return new TickPhaseProbe(diffs, resultants, cadenceTotal, cadenceOnGrid, delays);
    }

    /// <summary>把探针转成四条事实读数。</summary>
    public static IReadOnlyList<FactReading> ToReadings(TickPhaseProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        var diffMedian = AlignmentStats.Median(probe.PhaseDiffsMs);
        var diffShare = AlignmentStats.Share(probe.PhaseDiffsMs, 0, AlignmentIds.TickToleranceMs);
        var phaseVerdict = probe.PhaseDiffsMs.Count < 10 || diffMedian is null || diffShare is null
            ? "无法判定"
            : diffMedian.Value <= AlignmentIds.TickToleranceMs && diffShare.Value >= 0.9 ? "对齐" : "偏差";

        var resultantMedian = AlignmentStats.Median(probe.Resultants);
        var resultantVerdict = resultantMedian is null
            ? "无法判定"
            : resultantMedian.Value >= 0.95 ? "对齐" : "偏差";

        var gridShare = probe.CadenceTotal == 0 ? (double?)null : (double)probe.CadenceOnGrid / probe.CadenceTotal;
        var gridVerdict = gridShare is null ? "无法判定" : gridShare.Value >= 0.99 ? "对齐" : "偏差";

        var firstWithin = probe.FirstTickDelaysMs.Count == 0
            ? (double?)null
            : (double)probe.FirstTickDelaysMs.Count(d => d <= FirstTickBoundMs) / probe.FirstTickDelaysMs.Count;
        var firstMedian = AlignmentStats.Median(probe.FirstTickDelaysMs);
        var firstVerdict = firstWithin is null ? "无法判定" : firstWithin.Value >= 0.95 ? "对齐" : "偏差";

        return
        [
            new FactReading(
                "dot-tick-phase-shared",
                "同一目标上烈毒咬与狂风蚀箭的 3 s 跳伤相位相同（全局时钟）",
                0,
                "ms",
                probe.PhaseDiffsMs.Count,
                [AlignmentStats.Describe("|相位差| ms", probe.PhaseDiffsMs, diffShare)],
                diffMedian,
                phaseVerdict,
                $"判定：中位 ≤ {AlignmentIds.TickToleranceMs} ms 且 ≤{AlignmentIds.TickToleranceMs} ms 份额 ≥ 0.9；" +
                $"中位 {AlignmentStats.Format(diffMedian)} ms，份额 {AlignmentStats.Format(diffShare)}。"),
            new FactReading(
                "dot-tick-resultant",
                "同一目标同一 DoT 的跳伤相位集中度 R（1 = 完全同相）",
                1,
                "R",
                probe.Resultants.Count,
                [AlignmentStats.Describe("R", probe.Resultants, AlignmentStats.Share(probe.Resultants, 1, 0.05))],
                resultantMedian - 1,
                resultantVerdict,
                $"判定：中位 R ≥ 0.95；中位 {AlignmentStats.Format(resultantMedian)}。"),
            new FactReading(
                "dot-tick-grid",
                "相邻同 DoT 跳伤间隔落在 3000 ms 整数倍 ±50 ms",
                1,
                "share",
                probe.CadenceTotal,
                [new FactStat("落在网格上", probe.CadenceTotal, null, null, null, AlignmentQuantiles.Round(gridShare, 4))],
                gridShare - 1,
                gridVerdict,
                $"判定：份额 ≥ 0.99；网格 {probe.CadenceOnGrid}/{probe.CadenceTotal}。"),
            new FactReading(
                "dot-first-tick-delay",
                "施加/刷新到第一跳 ≤ 3 s（全局钟下必然成立）",
                3_000,
                "ms",
                probe.FirstTickDelaysMs.Count,
                [AlignmentStats.Describe("第一跳延迟 ms", probe.FirstTickDelaysMs, firstWithin)],
                firstMedian - 3_000,
                firstVerdict,
                $"判定：≤ {FirstTickBoundMs} ms 份额 ≥ 0.95；份额 {AlignmentStats.Format(firstWithin)}，" +
                $"超界 {probe.FirstTickDelaysMs.Count(d => d > FirstTickBoundMs)} 条。"),
        ];
    }

    private static bool IsOnGrid(long gap)
    {
        var multiple = Math.Round(gap / (double)Period);
        return multiple >= 1 && Math.Abs(gap - multiple * Period) <= AlignmentIds.TickToleranceMs;
    }

    private static (double PhaseMs, double Resultant) CircularMean(IReadOnlyList<long> timestamps)
    {
        double sin = 0;
        double cos = 0;
        foreach (var timestamp in timestamps)
        {
            var angle = 2 * Math.PI * Mod(timestamp) / Period;
            sin += Math.Sin(angle);
            cos += Math.Cos(angle);
        }

        var mean = Math.Atan2(sin, cos);
        if (mean < 0)
            mean += 2 * Math.PI;
        var resultant = Math.Sqrt((sin * sin) + (cos * cos)) / timestamps.Count;
        return (mean * Period / (2 * Math.PI), resultant);
    }

    private static double WrapHalf(double difference)
    {
        var wrapped = ((difference % Period) + Period) % Period;
        return wrapped >= Period / 2d ? wrapped - Period : wrapped;
    }

    private static double Mod(long timestamp) => ((timestamp % Period) + Period) % Period;

    private static void Append(Dictionary<(ulong Target, uint Guid), List<long>> map, (ulong Target, uint Guid) key, long timestamp, bool distinct)
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<long>();
            map[key] = list;
        }

        if (distinct && list.Count > 0 && list[^1] == timestamp)
            return;
        list.Add(timestamp);
    }
}
