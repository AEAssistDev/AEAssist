using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// A7：KPI 门（只读阶段）的纯函数 + 阈值发现/读取。全部用合成阈值与合成 `BardKpiReport`，
// 不跑世界、不读真缓存；文件用例只碰 `TemporaryDirectory`。
public class BardKpiGateTests
{
    private static BardKpiMetric Measured(string id, BardKpiDirection direction, double value, string unit) =>
        BardKpiMetric.Measured(id, direction, value, unit);

    private static BardKpiMetric Untested(string id, BardKpiDirection direction, string unit) =>
        BardKpiMetric.Untested(id, direction, unit, "no samples");

    private static BardKpiReport Report(string scenario, params BardKpiMetric[] metrics) => new()
    {
        Scenario = scenario,
        FormulaHash = BardKpiCalculator.FormulaSurfaceHash(),
        Metrics = metrics,
    };

    private static BardKpiReport ReportWithActions(
        string scenario,
        IReadOnlyList<BardKpiMetric> metrics,
        IReadOnlyList<BardKpiActionMetric> perAction) => new()
    {
        Scenario = scenario,
        FormulaHash = BardKpiCalculator.FormulaSurfaceHash(),
        Metrics = metrics,
        PerAction = perAction,
    };

    private static BardThresholdsMetric MetricRow(
        string id,
        string direction,
        double? reference,
        string judge = BardThresholdsJudge.Metric,
        string status = BardThresholds.MeasuredStatus,
        double? ci95Low = null,
        double? ci95High = null) => new()
    {
        Id = id,
        Direction = direction,
        Unit = "count",
        Judge = judge,
        N = 20,
        R = reference,
        Ci95Low = ci95Low,
        Ci95High = ci95High,
        Status = status,
    };

    private static BardThresholdsAction ActionRow(
        string metric,
        string action,
        string direction,
        double? reference,
        string judge = BardThresholdsJudge.PerAction,
        string status = BardThresholds.MeasuredStatus) => new()
    {
        Metric = metric,
        Action = action,
        Direction = direction,
        Unit = "casts",
        Judge = judge,
        N = 20,
        R = reference,
        Status = status,
    };

    private static BardThresholds Thresholds(
        IReadOnlyList<BardThresholdsMetric> metrics,
        IReadOnlyList<BardThresholdsAction>? perAction = null) => new()
    {
        FormulaHash = BardKpiCalculator.FormulaSurfaceHash(),
        Fights =
        [
            new BardThresholdsFight
            {
                Fight = "lindwurm",
                Set = "reference",
                Samples = 20,
                Status = BardThresholds.MeasuredStatus,
                Metrics = metrics,
                PerAction = perAction ?? [],
            },
        ],
    };

    private static BardKpiGateReport Evaluate(
        BardKpiReport report,
        BardThresholds thresholds,
        bool dotBlocked = false) =>
        BardKpiGate.Evaluate([new BardKpiGateScenario(report.Scenario, report, dotBlocked)], thresholds);

    private static BardKpiGateRow Row(
        BardKpiGateReport report,
        string scenario,
        string id,
        string? action = null,
        string? judge = null)
    {
        for (var index = 0; index < report.Rows.Count; index++)
        {
            var row = report.Rows[index];
            if (!string.Equals(row.Scenario, scenario, StringComparison.Ordinal)
                || !string.Equals(row.Id, id, StringComparison.Ordinal)
                || !string.Equals(row.Action, action, StringComparison.Ordinal))
            {
                continue;
            }

            if (judge is null || string.Equals(row.Judge, judge, StringComparison.Ordinal))
                return row;
        }

        throw new InvalidOperationException($"gate row {scenario}/{id}/{action ?? "-"}/{judge ?? "*"} not found.");
    }

    [Fact]
    public void LowerIsSingleSided()
    {
        var thresholds = Thresholds([MetricRow("idle-free", "lower", 1.0)]);
        // 相等通过（单侧）；小于通过；大于回归。
        Assert.Equal(BardKpiGate.PassStatus,
            Row(Evaluate(Report("lindwurm", Measured("idle-free", BardKpiDirection.Lower, 0.9, "casts")), thresholds),
                "lindwurm", "idle-free").Status);
        Assert.Equal(BardKpiGate.PassStatus,
            Row(Evaluate(Report("lindwurm", Measured("idle-free", BardKpiDirection.Lower, 1.0, "casts")), thresholds),
                "lindwurm", "idle-free").Status);
        Assert.Equal(BardKpiGate.RegressionStatus,
            Row(Evaluate(Report("lindwurm", Measured("idle-free", BardKpiDirection.Lower, 1.1, "casts")), thresholds),
                "lindwurm", "idle-free").Status);
    }

