using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条超过阈值的偏差：读数、参考值、偏差百分比、"是不是比参考差"，以及ledger里的判定
/// （未登记时为 null —— 那就是"没解释就通过"，`eval kpi` 会因此判 2）。
/// </summary>
/// <param name="Fight">副本名。</param>
/// <param name="Metric">指标键（逐动作行是 <c>父指标[动作]</c>）。</param>
/// <param name="Ours">我们的读数。</param>
/// <param name="Reference">参考均值 <c>r</c>。</param>
/// <param name="DeviationPercent">(ours − r) / r × 100。</param>
/// <param name="Direction">门槛里的方向（higher / lower）。</param>
/// <param name="Worse">true = 这个偏差是"我们比参考差"。</param>
/// <param name="Judge">门槛里的判定粒度（metric / per-action / none）。</param>
/// <param name="Verdict">ledger判定；null = 未登记。</param>
/// <param name="Note">ledger证据；null = 未登记。</param>
internal readonly record struct BardKpiDeviation(
    string Fight,
    string Metric,
    double Ours,
    double Reference,
    double DeviationPercent,
    string Direction,
    bool Worse,
    string Judge,
    string? Verdict,
    string? Note)
{
    /// <summary>未登记 = 没解释就通过。</summary>
    public bool IsUnledgered => Verdict is null;

    /// <summary>一行可解析的输出（与 `gate` 行同一风格）。</summary>
    public string ToLine() => string.Create(
        CultureInfo.InvariantCulture,
        $"deviation fight={Fight} metric={Metric} ours={Ours:R} r={Reference:R} dev={DeviationPercent:+0.0;-0.0;0.0}% worse={Worse} judge={Judge} verdict={Verdict ?? "unledgered"}");
}

/// <summary>
/// 把一次 `eval kpi` 的读数与门槛里的 FFLogs 参考值逐行比，挑出 <b>偏离超过阈值</b>（默认 5 %）
/// 的行，并挂上 `config/kpi-deviation-ledger.json` 的判定。
///
/// <para>
/// **为什么要往"更好"的方向也查**：比参考好 50 % 的读数同样可能是口径差（双目标 DoT、参考侧
/// 拿不到的输入、静态充能近似），把它当成优势默认通过等于放过一个测量错误。用户 2026-11-09
/// 的口径是"所有超过 5% 的指标都要严查，除非真的是可解释的"，所以这里不区分方向，只看
/// <c>|dev| &gt; threshold</c>。
/// </para>
/// <para>
/// **口径**：参考均值 `r` 是 20 份 FFLogs parse 在同一公式下的均值（`docs/contracts/brd-thresholds-v1.md`），
/// 所以偏差是"我们 vs 同副本 top-20 均值"，不是"我们 vs 上一轮自己"。`direction = report` 的行
/// （`dot-casts` 一类）没有单一门槛方向，只能登记、不能判好坏，但**同样要进ledger**。
/// </para>
/// </summary>
internal static class BardKpiDeviationAudit
{
    /// <summary>默认阈值（百分比）。</summary>
    public const double DefaultThresholdPercent = 5;

    /// <summary>
    /// 逐场逐行算偏差。返回的行按副本（门槛顺序）与偏差绝对值降序排列；
    /// 只包含 `|dev| &gt; thresholdPercent` 且两侧都有读数的行。
    /// </summary>
    public static IReadOnlyList<BardKpiDeviation> Evaluate(
        IReadOnlyList<BardKpiGateScenario> scenarios,
        BardThresholds thresholds,
        BardKpiDeviationLedger? ledger = null)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        ArgumentNullException.ThrowIfNull(thresholds);
        var percent = ledger?.ThresholdPercent ?? DefaultThresholdPercent;
        var rows = new List<BardKpiDeviation>();
        var perFight = new List<BardKpiDeviation>();

