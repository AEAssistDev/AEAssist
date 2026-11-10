using System.Text.Json;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// A6：相对门槛（`eval kpi-thresholds`）。测试只喂合成汇总——不读真缓存、不写 `config/`，
// 落盘用例全部走 `TemporaryDirectory`。钉的四件事：样本下限、判定粒度表、状态机、bootstrap 的确定性。
public class BardKpiThresholdsTests
{
    // 合成值：`start` 起、每步 `step`，个数 `count`。测试不关心数值含义，只关心统计量。
    private static double[] Series(int count, double start = 1, double step = 1)
    {
        var values = new double[count];
        for (var index = 0; index < count; index++)
            values[index] = start + (index * step);
        return values;
    }

    // 用生产工厂造一行：它同时算 mean/min/max/median/p10/p90 与逐份 values（排序 + 6 位取整）。
    private static BardReferenceKpiMetricSummary Metric(
        string id,
        BardKpiDirection direction,
        string unit,
        double[] values,
        int untested = 0,
        int notApplicable = 0) =>
        BardReferenceKpiMetricSummary.From(
            id, unit, direction, [.. values], values.Length, untested, notApplicable);

    private static BardReferenceKpiActionSummary Action(string metric, string action, string unit, double[] values) =>
        BardReferenceKpiActionSummary.From(metric, action, unit, [.. values]);

    private static BardReferenceKpiSetSummary Set(
        string name,
        int samples,
        IReadOnlyList<BardReferenceKpiMetricSummary> metrics,
        IReadOnlyList<BardReferenceKpiActionSummary>? perAction = null) => new()
    {
        Name = name,
        Parses = 20,
        Considered = 20,
        Measured = samples,
        Missing = Math.Max(0, 20 - samples),
        Metrics = metrics,
        PerAction = perAction ?? [],
    };

    private static BardReferenceKpiSummary Summary(params BardReferenceKpiSetSummary[] sets) => new()
    {
        FormulaHash = BardKpiCalculator.FormulaSurfaceHash(),
        Sets = sets,
    };

    private static BardThresholds Calculate(
        BardReferenceKpiSummary summary,
        IReadOnlyList<string>? sets = null,
        IReadOnlyDictionary<string, string>? fightMap = null) =>
        BardThresholdsCalculator.Calculate(summary, "7.5", "2026-10-26", sets, fightMap);

    [Fact]
    public void TheSampleFloorIsTen()
    {
        // 9 份 → 不出线：r / min / max / CI 全 null（不是 0、不是拿 9 份硬算）。
        var nine = Metric("idle-free", BardKpiDirection.Lower, "casts", Series(9));
        // 10 份 → 出线。
        var ten = Metric("dot-uptime", BardKpiDirection.Higher, "ratio", Series(10, 0.9, 0.005));
        var fight = Calculate(Summary(Set("reference", samples: 10, [nine, ten]))).Fights[0];

        Assert.Equal(BardThresholds.MeasuredStatus, fight.Status);
        var below = fight.Metrics[0];
        Assert.Equal(BardThresholds.InsufficientSamplesStatus, below.Status);
        Assert.Equal(9, below.N);
        Assert.Null(below.R);
        Assert.Null(below.Min);
        Assert.Null(below.Max);
        Assert.Null(below.Ci95Low);
        Assert.Null(below.Ci95High);
        Assert.False(string.IsNullOrEmpty(below.Reason));

        var atFloor = fight.Metrics[1];
        Assert.Equal(BardThresholds.MeasuredStatus, atFloor.Status);
        Assert.Equal(10, atFloor.N);
        Assert.NotNull(atFloor.R);
        Assert.NotNull(atFloor.Ci95Low);
        Assert.NotNull(atFloor.Ci95High);
    }

