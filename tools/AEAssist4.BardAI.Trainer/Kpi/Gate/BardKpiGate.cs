namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// A7 的 KPI 门（只读判定）：把一组场景的 <see cref="BardKpiReport"/> 与门槛文件
/// （<see cref="BardThresholds"/>）逐行比较。纯函数——不读世界、不读文件、不打控制台。
///
/// 规则唯一出处是 `docs/contracts/brd-thresholds-v1.md` 的「A7 怎么消费」：
///   * scenario 名与 `fights[].fight` 同名才比；合成场景（free / burst-locked / dot-locked / banned）
///     只打 `no-reference`，不判；
///   * 阈值行 `judge = metric` 比指标行、`judge = per-action` 比逐动作行；`judge = none` 跳过；
///   * 阈值行 `status ≠ measured`、报告行 `status ≠ measured` 跳过（掩码 / 样本不足 / 未测）；
///   * 报告里没有那一行 → `missing`（不算回归，提示人工看）；
///   * 单侧：`lower` 要 `ours ≤ R`，`higher` 要 `ours ≥ R`，相等通过；
///   * 硬项与阈值无关、任何 scenario 都判：`control-violations > 0`、`dot-uptime < 0.95`
///     （`DotBlocked` 的场次不判 DoT 断档）。
/// 场景内行序：阈值指标行 → 阈值逐动作行 → 硬项行。
/// </summary>
internal static class BardKpiGate
{
    /// <summary>门状态：通过。</summary>
    public const string PassStatus = "pass";

    /// <summary>门状态：回归（`--fail-on-regression` 时退出 1）。</summary>
    public const string RegressionStatus = "regression";

    /// <summary>
    /// 门状态：比 `R` 差、但仍在 `R` 的 95 % CI 内——**只报不判红**。
    /// 连续两次全绿且无假红要求判定对抽样噪声不敏感，所以回归界取 CI 而不是点 `R`。
    /// </summary>
    public const string BelowMeanStatus = "below-mean";

    /// <summary>门状态：跳过（`missing` 单独计数）。</summary>
    public const string SkipStatus = "skip";

    /// <summary>门状态：合成场景没有同名副本，不判。</summary>
    public const string NoReferenceStatus = "no-reference";

    /// <summary>门状态：报告里没有这一行（不算回归，但必须打印）。</summary>
    public const string MissingStatus = "missing";

    /// <summary>硬项的判定粒度标记（与阈值文件的 `metric` / `per-action` / `none` 区分）。</summary>
    public const string HardJudge = "hard";

    /// <summary>硬项：`control-violations` 的固定门槛（计划 A7「违规」）。</summary>
    public const double ControlViolationsCeiling = 0;

    /// <summary>硬项：`dot-uptime` 的固定下限（计划 A7「DoT 断档」；不是阈值文件的 `R`）。</summary>
    public const double DotUptimeFloor = 0.95;

    internal const string ReasonJudgeNone = "judge-none";
    internal const string ReasonJudgedPerAction = "judged-per-action";
    internal const string ReasonMissing = "missing";
    internal const string ReasonSynthetic = "synthetic-scenario";
    internal const string ReasonDotBlocked = "dot-blocked";
    internal const string ReasonReportDirection = "direction-report";

    /// <summary>BELOW-MEAN 的固定原因：比 `R` 差、但没超出 95 % CI。</summary>
    internal const string ReasonWithinCi = "within-ci";

    /// <summary>阈值行没有 CI（旧文件 / 手写）时退回点比，并在行上标记。</summary>
    internal const string ReasonCiMissing = "ci-null";

    /// <summary>逐场景判定；返回逐行结果与计数。</summary>
    public static BardKpiGateReport Evaluate(
        IReadOnlyList<BardKpiGateScenario> scenarios,
        BardThresholds thresholds)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        ArgumentNullException.ThrowIfNull(thresholds);

        var rows = new List<BardKpiGateRow>(64);
        for (var index = 0; index < scenarios.Count; index++)
        {
            var scenario = scenarios[index];
            var fight = BardKpiGateThresholds.FindFight(thresholds, scenario.Name);
            if (fight is null)
            {
                rows.Add(new BardKpiGateRow
                {
                    Scenario = scenario.Name,
                    Id = "*",
                    Judge = BardThresholdsJudge.None,
                    Direction = "-",
                    Status = NoReferenceStatus,
                    Reason = ReasonSynthetic,
                });
            }
            else
            {
                AddThresholdRows(rows, scenario, fight);
            }

            AddHardRows(rows, scenario);
        }