    [Fact]
    public void HigherIsSingleSided()
    {
        var thresholds = Thresholds([MetricRow("dot-uptime", "higher", 0.98)]);
        Assert.Equal(BardKpiGate.PassStatus,
            Row(Evaluate(Report("lindwurm", Measured("dot-uptime", BardKpiDirection.Higher, 0.99, "ratio")), thresholds),
                "lindwurm", "dot-uptime").Status);
        Assert.Equal(BardKpiGate.PassStatus,
            Row(Evaluate(Report("lindwurm", Measured("dot-uptime", BardKpiDirection.Higher, 0.98, "ratio")), thresholds),
                "lindwurm", "dot-uptime").Status);
        Assert.Equal(BardKpiGate.RegressionStatus,
            Row(Evaluate(Report("lindwurm", Measured("dot-uptime", BardKpiDirection.Higher, 0.97, "ratio")), thresholds),
                "lindwurm", "dot-uptime").Status);
    }

    [Fact]
    public void MetricAndPerActionRowsUseTheirOwnValues()
    {
        var thresholds = Thresholds(
            [MetricRow("idle-free", "lower", 1.0, BardThresholdsJudge.PerAction)],
            [
                ActionRow("idle-free", "empyreal-arrow", "lower", 1.0),
                ActionRow("idle-free", "rain-of-death", "lower", 1.0, BardThresholdsJudge.None),
            ]);
        var report = ReportWithActions(
            "lindwurm",
            [Measured("idle-free", BardKpiDirection.Lower, 99, "casts")],
            [
                new BardKpiActionMetric("idle-free", "empyreal-arrow", 0.5, "casts"),
                new BardKpiActionMetric("idle-free", "rain-of-death", 0.5, "casts"),
            ]);

        var result = Evaluate(report, thresholds);
        // 指标行本身是 per-action 粒度：跳过，交给自己那条逐动作行。
        Assert.Equal(BardKpiGate.SkipStatus, Row(result, "lindwurm", "idle-free").Status);
        Assert.Equal(BardKpiGate.ReasonJudgedPerAction, Row(result, "lindwurm", "idle-free").Reason);
        // judge=per-action 的动作行用报告 perAction 的值（0.5 ≤ 1.0）。
        Assert.Equal(BardKpiGate.PassStatus,
            Row(result, "lindwurm", "idle-free", "empyreal-arrow").Status);
        // judge=none 的动作行跳过，不判。
        Assert.Equal(BardKpiGate.SkipStatus,
            Row(result, "lindwurm", "idle-free", "rain-of-death").Status);
        Assert.Equal(BardKpiGate.ReasonJudgeNone,
            Row(result, "lindwurm", "idle-free", "rain-of-death").Reason);
    }

    [Fact]
    public void NonMeasuredThresholdsAndReportsAreSkipped()
    {
        var thresholds = Thresholds(
        [
            MetricRow("abc-uptime", "higher", null, status: BardThresholds.MaskedStatus),
            MetricRow("first-use-offset", "lower", null, status: BardThresholds.InsufficientSamplesStatus),
            MetricRow("dot-uptime", "higher", 0.98),
            MetricRow("resource-waste", "report", 5.0),
        ]);
        var report = Report(
            "lindwurm",
            Untested("dot-uptime", BardKpiDirection.Higher, "ratio"),
            Measured("resource-waste", BardKpiDirection.Report, 3, "count"),
            Measured("control-violations", BardKpiDirection.Lower, 0, "count"));

        var result = Evaluate(report, thresholds);
        Assert.Equal(BardKpiGate.SkipStatus, Row(result, "lindwurm", "abc-uptime").Status);
        Assert.Equal("threshold-masked", Row(result, "lindwurm", "abc-uptime").Reason);
        Assert.Equal(BardKpiGate.SkipStatus, Row(result, "lindwurm", "first-use-offset").Status);
        Assert.Equal("threshold-insufficient-samples", Row(result, "lindwurm", "first-use-offset").Reason);
        Assert.Equal(BardKpiGate.SkipStatus, Row(result, "lindwurm", "dot-uptime").Status);
        Assert.Equal("report-untested", Row(result, "lindwurm", "dot-uptime").Reason);
        // `direction = report` 没有单一门槛：即使两边都 measured 也跳过。
        Assert.Equal(BardKpiGate.SkipStatus, Row(result, "lindwurm", "resource-waste").Status);
        Assert.Equal(BardKpiGate.ReasonReportDirection, Row(result, "lindwurm", "resource-waste").Reason);
        Assert.Equal(0, result.Regression);
    }

