using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// `eval kpi` 的控制台表：每场一条场景头（<c>scenario=… schedule=… duration=…s active=…s frames=… truncated=…</c>），
/// 然后按 <c>principle 1 burst / 2 idle / 3 dot / 4 detail / 5 control</c> 分段打印指标行
/// （<c>id value unit status</c> + detail）、逐动作行与爆发窗行，最后是 <c>execution audit</c> 的
/// <c>action-potency</c> 行、<c>approximate:</c> 与 <c>untested:</c> 清单。只在显示层取整（ratio 用百分比），JSON 保留全精度；所有格式化走 <see cref="CultureInfo.InvariantCulture"/>。
/// </summary>
internal static class BardKpiTable
{
    private static readonly string[] BurstMetrics =
    [
        "burst-overlap-gcds",
        "burst-window-actions",
        "party-align-share",
        "own-buff-align-share",
        "muse-gcds",
        "buff-covered-gcds",
        "buff-covered-ogcds",
    ];

    private static readonly string[] IdleMetrics =
    [
        "abc-uptime",
        "idle-free",
        "idle-aligned",
        "cd-skill-coverage",
        "empyreal-drift",
        "first-use-offset",
    ];

    private static readonly string[] DotMetrics =
    [
        "dot-uptime",
        "dot-clip-per-min",
        "dot-snapshot-net",
        "dot-casts",
    ];

    private static readonly string[] DetailMetrics =
    [
        "refulgent-proc-waste",
        "aoe-choice",
        "resource-waste",
        "wasted-burst-ms",
    ];

    private static readonly string[] ControlMetrics =
    [
        "control-violations",
        "control-blocked-gcds",
    ];

    // 审计面：执行侧按动作表基础威力累加，与结算侧 TotalPotency 分开看。
    private static readonly string[] AuditMetrics =
    [
        "action-potency",
    ];

    // 窗内动作的固定打印顺序（与计算器的期望表同序）：开窗豁免后实际值 / 期望值逐项可对。
    private static readonly string[] WindowActionKeys =
    [
        "blast-arrow",
        "iron-jaws",
        "apex-arrow",
        "resonant-arrow",
        "radiant-encore",
        "empyreal-arrow",
        "sidewinder",
        "barrage",
        "heartbreak-shot+rain-of-death",
    ];

    internal static void Print(BardKpiReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"scenario={report.Scenario} schedule={report.Schedule} "
            + $"duration={report.DurationMs / 1000d:0.0}s active={report.ActiveMs / 1000d:0.0}s "
            + $"frames={report.FrameCount} truncated={(report.Truncated ? "true" : "false")}"));

        PrintSection(report, "principle 1 burst", BurstMetrics);
        PrintWindows(report);
        PrintSection(report, "principle 2 idle", IdleMetrics);
        PrintSection(report, "principle 3 dot", DotMetrics);
        PrintSection(report, "principle 4 detail", DetailMetrics);
        PrintSection(report, "principle 5 control", ControlMetrics);
        PrintSection(report, "execution audit", AuditMetrics);
        PrintList("approximate", report.Approximate);
        PrintList("untested", report.UntestedReasons);
    }

    private static void PrintSection(BardKpiReport report, string title, IReadOnlyList<string> ids)
    {
        Console.WriteLine(title);
        for (var index = 0; index < ids.Count; index++)
        {
            if (report.Metric(ids[index]) is not { } metric)
                continue;
            PrintMetric(report, metric);
        }
    }

    private static void PrintMetric(BardKpiReport report, in BardKpiMetric metric)
    {
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"  {metric.Id,-26} {FormatValue(metric),10} {metric.Unit,-12} "
            + $"{BardKpiJson.StatusToken(metric.Status),-13} {metric.Detail}");
        Console.WriteLine(line.TrimEnd());

        for (var index = 0; index < report.PerAction.Count; index++)
        {
            var row = report.PerAction[index];
            if (!string.Equals(row.Metric, metric.Id, StringComparison.Ordinal))
                continue;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"    {row.Action,-24} {FormatNumber(row.Value),10} {row.Unit}"));
        }
    }

    private static void PrintWindows(BardKpiReport report)
    {
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  burst windows: {report.Windows.Count}"));
        for (var index = 0; index < report.Windows.Count; index++)
        {
            var window = report.Windows[index];
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"    #{index + 1} [{window.StartMs}..{window.EndMs}) "
                + $"opening={(window.Opening ? "true" : "false")} rushed={(window.Rushed ? "true" : "false")} "
                + $"gcds={window.Gcds}/{window.ExpectedGcds} shortfall={window.Shortfall}"));

            var actions = new StringBuilder("      actions:");
            for (var keyIndex = 0; keyIndex < WindowActionKeys.Length; keyIndex++)
            {
                var key = WindowActionKeys[keyIndex];
                var actual = window.Actions.TryGetValue(key, out var actualCount) ? actualCount : 0;
                var expected = window.ExpectedActions.TryGetValue(key, out var expectedCount) ? expectedCount : 0;
                actions.Append(' ').Append(key).Append('=').Append(actual.ToString(CultureInfo.InvariantCulture))
                    .Append('/').Append(expected.ToString(CultureInfo.InvariantCulture));
            }

            Console.WriteLine(actions.ToString());
        }
    }

    private static void PrintList(string title, IReadOnlyList<string> items)
    {
        Console.WriteLine($"{title}:");
        if (items.Count == 0)
        {
            Console.WriteLine("  (none)");
            return;
        }

        for (var index = 0; index < items.Count; index++)
            Console.WriteLine($"  - {items[index]}");
    }

    private static string FormatValue(in BardKpiMetric metric)
    {
        if (metric.Value is not { } value)
            return "-";
        if (string.Equals(metric.Unit, "ratio", StringComparison.Ordinal))
            return value.ToString("P1", CultureInfo.InvariantCulture);
        return FormatNumber(value);
    }

    private static string FormatNumber(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
