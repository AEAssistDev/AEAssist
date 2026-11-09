using System;
using System.IO;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// >5% 偏差 ledger与审计：前者是"每条偏差必须有人判过"，后者是把判定机器化。
// 全部用合成阈值与合成 `BardKpiReport`，不跑世界；文件用例只碰 `TemporaryDirectory` 与仓库里的真ledger。
public class BardKpiDeviationLedgerTests
{
    private static BardKpiMetric Measured(string id, BardKpiDirection direction, double value) =>
        BardKpiMetric.Measured(id, direction, value, "count");

    private static BardKpiReport Report(string scenario, params BardKpiMetric[] metrics) => new()
    {
        Scenario = scenario,
        FormulaHash = BardKpiCalculator.FormulaSurfaceHash(),
        Metrics = metrics,
    };

    private static BardThresholdsMetric MetricRow(
        string id,
        string direction,
        double reference,
        string judge = BardThresholdsJudge.Metric) => new()
    {
        Id = id,
        Direction = direction,
        Unit = "count",
        Judge = judge,
        N = 20,
        R = reference,
        Ci95Low = reference,
        Ci95High = reference,
        Status = BardThresholds.MeasuredStatus,
    };

    private static BardThresholds Thresholds(params BardThresholdsMetric[] metrics) => new()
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
                PerAction = [],
            },
        ],
    };

    private static IReadOnlyList<BardKpiDeviation> Audit(
        BardKpiReport report,
        BardThresholds thresholds,
        BardKpiDeviationLedger? ledger = null) =>
        BardKpiDeviationAudit.Evaluate([new BardKpiGateScenario(report.Scenario, report, false)], thresholds, ledger);

    [Fact]
    public void ParseReadsVerdictsAndNotes()
    {
        var ledger = BardKpiDeviationLedger.Parse(
            """
            {
              "schema": "brd-kpi-deviation-v1",
              "version": 1,
              "thresholdPercent": 5,
              "entries": [
                { "fight": "lindwurm", "metric": "dot-snapshot-net", "verdict": "defect", "note": "续期没落进增伤窗" }
              ]
            }
            """);

        var entry = ledger.Find("lindwurm", "dot-snapshot-net");
        Assert.NotNull(entry);
        Assert.Equal(BardKpiDeviationVerdict.Defect, entry!.Verdict);
        Assert.Contains("续期", entry.Note, StringComparison.Ordinal);
        Assert.Equal(5, ledger.ThresholdPercent);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "schema": "other", "entries": [] }""")]
    [InlineData("""{ "schema": "brd-kpi-deviation-v1", "entries": [ { "fight": "", "metric": "x", "verdict": "defect", "note": "n" } ] }""")]
    [InlineData("""{ "schema": "brd-kpi-deviation-v1", "entries": [ { "fight": "lindwurm", "metric": "x", "verdict": "maybe", "note": "n" } ] }""")]
    [InlineData("""{ "schema": "brd-kpi-deviation-v1", "entries": [ { "fight": "lindwurm", "metric": "x", "verdict": "defect", "note": " " } ] }""")]
    [InlineData("""{ "schema": "brd-kpi-deviation-v1", "entries": [ { "fight": "lindwurm", "metric": "x", "verdict": "defect", "note": "a" }, { "fight": "lindwurm", "metric": "x", "verdict": "advantage", "note": "b" } ] }""")]
    public void ParseRejectsBrokenLedgers(string text) =>
        Assert.Throws<InvalidDataException>(() => BardKpiDeviationLedger.Parse(text));

    [Fact]
    public void TheRepositoryLedgerCoversEveryFightAndCitesAReason()
    {
        var ledger = BardKpiDeviationLedger.LoadDefault();
        Assert.True(ledger.Entries.Count >= 90, $"ledger entries = {ledger.Entries.Count}");

        foreach (var entry in ledger.Entries)
        {
            Assert.True(
                entry.Verdict is BardKpiDeviationVerdict.Definition or BardKpiDeviationVerdict.Advantage
                    or BardKpiDeviationVerdict.Defect,
                $"{entry.Fight}/{entry.Metric}: {entry.Verdict}");
            Assert.False(string.IsNullOrWhiteSpace(entry.Note), $"{entry.Fight}/{entry.Metric} has no note");
        }

        Assert.True(ledger.ThresholdPercent is > 0 and <= 100);
    }

    [Fact]
    public void AnExplainedDeviationPassesThroughWithItsVerdict()
    {
        var report = Report("lindwurm", Measured("dot-snapshot-net", BardKpiDirection.Higher, 90d));
        var thresholds = Thresholds(MetricRow("dot-snapshot-net", "higher", 100d));
        var ledger = BardKpiDeviationLedger.Parse(
            """
            {
              "schema": "brd-kpi-deviation-v1",
              "entries": [
                { "fight": "lindwurm", "metric": "dot-snapshot-net", "verdict": "defect", "note": "续期没落进窗" }
              ]
            }
            """);

        var rows = Audit(report, thresholds, ledger);
        var row = Assert.Single(rows);
        Assert.Equal(-10d, row.DeviationPercent, 6);
        Assert.True(row.Worse);
        Assert.Equal(BardKpiDeviationVerdict.Defect, row.Verdict);
        Assert.False(row.IsUnledgered);
        Assert.Empty(BardKpiDeviationAudit.Unledgered(rows));
    }

    [Fact]
    public void AnUnexplainedDeviationIsUnledgered()
    {
        var report = Report("lindwurm", Measured("dot-snapshot-net", BardKpiDirection.Higher, 90d));
        var thresholds = Thresholds(MetricRow("dot-snapshot-net", "higher", 100d));

        var rows = Audit(report, thresholds);
        var row = Assert.Single(rows);
        Assert.True(row.IsUnledgered);
        Assert.Null(row.Verdict);
        Assert.Single(BardKpiDeviationAudit.Unledgered(rows));
    }

    [Fact]
    public void DeviationsWithinFivePercentAreNotAudited()
    {
        var report = Report(
            "lindwurm",
            Measured("at-the-line", BardKpiDirection.Higher, 95d),
            Measured("inside-the-line", BardKpiDirection.Higher, 96d));
        var thresholds = Thresholds(
            MetricRow("at-the-line", "higher", 100d),
            MetricRow("inside-the-line", "higher", 100d));

        Assert.Empty(Audit(report, thresholds));
    }

    [Fact]
    public void AFivePercentImprovementStillNeedsAnEntry()
    {
        // ledger管的是"偏差"而不是"回归"：比参考好 5% 以上同样要有人判过，否则读数失去可比性。
        var report = Report("lindwurm", Measured("buff-covered-ogcds", BardKpiDirection.Higher, 120d));
        var thresholds = Thresholds(MetricRow("buff-covered-ogcds", "higher", 100d));

        var row = Assert.Single(Audit(report, thresholds));
        Assert.Equal(20d, row.DeviationPercent, 6);
        Assert.False(row.Worse);
        Assert.True(row.IsUnledgered);
    }
}