    [Fact]
    public void MissingReportRowIsPrintedButNeverARegression()
    {
        var thresholds = Thresholds(
            [],
            [ActionRow("idle-free", "empyreal-arrow", "lower", 1.0)]);
        var report = Report(
            "lindwurm",
            Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
            Measured("dot-uptime", BardKpiDirection.Higher, 1.0, "ratio"));

        var result = Evaluate(report, thresholds);
        var row = Row(result, "lindwurm", "idle-free", "empyreal-arrow");
        Assert.Equal(BardKpiGate.MissingStatus, row.Status);
        Assert.Equal(BardKpiGate.ReasonMissing, row.Reason);
        Assert.Equal(0, result.Regression);
        Assert.Equal(1, result.Missing);
        Assert.Equal(0, result.Skip);
    }

    [Fact]
    public void HardItemsAreAlwaysJudged()
    {
        var thresholds = Thresholds([]);

        var violations = Evaluate(
            Report("lindwurm", Measured("control-violations", BardKpiDirection.Lower, 1, "count")),
            thresholds);
        Assert.Equal(BardKpiGate.RegressionStatus,
            Row(violations, "lindwurm", "control-violations", judge: BardKpiGate.HardJudge).Status);

        var dot = Evaluate(
            Report("lindwurm", Measured("dot-uptime", BardKpiDirection.Higher, 0.94, "ratio")),
            thresholds);
        Assert.Equal(BardKpiGate.RegressionStatus,
            Row(dot, "lindwurm", "dot-uptime", judge: BardKpiGate.HardJudge).Status);
    }

    [Fact]
    public void DotBlockedScenariosSkipTheDotUptimeHardItem()
    {
        var result = Evaluate(
            Report("dot-locked", Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
                Measured("dot-uptime", BardKpiDirection.Higher, 0, "ratio")),
            Thresholds([]),
            dotBlocked: true);

        var row = Row(result, "dot-locked", "dot-uptime", judge: BardKpiGate.HardJudge);
        Assert.Equal(BardKpiGate.SkipStatus, row.Status);
        Assert.Equal(BardKpiGate.ReasonDotBlocked, row.Reason);
        Assert.Equal(0, result.Regression);
    }

    [Fact]
    public void SyntheticScenariosPrintNoReference()
    {
        var result = Evaluate(
            Report("free", Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
                Measured("dot-uptime", BardKpiDirection.Higher, 1.0, "ratio")),
            Thresholds([]));

        var noReference = Row(result, "free", "*");
        Assert.Equal(BardKpiGate.NoReferenceStatus, noReference.Status);
        Assert.Equal(BardKpiGate.ReasonSynthetic, noReference.Reason);
        // 硬项照样判（free 的 DoT 没关）。
        Assert.Equal(BardKpiGate.PassStatus, Row(result, "free", "dot-uptime", judge: BardKpiGate.HardJudge).Status);
        Assert.Equal(0, result.Regression);
    }

    [Fact]
    public void FailOnRegressionControlsTheExitCode()
    {
        var thresholds = Thresholds([MetricRow("idle-free", "lower", 1.0)]);
        var regression = new BardKpiGateScenario(
            "lindwurm",
            Report("lindwurm", Measured("idle-free", BardKpiDirection.Lower, 2.0, "casts")),
            DotBlocked: false);
        var healthy = new BardKpiGateScenario(
            "lindwurm",
            Report("lindwurm", Measured("idle-free", BardKpiDirection.Lower, 0.5, "casts")),
            DotBlocked: false);

        // 只读：有回归也退出 0；判红：回归 → 1；无回归 → 0。
        Assert.Equal(0, KpiCommand.RunGate([regression], thresholds, failOnRegression: false));
        Assert.Equal(1, KpiCommand.RunGate([regression], thresholds, failOnRegression: true));
        Assert.Equal(0, KpiCommand.RunGate([healthy], thresholds, failOnRegression: true));
    }