    [Fact]
    public void AFightBelowTheFloorIsInsufficientSamples()
    {
        var metric = Metric("idle-free", BardKpiDirection.Lower, "casts", Series(9));
        var fight = Calculate(Summary(Set("reference", samples: 9, [metric]))).Fights[0];
        Assert.Equal(BardThresholds.InsufficientSamplesStatus, fight.Status);

        // 行级同样不出线：r / min / max / 两个 CI 都是 null（不是 0、不是 9 份的均值）。
        var row = fight.Metrics[0];
        Assert.Equal(BardThresholds.InsufficientSamplesStatus, row.Status);
        Assert.Equal(9, row.N);
        Assert.Null(row.R);
        Assert.Null(row.Min);
        Assert.Null(row.Max);
        Assert.Null(row.Ci95Low);
        Assert.Null(row.Ci95High);
    }

    [Fact]
    public void TheActionRowsFollowTheSameFloor()
    {
        var parent = Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20));
        var nine = Action("idle-free", "empyreal-arrow", "casts", Series(9));
        var ten = Action("idle-free", "sidewinder", "casts", Series(10, 0.1, 0.01));
        var fight = Calculate(Summary(Set("reference", samples: 20, [parent], [nine, ten]))).Fights[0];

        var below = fight.PerAction[0];
        Assert.Equal(BardThresholds.InsufficientSamplesStatus, below.Status);
        Assert.Null(below.R);
        Assert.Null(below.Ci95Low);

        var atFloor = fight.PerAction[1];
        Assert.Equal(BardThresholds.MeasuredStatus, atFloor.Status);
        Assert.NotNull(atFloor.R);
    }

    [Fact]
    public void EveryProxyMetricIsDemotedToDiagnostic()
    {
        // 改造方案 §5.1：23 条代理 KPI 全部降诊断，判红只留安全硬项。
        // 这些曾是 metric / per-action 判据，现在一律 none（读数仍保留在 thresholds 里）。
        foreach (var id in new[]
                 {
                     "burst-window-actions", "own-buff-align-share", "dot-uptime", "dot-snapshot-net",
                     "cd-skill-coverage", "buff-covered-gcds", "buff-covered-ogcds",
                     "idle-free", "idle-aligned", "dot-clip-per-min",
                     "empyreal-drift", "first-use-offset", "resource-waste",
                 })
        {
            Assert.Equal(BardThresholdsJudge.None, BardThresholdsJudge.ForMetric(id));
        }
    }

    [Fact]
    public void ActionRowsKeepTheirReadingButAreAllDemotedToDiagnostic()
    {
        // 改造方案 §5.1：父指标全部降诊断后，逐动作行也一律 judge = none（读数仍保留）。
        // 不可比动作（heartbreak-shot / rain-of-death）仍单独写死原因，用于归因报告。
        var metrics = new List<BardReferenceKpiMetricSummary>
        {
            Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20)),
            Metric("dot-snapshot-net", BardKpiDirection.Higher, "potency", Series(20, 100, 5)),
        };
        var perAction = new List<BardReferenceKpiActionSummary>
        {
            Action("idle-free", "empyreal-arrow", "casts", Series(20, 0.5, 0.02)),
            Action("idle-free", "heartbreak-shot", "casts", Series(20, 0.1, 0.01)),
            Action("idle-free", "rain-of-death", "casts", Series(20, 25, 0.1)),
            Action("dot-snapshot-net", "caustic-bite", "potency", Series(20, 250, 5)),
        };
        var fight = Calculate(Summary(Set("reference", samples: 20, metrics, perAction))).Fights[0];

        var arrow = fight.PerAction[0];
        Assert.Equal(BardThresholdsJudge.None, arrow.Judge);
        Assert.Equal(BardThresholds.MeasuredStatus, arrow.Status);
        Assert.Null(arrow.Reason);

        var heartbreak = fight.PerAction[1];
        Assert.Equal(BardThresholdsJudge.None, heartbreak.Judge);
        Assert.Equal(BardThresholds.MeasuredStatus, heartbreak.Status);
        Assert.NotNull(heartbreak.R);
        Assert.Equal(BardThresholdsJudge.IncomparableActionReason, heartbreak.Reason);

        var rain = fight.PerAction[2];
        Assert.Equal(BardThresholdsJudge.None, rain.Judge);
        Assert.NotNull(rain.R);
        Assert.Equal(BardThresholdsJudge.IncomparableActionReason, rain.Reason);

        // 非不可比动作：降诊断后也不判，但不写不可比原因。
        var caustic = fight.PerAction[3];
        Assert.Equal(BardThresholdsJudge.None, caustic.Judge);
        Assert.NotNull(caustic.R);
        Assert.Null(caustic.Reason);
    }

    [Fact]
    public void EveryStatusIsExplicitAndNeverAFakeZero()
    {
        var metrics = new List<BardReferenceKpiMetricSummary>
        {
            // 参考侧掩码：measured = 0 且 untested > 0，但世界侧能测。
            Metric("abc-uptime", BardKpiDirection.Higher, "ratio", [], untested: 20),
            // 两侧都未测：不是 masked，世界侧也没有观测面。
            Metric("muse-gcds", BardKpiDirection.Higher, "count", [], untested: 20),
            // 不适用：measured = 0 且 notApplicable > 0。
            Metric("wasted-burst-ms", BardKpiDirection.Lower, "ms", [], notApplicable: 20),
            // 只报：direction = report，没有单一 R。
            Metric("resource-waste", BardKpiDirection.Report, "count", []),
            // 样本不足。
            Metric("idle-free", BardKpiDirection.Lower, "casts", Series(5)),
            // 可用。
            Metric("dot-uptime", BardKpiDirection.Higher, "ratio", Series(20, 0.9, 0.001)),
        };
        var fight = Calculate(Summary(Set("reference", samples: 20, metrics))).Fights[0];

        Assert.Equal(BardThresholds.MaskedStatus, fight.Metrics[0].Status);
        Assert.Equal(BardThresholds.MaskedReason, fight.Metrics[0].Reason);
        Assert.Null(fight.Metrics[0].R);
        Assert.Equal(BardThresholds.UntestedStatus, fight.Metrics[1].Status);
        Assert.Equal(BardThresholds.UntestedReason, fight.Metrics[1].Reason);
        Assert.Null(fight.Metrics[1].R);
        Assert.NotEqual(BardThresholds.MaskedReason, BardThresholds.UntestedReason);

        Assert.Equal(BardThresholds.NotApplicableStatus, fight.Metrics[2].Status);
        Assert.Equal(BardThresholds.NotApplicableReason, fight.Metrics[2].Reason);
        Assert.Null(fight.Metrics[2].R);

        Assert.Equal(BardThresholds.ReportOnlyStatus, fight.Metrics[3].Status);
        Assert.Equal(BardThresholds.ReportOnlyReason, fight.Metrics[3].Reason);
        Assert.Null(fight.Metrics[3].R);

        Assert.Equal(BardThresholds.InsufficientSamplesStatus, fight.Metrics[4].Status);
        Assert.Equal(BardThresholds.InsufficientSamplesReason, fight.Metrics[4].Reason);

        Assert.Equal(BardThresholds.MeasuredStatus, fight.Metrics[5].Status);
        Assert.Null(fight.Metrics[5].Reason);
    }

    [Fact]
    public void ASummaryThatDoesNotMatchTheCalculatorIsRejected()
    {
        var ok = Summary(Set("reference", samples: 20,
            [Metric("dot-uptime", BardKpiDirection.Higher, "ratio", Series(20, 0.9, 0.001))]));

        var versionOne = new BardReferenceKpiSummary
        {
            Version = 1,
            FormulaHash = ok.FormulaHash,
            Sets = ok.Sets,
        };
        Assert.Throws<ArgumentException>(() => Calculate(versionOne));

        var badHash = new BardReferenceKpiSummary
        {
            FormulaHash = "deadbeef",
            Sets = ok.Sets,
        };
        Assert.Throws<ArgumentException>(() => Calculate(badHash));
    }

    [Fact]
    public void ValuesThatDisagreeWithTheMeanAreRejected()
    {
        // 手写一行（不走工厂）：mean 与 values 不同源，必须当场抛。
        var badMean = new BardReferenceKpiMetricSummary
        {
            Id = "idle-free",
            Unit = "casts",
            Direction = "lower",
            N = 10,
            Measured = 10,
            Untested = 0,
            NotApplicable = 0,
            Mean = 99,
            Min = 1,
            Max = 10,
            Median = 5.5,
            P10 = 1,
            P90 = 10,
            Values = Series(10),
        };
        Assert.Throws<InvalidDataException>(
            () => Calculate(Summary(Set("reference", samples: 20, [badMean]))));

        // n > 0 但没有 values：version 2 的输入缺字段，同样不许猜。
        var noValues = new BardReferenceKpiMetricSummary
        {
            Id = "idle-free",
            Unit = "casts",
            Direction = "lower",
            N = 10,
            Measured = 10,
            Untested = 0,
            NotApplicable = 0,
            Mean = 5.5,
            Min = 1,
            Max = 10,
            Median = 5.5,
            P10 = 1,
            P90 = 10,
        };
        Assert.Throws<InvalidDataException>(
            () => Calculate(Summary(Set("reference", samples: 20, [noValues]))));

        // min / max 也必须与逐份值同源：把 min 改成 0（values 从 1 起）同样当场抛。
        var badMin = new BardReferenceKpiMetricSummary
        {
            Id = "idle-free",
            Unit = "casts",
            Direction = "lower",
            N = 10,
            Measured = 10,
            Untested = 0,
            NotApplicable = 0,
            Mean = 5.5,
            Min = 0,
            Max = 10,
            Median = 5.5,
            P10 = 1,
            P90 = 10,
            Values = Series(10),
        };
        Assert.Throws<InvalidDataException>(
            () => Calculate(Summary(Set("reference", samples: 20, [badMin]))));
    }

    [Fact]
    public void TheSetFilterAndFightMapAreStrict()
    {
        var summary = Summary(
            Set("reference", samples: 20,
                [Metric("dot-uptime", BardKpiDirection.Higher, "ratio", Series(20, 0.9, 0.001))]),
            Set("reference-101", samples: 20,
                [Metric("dot-uptime", BardKpiDirection.Higher, "ratio", Series(20, 0.8, 0.001))]));

        var onlyReference = Calculate(summary, sets: ["reference"]);
        Assert.Single(onlyReference.Fights);
        Assert.Equal("lindwurm", onlyReference.Fights[0].Fight);

        // 集不在汇总里：抛，不静默少一集。
        Assert.Throws<ArgumentException>(() => Calculate(summary, sets: ["unknown"]));

        // 集不在映射里：抛，不猜副本。
        var partialMap = new Dictionary<string, string>(StringComparer.Ordinal) { ["reference"] = "lindwurm" };
        Assert.Throws<ArgumentException>(() => Calculate(summary, fightMap: partialMap));
    }

    [Fact]
    public void TheBootstrapIsDeterministicAndBracketsTheMean()
    {
        var values = Series(20, 25, 0.5);
        var seed = BardBootstrap.SeedFor("lindwurm|idle-free");
        var first = BardBootstrap.MeanConfidenceInterval(values, seed);
        var second = BardBootstrap.MeanConfidenceInterval(values, seed);
        Assert.Equal(first.Low, second.Low);
        Assert.Equal(first.High, second.High);

        var mean = values.Average();
        Assert.True(first.Low <= mean);
        Assert.True(mean <= first.High);

        // 换行键就换种子：不同指标的 CI 不应被同一条流绑在一起（这里只钉"种子由键派生"）。
        Assert.NotEqual(seed, BardBootstrap.SeedFor("lindwurm|dot-uptime"));
    }

    [Fact]
    public void TheConfidenceIntervalDoesNotDependOnRowOrder()
    {
        var first = Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20, 20, 0.7));
        var second = Metric("dot-uptime", BardKpiDirection.Higher, "ratio", Series(20, 0.95, 0.002));
        var forward = Calculate(Summary(Set("reference", samples: 20, [first, second]))).Fights[0];
        var reversed = Calculate(Summary(Set("reference", samples: 20, [second, first]))).Fights[0];

        var forwardIdle = forward.Metrics.First(metric => metric.Id == "idle-free");
        var reversedIdle = reversed.Metrics.First(metric => metric.Id == "idle-free");
        Assert.Equal(forwardIdle.R, reversedIdle.R);
        Assert.Equal(forwardIdle.Ci95Low, reversedIdle.Ci95Low);
        Assert.Equal(forwardIdle.Ci95High, reversedIdle.Ci95High);
    }

    [Fact]
    public void TheTwoSampleDifferenceIsDeterministic()
    {
        var left = Series(20, 10, 0.3);
        var right = Series(20, 10.5, 0.4);
        var seed = BardBootstrap.SeedFor("lindwurm|against|idle-free");
        var first = BardBootstrap.MeanDifferenceConfidenceInterval(left, right, seed);
        var second = BardBootstrap.MeanDifferenceConfidenceInterval(left, right, seed);
        Assert.Equal(first.Low, second.Low);
        Assert.Equal(first.High, second.High);
        Assert.True(first.Low <= first.High);
    }

    [Fact]
    public void TheSummaryCarriesSortedPerParseValues()
    {
        var measured = Metric("idle-free", BardKpiDirection.Lower, "casts", [3, 1, 2]);
        var masked = Metric("abc-uptime", BardKpiDirection.Higher, "ratio", [], untested: 20);
        var summary = Summary(Set("reference", samples: 20, [measured, masked], [
            Action("idle-free", "sidewinder", "casts", [0.3, 0.1, 0.2]),
        ]));

        using var document = JsonDocument.Parse(summary.ToJson());
        Assert.Equal(BardReferenceKpiSummary.SchemaVersion, document.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(2, BardReferenceKpiSummary.SchemaVersion);

        var set = document.RootElement.GetProperty("sets")[0];
        var values = set.GetProperty("metrics")[0].GetProperty("values");
        Assert.Equal(3, values.GetArrayLength());
        Assert.Equal(1, values[0].GetDouble());
        Assert.Equal(2, values[1].GetDouble());
        Assert.Equal(3, values[2].GetDouble());

        // n = 0：空数组（不是 null、不是 0）。
        Assert.Equal(0, set.GetProperty("metrics")[1].GetProperty("values").GetArrayLength());

        var actionValues = set.GetProperty("perAction")[0].GetProperty("values");
        Assert.Equal(3, actionValues.GetArrayLength());
        Assert.Equal(0.1, actionValues[0].GetDouble(), 6);
    }

    [Fact]
    public void TheCommandWritesIdenticalBytesToBothPathsAndIsRepeatable()
    {
        using var directory = new TemporaryDirectory();
        var summary = Summary(Set("reference", samples: 20,
            [Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20, 20, 0.7))]));
        var summaryPath = Path.Combine(directory.Path, "summary.json");
        File.WriteAllText(summaryPath, summary.ToJson());

        var firstOut = Path.Combine(directory.Path, "first-out.json");
        var firstConfig = Path.Combine(directory.Path, "first-config.json");
        var secondOut = Path.Combine(directory.Path, "second-out.json");
        var secondConfig = Path.Combine(directory.Path, "second-config.json");

        Assert.Equal(0, RunCommand(summaryPath, firstOut, firstConfig));
        Assert.Equal(0, RunCommand(summaryPath, secondOut, secondConfig));

        var firstText = File.ReadAllText(firstOut);
        Assert.Equal(firstText, File.ReadAllText(firstConfig));
        Assert.Equal(firstText, File.ReadAllText(secondOut));
        Assert.Equal(firstText, File.ReadAllText(secondConfig));

        var thresholds = BardThresholds.FromJson(firstText);
        Assert.Equal(BardThresholds.SchemaName, thresholds.Schema);
        Assert.Equal(BardThresholds.SchemaVersion, thresholds.Version);
        Assert.Equal("7.5", thresholds.GameVersion);
        Assert.Equal("2026-10-26", thresholds.GeneratedOn);
        Assert.Equal(BardKpiCalculator.FormulaVersion, thresholds.FormulaVersion);
        Assert.Equal(BardKpiCalculator.FormulaSurfaceHash(), thresholds.FormulaHash);
        Assert.Equal(BardThresholds.MinimumSamples, thresholds.MinSamples);
        Assert.Equal(BardBootstrap.Resamples, thresholds.Bootstrap.Resamples);
        Assert.Equal(BardBootstrap.Level, thresholds.Bootstrap.Level, 6);
    }

    [Fact]
    public void TheCommandRequiresGeneratedOn()
    {
        using var directory = new TemporaryDirectory();
        var summary = Summary(Set("reference", samples: 20,
            [Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20))]));
        var summaryPath = Path.Combine(directory.Path, "summary.json");
        File.WriteAllText(summaryPath, summary.ToJson());

        var options = CliOptions.Parse(
            ["eval", "kpi-thresholds", $"--summary={summaryPath}", "--version=7.5"]);
        Assert.Throws<ArgumentException>(() => ThresholdsCommand.Run(options));

        // 真实分发链的退出码：`Program.Main` 把参数错映射成 2（不是 0、不是 1）。
        Assert.Equal(2, Program.Main(["eval", "kpi-thresholds", $"--summary={summaryPath}", "--version=7.5"]));
    }

    [Fact]
    public void PerActionRowsAreOrderedByMetricThenAction()
    {
        var metrics = new List<BardReferenceKpiMetricSummary>
        {
            Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20)),
            Metric("dot-clip-per-min", BardKpiDirection.Lower, "seconds/min", Series(20, 8, 0.1)),
        };
        // 故意打乱输入顺序：输出必须按「父指标契约顺序 + 动作键 ordinal」重排。
        var perAction = new List<BardReferenceKpiActionSummary>
        {
            Action("dot-clip-per-min", "stormbite", "seconds/min", Series(20, 8, 0.1)),
            Action("idle-free", "sidewinder", "casts", Series(20, 0.3, 0.01)),
            Action("dot-clip-per-min", "caustic-bite", "seconds/min", Series(20, 9, 0.1)),
            Action("idle-free", "empyreal-arrow", "casts", Series(20, 0.8, 0.01)),
            Action("idle-free", "rain-of-death", "casts", Series(20, 25, 0.1)),
        };
        var fight = Calculate(Summary(Set("reference", samples: 20, metrics, perAction))).Fights[0];

        var keys = new List<string>(fight.PerAction.Count);
        for (var index = 0; index < fight.PerAction.Count; index++)
            keys.Add(fight.PerAction[index].Metric + "/" + fight.PerAction[index].Action);
        Assert.Equal(
            new[]
            {
                "idle-free/empyreal-arrow",
                "idle-free/rain-of-death",
                "idle-free/sidewinder",
                "dot-clip-per-min/caustic-bite",
                "dot-clip-per-min/stormbite",
            },
            keys);
    }

    [Fact]
    public void TheAgainstSummaryV2UsesTwoSamplesAndBracketsZero()
    {
        using var directory = new TemporaryDirectory();
        var summary = Summary(Set("reference", samples: 20,
            [Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20, 20, 0.7))]));
        var path = Path.Combine(directory.Path, "summary-v2.json");
        File.WriteAllText(path, summary.ToJson());

        var against = ThresholdsCommand.LoadAgainst(path);
        Assert.Equal("two-sample", against.Mode);
        Assert.NotNull(against.OldSummary);
        Assert.Null(against.OldThresholds);

        // 自比较：点差 0，两样本 CI 必须包住 0（同一条确定性随机流）。
        var values = summary.Sets[0].Metrics[0].Values;
        var seed = BardBootstrap.SeedFor("lindwurm|against|idle-free");
        var (low, high) = BardBootstrap.MeanDifferenceConfidenceInterval(values, values, seed);
        Assert.True(low <= 0);
        Assert.True(high >= 0);
    }

    [Fact]
    public void TheAgainstV1SummaryFallsBackToPointDifferences()
    {
        using var directory = new TemporaryDirectory();
        var summary = Summary(Set("reference", samples: 20,
            [Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20, 20, 0.7))]));
        var versionOne = new BardReferenceKpiSummary
        {
            Version = 1,
            FormulaHash = summary.FormulaHash,
            Sets = summary.Sets,
        };
        var path = Path.Combine(directory.Path, "summary-v1.json");
        File.WriteAllText(path, versionOne.ToJson());

        var against = ThresholdsCommand.LoadAgainst(path);
        Assert.Equal("no-samples", against.Mode);
        Assert.NotNull(against.OldSummary);
        Assert.Null(against.OldThresholds);
    }

    [Fact]
    public void TheAgainstThresholdsJsonFallsBackToPointDifferences()
    {
        using var directory = new TemporaryDirectory();
        var summary = Summary(Set("reference", samples: 20,
            [Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20, 20, 0.7))]));
        var thresholds = Calculate(summary);
        var path = Path.Combine(directory.Path, "thresholds.json");
        File.WriteAllText(path, thresholds.ToJson());

        var against = ThresholdsCommand.LoadAgainst(path);
        Assert.Equal("no-samples", against.Mode);
        Assert.Null(against.OldSummary);
        Assert.NotNull(against.OldThresholds);
    }

    [Fact]
    public void BadJsonFilesAreExitCodeTwoAndWriteNothing()
    {
        using var directory = new TemporaryDirectory();
        var summary = Summary(Set("reference", samples: 20,
            [Metric("idle-free", BardKpiDirection.Lower, "casts", Series(20))]));
        var goodSummary = Path.Combine(directory.Path, "summary.json");
        File.WriteAllText(goodSummary, summary.ToJson());

        // 坏 summary：不是合法 JSON。
        var badSummary = Path.Combine(directory.Path, "bad-summary.json");
        File.WriteAllText(badSummary, "{ not json");
        Assert.Equal(2, Program.Main(
        [
            "eval", "kpi-thresholds", $"--summary={badSummary}", "--version=7.5", "--generated-on=2026-10-26",
        ]));

        // 坏 --against：非对象根（JsonDocument 会抛 InvalidOperationException）+ 坏 JSON（JsonException）。
        var outPath = Path.Combine(directory.Path, "never-out.json");
        var configPath = Path.Combine(directory.Path, "never-config.json");
        var badAgainst = Path.Combine(directory.Path, "bad-against.json");
        File.WriteAllText(badAgainst, "[1, 2, 3]");
        Assert.Equal(2, Program.Main(
        [
            "eval", "kpi-thresholds", $"--summary={goodSummary}", "--version=7.5", "--generated-on=2026-10-26",
            $"--against={badAgainst}", $"--out={outPath}", $"--config-out={configPath}",
        ]));
        Assert.False(File.Exists(outPath));
        Assert.False(File.Exists(configPath));

        File.WriteAllText(badAgainst, "{ broken");
        Assert.Equal(2, Program.Main(
        [
            "eval", "kpi-thresholds", $"--summary={goodSummary}", "--version=7.5", "--generated-on=2026-10-26",
            $"--against={badAgainst}", $"--out={outPath}", $"--config-out={configPath}",
        ]));
        Assert.False(File.Exists(outPath));
        Assert.False(File.Exists(configPath));
    }

    private static int RunCommand(string summaryPath, string outPath, string configPath)
    {
        var options = CliOptions.Parse(
        [
            "eval", "kpi-thresholds", $"--summary={summaryPath}", "--version=7.5", "--generated-on=2026-10-26",
            $"--out={outPath}", $"--config-out={configPath}",
        ]);
        return ThresholdsCommand.Run(options);
    }
}