        return BardKpiGateReport.From(rows);
    }

    private static void AddThresholdRows(
        List<BardKpiGateRow> rows,
        BardKpiGateScenario scenario,
        BardThresholdsFight fight)
    {
        for (var index = 0; index < fight.Metrics.Count; index++)
        {
            var threshold = fight.Metrics[index];
            if (string.Equals(threshold.Judge, BardThresholdsJudge.PerAction, StringComparison.Ordinal))
            {
                rows.Add(SkipRow(scenario, threshold.Id, null, threshold.Judge, threshold.Direction,
                    ReasonJudgedPerAction));
                continue;
            }

            if (!string.Equals(threshold.Judge, BardThresholdsJudge.Metric, StringComparison.Ordinal))
            {
                rows.Add(SkipRow(scenario, threshold.Id, null, threshold.Judge, threshold.Direction, ReasonJudgeNone));
                continue;
            }

            var reportMetric = scenario.Report.Metric(threshold.Id);
            AddComparedRow(rows, scenario, threshold.Id, null, threshold.Judge, threshold.Direction,
                threshold.Status, threshold.R, threshold.Ci95Low, threshold.Ci95High, reportMetric);
        }

        for (var index = 0; index < fight.PerAction.Count; index++)
        {
            var threshold = fight.PerAction[index];
            if (!string.Equals(threshold.Judge, BardThresholdsJudge.PerAction, StringComparison.Ordinal))
            {
                rows.Add(SkipRow(scenario, threshold.Metric, threshold.Action, threshold.Judge,
                    threshold.Direction, ReasonJudgeNone));
                continue;
            }

            // 先判阈值状态、再找报告行：阈值本身样本不足时是 skip，不是「报告缺行」。
            if (!string.Equals(threshold.Status, BardThresholds.MeasuredStatus, StringComparison.Ordinal)
                || threshold.R is null)
            {
                rows.Add(SkipRow(scenario, threshold.Metric, threshold.Action, threshold.Judge,
                    threshold.Direction, "threshold-" + threshold.Status));
                continue;
            }

            var reportRow = FindAction(scenario.Report, threshold.Metric, threshold.Action);
            if (reportRow is null)
            {
                rows.Add(MissingRow(scenario, threshold.Metric, threshold.Action, threshold.Judge, threshold.Direction));
                continue;
            }

            if (string.Equals(threshold.Direction, "report", StringComparison.Ordinal))
            {
                rows.Add(SkipRow(scenario, threshold.Metric, threshold.Action, threshold.Judge,
                    threshold.Direction, ReasonReportDirection));
                continue;
            }

            rows.Add(Compare(scenario, threshold.Metric, threshold.Action, threshold.Judge,
                reportRow.Value.Value, threshold.R.Value, threshold.Ci95Low, threshold.Ci95High,
                threshold.Direction, useConfidenceInterval: true));
        }
    }

    // 指标行的公共部分：阈值状态 / 报告状态 / 缺行 / 比较。
    private static void AddComparedRow(
        List<BardKpiGateRow> rows,
        BardKpiGateScenario scenario,
        string id,
        string? action,
        string judge,
        string direction,
        string thresholdStatus,
        double? reference,
        double? ci95Low,
        double? ci95High,
        BardKpiMetric? reportMetric)
    {
        if (!string.Equals(thresholdStatus, BardThresholds.MeasuredStatus, StringComparison.Ordinal)
            || reference is null)
        {
            rows.Add(SkipRow(scenario, id, action, judge, direction, "threshold-" + thresholdStatus));
            return;
        }

        if (reportMetric is null)
        {
            rows.Add(MissingRow(scenario, id, action, judge, direction));
            return;
        }

        var metric = reportMetric.Value;
        if (metric.Status != BardKpiStatus.Measured || metric.Value is not { } ours)
        {
            rows.Add(SkipRow(scenario, id, action, judge, direction,
                "report-" + BardKpiJson.StatusToken(metric.Status)));
            return;
        }

        // `direction = report` 没有单一门槛（契约：只报类不判）。
        if (string.Equals(direction, "report", StringComparison.Ordinal))
        {
            rows.Add(SkipRow(scenario, id, action, judge, direction, ReasonReportDirection));
            return;
        }

        rows.Add(Compare(scenario, id, action, judge, ours, reference.Value, ci95Low, ci95High,
            direction, useConfidenceInterval: true));
    }

    // 逐动作行没有 status 字段：行存在就是 measured（计算器只给 measured 的动作落行）。
    private static BardKpiActionMetric? FindAction(BardKpiReport report, string metric, string action)
    {
        for (var index = 0; index < report.PerAction.Count; index++)
        {
            var row = report.PerAction[index];
            if (string.Equals(row.Metric, metric, StringComparison.Ordinal)
                && string.Equals(row.Action, action, StringComparison.Ordinal))
            {
                return row;
            }
        }

        return null;
    }

    private static void AddHardRows(List<BardKpiGateRow> rows, BardKpiGateScenario scenario)
    {
        var violations = scenario.Report.Metric("control-violations");
        AddHardComparedRow(rows, scenario, "control-violations", "lower", ControlViolationsCeiling, violations);

        // dot-locked 本来关 DoT：0 % 不是断档，跳过并写明原因。
        if (scenario.DotBlocked)
        {
            rows.Add(new BardKpiGateRow
            {
                Scenario = scenario.Name,
                Id = "dot-uptime",
                Judge = HardJudge,
                Direction = "higher",
                Status = SkipStatus,
                Reason = ReasonDotBlocked,
            });
            return;
        }

        var dotUptime = scenario.Report.Metric("dot-uptime");
        AddHardComparedRow(rows, scenario, "dot-uptime", "higher", DotUptimeFloor, dotUptime);
    }

    private static void AddHardComparedRow(
        List<BardKpiGateRow> rows,
        BardKpiGateScenario scenario,
        string id,
        string direction,
        double reference,
        BardKpiMetric? reportMetric)
    {
        if (reportMetric is null)
        {
            rows.Add(MissingRow(scenario, id, null, HardJudge, direction));
            return;
        }

        var metric = reportMetric.Value;
        if (metric.Status != BardKpiStatus.Measured || metric.Value is not { } ours)
        {
            rows.Add(SkipRow(scenario, id, null, HardJudge, direction,
                "report-" + BardKpiJson.StatusToken(metric.Status)));
            return;
        }

        rows.Add(Compare(scenario, id, null, HardJudge, ours, reference, null, null,
            direction, useConfidenceInterval: false));
    }

    // 单侧判定：`R` 是"不劣于均值"的线；低于 `R` 但没超出 95 % CI 只报 BELOW-MEAN，超出才回归。
    // 硬项没有 CI（固定线），所以 `useConfidenceInterval = false` 时退回点比。
    private static BardKpiGateRow Compare(
        BardKpiGateScenario scenario,
        string id,
        string? action,
        string judge,
        double ours,
        double reference,
        double? ci95Low,
        double? ci95High,
        string direction,
        bool useConfidenceInterval)
    {
        if (direction is not ("lower" or "higher"))
        {
            throw new InvalidDataException(
                $"threshold row {scenario.Name}/{id}/{action ?? "-"} has unknown direction '{direction}'.");
        }

        var betterOrEqual = direction == "lower" ? ours <= reference : ours >= reference;
        string status;
        string? reason = null;
        if (betterOrEqual)
        {
            status = PassStatus;
        }
        else if (useConfidenceInterval)
        {
            var bound = direction == "lower" ? ci95High : ci95Low;
            if (bound is { } limit)
            {
                var within = direction == "lower" ? ours <= limit : ours >= limit;
                status = within ? BelowMeanStatus : RegressionStatus;
                reason = within ? ReasonWithinCi : null;
            }
            else
            {
                // 旧文件 / 手写阈值没有 CI：退回点比，并在行上标记，别让它看起来像有 CI 判定。
                status = RegressionStatus;
                reason = ReasonCiMissing;
            }
        }
        else
        {
            status = RegressionStatus;
        }

        return new BardKpiGateRow
        {
            Scenario = scenario.Name,
            Id = id,
            Action = action,
            Judge = judge,
            Ours = ours,
            R = reference,
            Direction = direction,
            Status = status,
            Reason = reason,
        };
    }

    private static BardKpiGateRow SkipRow(
        BardKpiGateScenario scenario,
        string id,
        string? action,
        string judge,
        string direction,
        string reason) => new()
    {
        Scenario = scenario.Name,
        Id = id,
        Action = action,
        Judge = judge,
        Direction = direction,
        Status = SkipStatus,
        Reason = reason,
    };

    private static BardKpiGateRow MissingRow(
        BardKpiGateScenario scenario,
        string id,
        string? action,
        string judge,
        string direction) => new()
    {
        Scenario = scenario.Name,
        Id = id,
        Action = action,
        Judge = judge,
        Direction = direction,
        Status = MissingStatus,
        Reason = ReasonMissing,
    };
}