        for (var index = 0; index < scenarios.Count; index++)
        {
            var scenario = scenarios[index];
            var fight = BardKpiGateThresholds.FindFight(thresholds, scenario.Name);
            if (fight is null)
                continue;

            perFight.Clear();
            CollectMetrics(fight, scenario.Report, percent, perFight);
            CollectActions(fight, scenario.Report, percent, perFight);
            perFight.Sort(static (left, right) => Math.Abs(right.DeviationPercent).CompareTo(Math.Abs(left.DeviationPercent)));

            for (var rowIndex = 0; rowIndex < perFight.Count; rowIndex++)
            {
                var row = perFight[rowIndex];
                var entry = ledger?.Find(row.Fight, row.Metric);
                rows.Add(row with { Verdict = entry?.Verdict, Note = entry?.Note });
            }
        }

        return rows;
    }

    /// <summary>未登记的行（`verdict = null`），也就是"必须补ledger"的行。</summary>
    public static IReadOnlyList<BardKpiDeviation> Unledgered(IReadOnlyList<BardKpiDeviation> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var unledgered = new List<BardKpiDeviation>();
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].IsUnledgered)
                unledgered.Add(rows[index]);
        }

        return unledgered;
    }

    private static void CollectMetrics(
        BardThresholdsFight fight,
        BardKpiReport report,
        double percent,
        List<BardKpiDeviation> destination)
    {
        for (var index = 0; index < fight.Metrics.Count; index++)
        {
            var threshold = fight.Metrics[index];
            // 降为诊断的代理行（judge = none）只进 KPI 归因报告，不进偏差审计：
            // 它们不是判据，>5% 的偏差不该逼着往 ledger 里补一条解释（方案 §5.1）。
            if (string.Equals(threshold.Judge, BardThresholdsJudge.None, StringComparison.Ordinal))
                continue;
            if (threshold.R is not { } reference || reference == 0)
                continue;
            if (report.Metric(threshold.Id) is not { Status: BardKpiStatus.Measured, Value: { } ours })
                continue;

            var deviation = (ours - reference) / reference * 100d;
            if (Math.Abs(deviation) <= percent)
                continue;

            destination.Add(new BardKpiDeviation(
                fight.Fight,
                threshold.Id,
                ours,
                reference,
                deviation,
                threshold.Direction,
                IsWorse(threshold.Direction, deviation),
                threshold.Judge,
                Verdict: null,
                Note: null));
        }
    }

    private static void CollectActions(
        BardThresholdsFight fight,
        BardKpiReport report,
        double percent,
        List<BardKpiDeviation> destination)
    {
        for (var index = 0; index < fight.PerAction.Count; index++)
        {
            var threshold = fight.PerAction[index];
            // 同上：降为诊断的行不参与偏差审计。
            if (string.Equals(threshold.Judge, BardThresholdsJudge.None, StringComparison.Ordinal))
                continue;
            if (threshold.R is not { } reference || reference == 0)
                continue;
            if (FindAction(report, threshold.Metric, threshold.Action) is not { } ours)
                continue;

            var deviation = (ours - reference) / reference * 100d;
            if (Math.Abs(deviation) <= percent)
                continue;

            destination.Add(new BardKpiDeviation(
                fight.Fight,
                threshold.Metric + "[" + threshold.Action + "]",
                ours,
                reference,
                deviation,
                threshold.Direction,
                IsWorse(threshold.Direction, deviation),
                threshold.Judge,
                Verdict: null,
                Note: null));
        }
    }

    private static double? FindAction(BardKpiReport report, string metric, string action)
    {
        for (var index = 0; index < report.PerAction.Count; index++)
        {
            var row = report.PerAction[index];
            if (string.Equals(row.Metric, metric, StringComparison.Ordinal)
                && string.Equals(row.Action, action, StringComparison.Ordinal))
            {
                return row.Value;
            }
        }

        return null;
    }

    private static bool IsWorse(string direction, double deviation) => direction switch
    {
        "higher" => deviation < 0,
        "lower" => deviation > 0,
        // `report` 是"只报类"：没有单一门槛方向，偏差只能登记、不能判断好坏。
        _ => false,
    };
}