    [Fact]
    public void ThresholdDiscoveryNeedsExactlyOneFile()
    {
        using var directory = new TemporaryDirectory();
        Assert.Empty(KpiGateThresholdsFile.Discover(directory.Path));
        Assert.Throws<InvalidDataException>(() => KpiGateThresholdsFile.LoadFromDirectory(directory.Path));

        var first = Path.Combine(directory.Path, "thresholds-7.5.json");
        File.WriteAllText(first, Thresholds([MetricRow("idle-free", "lower", 1.0)]).ToJson());
        Assert.Single(KpiGateThresholdsFile.Discover(directory.Path));
        Assert.Equal("lindwurm", KpiGateThresholdsFile.LoadFromDirectory(directory.Path).Fights[0].Fight);

        File.WriteAllText(Path.Combine(directory.Path, "thresholds-9.9.json"), File.ReadAllText(first));
        Assert.Equal(2, KpiGateThresholdsFile.Discover(directory.Path).Count);
        Assert.Throws<InvalidDataException>(() => KpiGateThresholdsFile.LoadFromDirectory(directory.Path));
    }

    [Fact]
    public void ABadThresholdsFileIsRejectedWithArgumentError()
    {
        using var directory = new TemporaryDirectory();
        var bad = Path.Combine(directory.Path, "bad-thresholds.json");
        File.WriteAllText(bad, "{ nope");
        Assert.Throws<InvalidDataException>(() => KpiGateThresholdsFile.LoadFile(bad));

        // 真实分发链：坏阈值在跑 episode 之前就以退出码 2 结束。
        Assert.Equal(2, Program.Main(
            ["eval", "kpi", "--allow-research", "--schedule=free", $"--thresholds={bad}"]));
    }

    [Fact]
    public void BelowMeanUsesTheConfidenceInterval()
    {
        var thresholds = Thresholds(
        [
            MetricRow("dot-uptime", "higher", 0.988, ci95Low: 0.984943, ci95High: 0.990686),
            MetricRow("idle-free", "lower", 1.0, ci95Low: 0.9, ci95High: 1.1),
        ]);
        var control = Measured("control-violations", BardKpiDirection.Lower, 0, "count");

        // higher：比 R 差、但仍在 ci95Low 之上 → BELOW-MEAN，判红不触发。
        var belowHigher = Report("lindwurm",
            Measured("dot-uptime", BardKpiDirection.Higher, 0.987179, "ratio"),
            Measured("idle-free", BardKpiDirection.Lower, 0.9, "casts"),
            control);
        var higherResult = Evaluate(belowHigher, thresholds);
        Assert.Equal(BardKpiGate.BelowMeanStatus, Row(higherResult, "lindwurm", "dot-uptime").Status);
        Assert.Equal(BardKpiGate.ReasonWithinCi, Row(higherResult, "lindwurm", "dot-uptime").Reason);
        Assert.Equal(0, KpiCommand.RunGate(
            [new BardKpiGateScenario("lindwurm", belowHigher, DotBlocked: false)], thresholds, failOnRegression: true));

        // higher：比 ci95Low 更差 → REGRESSION → 退出 1。
        var worseHigher = Report("lindwurm",
            Measured("dot-uptime", BardKpiDirection.Higher, 0.98, "ratio"),
            Measured("idle-free", BardKpiDirection.Lower, 0.9, "casts"),
            control);
        Assert.Equal(BardKpiGate.RegressionStatus, Row(Evaluate(worseHigher, thresholds), "lindwurm", "dot-uptime").Status);
        Assert.Equal(1, KpiCommand.RunGate(
            [new BardKpiGateScenario("lindwurm", worseHigher, DotBlocked: false)], thresholds, failOnRegression: true));

        // lower：比 R 差、但仍在 ci95High 之下 → BELOW-MEAN；超出 → REGRESSION。
        var belowLower = Report("lindwurm",
            Measured("dot-uptime", BardKpiDirection.Higher, 0.99, "ratio"),
            Measured("idle-free", BardKpiDirection.Lower, 1.05, "casts"),
            control);
        Assert.Equal(BardKpiGate.BelowMeanStatus, Row(Evaluate(belowLower, thresholds), "lindwurm", "idle-free").Status);
        var worseLower = Report("lindwurm",
            Measured("dot-uptime", BardKpiDirection.Higher, 0.99, "ratio"),
            Measured("idle-free", BardKpiDirection.Lower, 1.2, "casts"),
            control);
        Assert.Equal(BardKpiGate.RegressionStatus, Row(Evaluate(worseLower, thresholds), "lindwurm", "idle-free").Status);
    }

    [Fact]
    public void MissingConfidenceIntervalFallsBackToThePointComparison()
    {
        var thresholds = Thresholds([MetricRow("idle-free", "lower", 1.0)]);
        var report = Report("lindwurm",
            Measured("idle-free", BardKpiDirection.Lower, 1.1, "casts"),
            Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
            Measured("dot-uptime", BardKpiDirection.Higher, 1.0, "ratio"));

        var row = Row(Evaluate(report, thresholds), "lindwurm", "idle-free");
        Assert.Equal(BardKpiGate.RegressionStatus, row.Status);
        Assert.Equal(BardKpiGate.ReasonCiMissing, row.Reason);
    }

    [Fact]
    public void FourSyntheticScenariosProduceThreeRowsEach()
    {
        var scenarios = new List<BardKpiGateScenario>
        {
            new("free",
                Report("free", Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
                    Measured("dot-uptime", BardKpiDirection.Higher, 1.0, "ratio")), DotBlocked: false),
            new("burst-locked",
                Report("burst-locked", Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
                    Measured("dot-uptime", BardKpiDirection.Higher, 0.99, "ratio")), DotBlocked: false),
            new("dot-locked",
                Report("dot-locked", Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
                    Measured("dot-uptime", BardKpiDirection.Higher, 0, "ratio")), DotBlocked: true),
            new("banned",
                Report("banned", Measured("control-violations", BardKpiDirection.Lower, 0, "count"),
                    Measured("dot-uptime", BardKpiDirection.Higher, 0.98, "ratio")), DotBlocked: false),
        };

        var result = BardKpiGate.Evaluate(scenarios, Thresholds([]));
        Assert.Equal(12, result.Rows.Count);
        Assert.Equal(4, result.NoReference);
        Assert.Equal(0, result.Regression);
        Assert.Equal(1, result.Skip); // dot-locked 的 dot-uptime 硬项
    }

    [Fact]
    public void GateFlagsAreRejectedOutsideEvalKpi()
    {
        Assert.Equal(2, Program.Main(["eval", "kpi-reference", "--thresholds=config/thresholds-7.5.json"]));
        Assert.Equal(2, Program.Main(
        [
            "eval", "kpi-thresholds", "--summary=unused.json", "--version=7.5", "--generated-on=2026-10-26",
            "--fail-on-regression",
        ]));
        Assert.Equal(2, Program.Main(["eval", "--thresholds=config/thresholds-7.5.json"]));
    }

    [Fact]
    public void BadThresholdShapesAreRejected()
    {
        using var directory = new TemporaryDirectory();
        var hash = BardKpiCalculator.FormulaSurfaceHash();
        var cases = new (string Name, string Json)[]
        {
            ("fights-null", $"{{\"schema\":\"brd-thresholds-v1\",\"version\":1,\"formulaHash\":\"{hash}\",\"fights\":null}}"),
            ("fights-empty", $"{{\"schema\":\"brd-thresholds-v1\",\"version\":1,\"formulaHash\":\"{hash}\",\"fights\":[]}}"),
            ("metrics-null", $"{{\"schema\":\"brd-thresholds-v1\",\"version\":1,\"formulaHash\":\"{hash}\",\"fights\":[{{\"fight\":\"lindwurm\",\"metrics\":null}}]}}"),
        };
        for (var index = 0; index < cases.Length; index++)
        {
            var path = Path.Combine(directory.Path, cases[index].Name + ".json");
            File.WriteAllText(path, cases[index].Json);
            Assert.Throws<InvalidDataException>(() => KpiGateThresholdsFile.LoadFile(path));
        }

        // 一条走真实分发链，确认退出码 2。
        var emptyPath = Path.Combine(directory.Path, "empty-fights.json");
        File.WriteAllText(emptyPath, cases[1].Json);
        Assert.Equal(2, Program.Main(
            ["eval", "kpi", "--allow-research", "--schedule=free", $"--thresholds={emptyPath}"]));
    }
}
