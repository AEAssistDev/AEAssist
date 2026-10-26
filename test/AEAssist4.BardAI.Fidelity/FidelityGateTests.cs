using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AEAssist4.BardAI.Trainer;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>
/// B6 对齐器与门的单元测试：窗口 ±1 跳容差、buff 刷新不切段、identity / shift300 两条控制组、
/// 阈值文件校验、以及两次测量产出的报告逐字节相同。
///
/// 不读仓库里的真实缓存：合成数据集写在临时目录，日课（机制 profile / 时间轴）仍走仓库源码路径——
/// 那是数据文件，不是 artifacts。
/// </summary>
public sealed class FidelityGateTests
{
    private const uint BattleVoice = 141;
    private const uint CausticBite = 1_200;
    private const uint Stormbite = 1_201;
    private const long BossActor = 46;

    static FidelityGateTests() => TrainingWorld.Configure(allowResearch: true);

    [Fact]
    public void DotWindowAcceptsOneTickDifferenceButRejectsTwo()
    {
        var window = new FidelityDotWindow(CausticBite, BossActor, 0, 30_000);
        var logTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000, 12_000, 15_000, 18_000, 21_000, 24_000, 27_000);

        var nineWorldTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000, 12_000, 15_000, 18_000, 21_000, 24_000, 27_000 + 280);
        var passed = FidelityMeasurement.MeasureDotWindows([window], logTicks, nineWorldTicks, BossActor);
        Assert.Equal(1, passed.Windows);
        Assert.Equal(1, passed.Passed);
        Assert.Equal(0, passed.CoverageDeficit);

        // 少两跳：|world - log| = 2，超出 ±1 的跳数容差 -> coverage-shortfall。
        var sevenWorldTicks = Ticks(CausticBite, BossActor, 3_000, 6_000, 9_000, 12_000, 15_000, 18_000, 21_000);
        var failed = FidelityMeasurement.MeasureDotWindows([window], logTicks, sevenWorldTicks, BossActor);
        Assert.Equal(1, failed.Windows);
        Assert.Equal(0, failed.Passed);
        Assert.Equal(1, failed.CoverageDeficit);
        Assert.Equal(-2, Assert.Single(failed.TickCountDelta).Delta);
    }

    [Fact]
    public void DotWindowWithTheRightTickCountButWrongTimesIsAttributedToTiming()
    {
        var window = new FidelityDotWindow(Stormbite, BossActor, 0, 30_000);
        var logTicks = Ticks(Stormbite, BossActor, 3_000, 6_000, 9_000, 12_000);
        // 跳数相同，但每一跳都晚 400 ms（超出 ±100 ms），且只有 0 跳能配上。
        var worldTicks = Ticks(Stormbite, BossActor, 3_400, 6_400, 9_400, 12_400);
        var match = FidelityMeasurement.MeasureDotWindows([window], logTicks, worldTicks, BossActor);
        Assert.Equal(0, match.Passed);
        Assert.Equal(1, match.Timing);
        Assert.Equal(0, match.CoverageDeficit);
        Assert.Equal(0, match.CoverageExcess);
    }

    [Fact]
    public void DotWindowsOnAddsAreReportedSeparatelyAndExcludedFromTheGate()
    {
        var bossWindow = new FidelityDotWindow(Stormbite, BossActor, 0, 30_000);
        var addWindow = new FidelityDotWindow(Stormbite, 99, 0, 30_000);
        var logTicks = Ticks(Stormbite, BossActor, 3_000, 6_000).Concat(Ticks(Stormbite, 99, 3_000, 6_000)).ToArray();
        var worldTicks = Ticks(Stormbite, BossActor, 3_000, 6_000);
        var match = FidelityMeasurement.MeasureDotWindows([bossWindow, addWindow], logTicks, worldTicks, BossActor);
        Assert.Equal(1, match.Windows);
        Assert.Equal(1, match.Passed);
        Assert.Equal(1, match.OffTargetWindows);
        Assert.Equal(2, match.OffTargetLogTicks);
    }

    [Fact]
    public void BuffRefreshDoesNotSplitTheInterval()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH1", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(3_000, "refreshbuff", BattleVoice, target: 1),
                BuffEvent(9_000, "removebuff", BattleVoice, target: 1));
            var parse = SyntheticSequence("SYNTH1");
            var log = FidelityLogEvents.Load(root, parse);

            var interval = Assert.Single(log.BuffIntervals);
            Assert.Equal((BattleVoice, 1_000L, 9_000L, true),
                (interval.StatusId, interval.StartMs, interval.EndMs, interval.StartObserved));

            var match = FidelityMeasurement.MatchBuffIntervals(
                log.BuffIntervals, [new FidelityBuffInterval(BattleVoice, 1_050, 9_050)]);
            Assert.Equal(1, match.LogIntervals);
            Assert.Equal(1, match.Matched);
            Assert.Equal(0, match.StartUnobserved);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void BuffStartIsAnchoredToTheApplyingCastAndEndComparesDurations()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH5", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var parse = SyntheticSequence("SYNTH5");
            var log = FidelityLogEvents.Load(root, parse);

            var interval = Assert.Single(log.BuffIntervals);
            // SyntheticSequence 的 118 在 2000 ms；applybuff 在 1000 ms，向前 1000 ms 内没有 cast，
            // 所以这条是 unanchored 的。把 cast 铺到 400 ms 再测锚点。
            Assert.Null(interval.AnchoredStartMs);

            var anchoredParse = SyntheticSequence("SYNTH5");
            anchoredParse.Actions[1] = Action(400, 118, "ogcd");
            var anchored = FidelityLogEvents.Load(root, anchoredParse);
            var anchoredInterval = Assert.Single(anchored.BuffIntervals);
            Assert.Equal(400L, anchoredInterval.AnchoredStartMs);

            // 世界区间 [400, 18400)：起点对锚点 0 ms，时长与日志（18000 ms）一致 -> matched。
            var match = FidelityMeasurement.MatchAnchoredBuffIntervals(
                anchored.BuffIntervals, [new FidelityBuffInterval(BattleVoice, 400, 18_400)]);
            Assert.Equal(1, match.Anchored);
            Assert.Equal(1, match.Matched);
            Assert.Equal(0, match.DurationMismatch);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void BuffIntervalOpenedByARefreshOnlyIsNotCountedAsAMatch()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH2", 1, bard: 1,
                BuffEvent(2_000, "refreshbuff", BattleVoice, target: 1),
                BuffEvent(9_000, "removebuff", BattleVoice, target: 1));
            var parse = SyntheticSequence("SYNTH2");
            var log = FidelityLogEvents.Load(root, parse);

            var interval = Assert.Single(log.BuffIntervals);
            Assert.False(interval.StartObserved);

            var match = FidelityMeasurement.MatchBuffIntervals(
                log.BuffIntervals, [new FidelityBuffInterval(BattleVoice, 2_000, 9_000)]);
            Assert.Equal(0, match.LogIntervals);
            Assert.Equal(1, match.StartUnobserved);
            Assert.Equal(0, match.Matched);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData("""{"fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":0.9}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"unknown":{"cast":0.9,"dot":0.9,"buff":0.9}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":0.9,"extra":1.0}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":1.5}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v1","fights":{"lindwurm":{"cast":0.0,"dot":0.9,"buff":0.9}}}""")]
    [InlineData("""{"schema":"brd-fidelity-thresholds-v0","fights":{"lindwurm":{"cast":0.9,"dot":0.9,"buff":0.9}}}""")]
    public void ThresholdsFileValidationRejectsBadInput(string json)
    {
        Assert.Throws<InvalidDataException>(() => FidelityThresholds.Parse(json, "test"));
    }

    [Fact]
    public void ThresholdsFileAcceptsTheContractShape()
    {
        var thresholds = FidelityThresholds.Parse(
            """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.83,"dot":0.72,"buff":0.9}}}""",
            "test");
        var fight = thresholds.For("lindwurm");
        Assert.Equal(0.83, fight.Cast);
        Assert.Equal(0.72, fight.Dot);
        Assert.Equal(0.90, fight.Buff);
    }

    [Fact]
    public void IdentityControlPassesAndShift300ControlFails()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, SyntheticSequence("SYNTH3"));
            var request = new FidelityFightRequest(
                root, "synthetic", "lindwurm", new FidelityFightThresholds("lindwurm", 0.99, 0.95, 0.95));
            var measurement = FidelityFightRunner.Measure(request);

            Assert.True(measurement.Controls.IdentityCast.Passed,
                $"identity cast={measurement.Controls.IdentityCast.Rate}");
            Assert.True(measurement.Controls.IdentityDot.Passed,
                $"identity dot={measurement.Controls.IdentityDot.Rate}");
            Assert.True(measurement.Controls.ShiftCast.Passed,
                $"shift300 cast={measurement.Controls.ShiftCast.Rate}");
            Assert.True(measurement.Controls.ShiftCast.Rate < 0.5,
                $"shift300 cast should collapse, got {measurement.Controls.ShiftCast.Rate}");
            Assert.True(measurement.Controls.DotShift400.Passed,
                $"dotShift400 windows={measurement.Controls.DotShift400.Total}, rate={measurement.Controls.DotShift400.Rate}");
            Assert.True(measurement.Controls.DotShift50.Passed,
                $"dotShift50 windows={measurement.Controls.DotShift50.Total}, rate={measurement.Controls.DotShift50.Rate}");
            Assert.Equal(1d, measurement.Controls.DotShift50.Rate);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void DotWindowsWithNoLogTicksAreExcludedFromTheDenominator()
    {
        // 空窗口（有施加、但窗口内一条日志跳都没有）不能算 coverage-shortfall，也不能进分母。
        var empty = new FidelityDotWindow(Stormbite, BossActor, 0, 30_000);
        var filled = new FidelityDotWindow(CausticBite, BossActor, 30_000, 60_000);
        var logTicks = Ticks(CausticBite, BossActor, 33_000, 36_000);
        var worldTicks = Ticks(Stormbite, BossActor, 3_000, 6_000)
            .Concat(Ticks(CausticBite, BossActor, 33_000, 36_000))
            .ToArray();

        var match = FidelityMeasurement.MeasureDotWindows([empty, filled], logTicks, worldTicks, BossActor);
        Assert.Equal(1, match.Windows);
        Assert.Equal(1, match.EmptyWindows);
        Assert.Equal(1, match.Passed);
        Assert.Equal(2, match.LogTicks);
    }

    [Fact]
    public void ExtraTickBucketsArePriorityOrderedAndAdditive()
    {
        var world = Ticks(CausticBite, BossActor, 5_000, 7_000);
        var extra = FidelityMeasurement.AttributeExtraTicks(
            [], world, [], BossActor, [(3_000, 6_000)], [new FidelityLogDeath(BossActor, 4_000)]);

        Assert.Equal(2, extra.Total);
        // 5 s 同时落在 untargetable 与 death 之后：按 dead > idle > afterRemoval 只记 dead。
        Assert.Equal(2, extra.TargetDead);
        Assert.Equal(0, extra.InUntargetable);
        Assert.Equal(0, extra.AfterLogRemoval);
        Assert.Equal(0, extra.Unclassified);
        Assert.Equal(
            extra.Total,
            extra.TargetDead + extra.InUntargetable + extra.AfterLogRemoval + extra.Unclassified);
    }

    [Fact]
    public void DeathEventsAreNotFilteredByTheBardSource()
    {
        var root = NewTempRepository();
        try
        {
            WriteCache(root, "SYNTH9", 1, bard: 1,
                DeathEvent(5_000, target: (int)BossActor, source: 999),
                DeathEvent(6_000, target: 99, source: 1));
            var log = FidelityLogEvents.Load(root, SyntheticSequence("SYNTH9"));

            Assert.Equal(2, log.Deaths.Count);
            Assert.Contains(log.Deaths, death => death.TargetId == BossActor && death.AtMs == 5_000);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Theory]
    [InlineData(0.60, 0.99, 0.80, "recalibrated")]
    [InlineData(0.95, 0.95, 0.99, "frozen-above-rule")]
    [InlineData(0.85, 0.99, 0.80, "invalid")]
    [InlineData(0.79, 0.99, 0.80, "invalid")]
    public void RecalibrationStatusIsDerivedFromTheMeasuredValue(
        double value, double initial, double measured, string expected) =>
        Assert.Equal(expected, FidelityCommand.RecalibrationStatus(value, initial, measured));

    [Fact]
    public void ReportOnlyTurnsTheGateOffAndEmitsNoPassedValue()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, "reference", SyntheticSequence("SYNTH6"));
            WriteCache(root, "SYNTH6", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var thresholdsPath = Path.Combine(root, "thresholds.json");
            File.WriteAllText(
                thresholdsPath,
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""");

            var exit = FidelityCommand.Run(
                ["--set=reference", "--report-only", "--generated-on=2026-10-26", "--thresholds=" + thresholdsPath],
                root);
            Assert.Equal(0, exit);

            using var document = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(root, "artifacts", "reports", "fidelity", "lindwurm.json")));
            Assert.Equal("off", document.RootElement.GetProperty("gate").GetString());
            AssertAllPassedNull(document.RootElement);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void BadThresholdsFileExitsWithTwo()
    {
        var root = NewTempRepository();
        try
        {
            var path = Path.Combine(root, "bad-thresholds.json");
            File.WriteAllText(path, """{"schema":"brd-fidelity-thresholds-v1","fights":{}}""");
            Assert.Equal(2, FidelityCommand.Run(["--generated-on=2026-10-26", "--thresholds=" + path], root));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void AllWithExplicitOutExitsWithTwo()
    {
        var root = NewTempRepository();
        try
        {
            Assert.Equal(2, FidelityCommand.Run(
                ["--all", "--out=" + Path.Combine(root, "one.json"), "--generated-on=2026-10-26"], root));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void AllPreChecksEveryFightThresholdBeforeWritingAnyReport()
    {
        var root = NewTempRepository();
        try
        {
            var path = Path.Combine(root, "partial-thresholds.json");
            File.WriteAllText(
                path,
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""");
            Assert.Equal(2, FidelityCommand.Run(
                ["--all", "--generated-on=2026-10-26", "--thresholds=" + path], root));
            Assert.False(Directory.Exists(Path.Combine(root, "artifacts", "reports", "fidelity")));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void DefaultThresholdsFileIsDiscoveredUnderConfig()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, "reference", SyntheticSequence("SYNTH7"));
            WriteCache(root, "SYNTH7", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var configDirectory = Path.Combine(root, "config");
            Directory.CreateDirectory(configDirectory);
            var thresholdsPath = Path.Combine(configDirectory, "fidelity-thresholds.json");
            File.WriteAllText(
                thresholdsPath,
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""");

            var exit = FidelityCommand.Run(
                ["--set=reference", "--report-only", "--generated-on=2026-10-26"], root);
            Assert.Equal(0, exit);

            using var document = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(root, "artifacts", "reports", "fidelity", "lindwurm.json")));
            var thresholds = document.RootElement.GetProperty("thresholds");
            var expectedHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(thresholdsPath)))
                .ToLowerInvariant();
            Assert.Equal(expectedHash, thresholds.GetProperty("hash").GetString());
            Assert.EndsWith("fidelity-thresholds.json", thresholds.GetProperty("source").GetString());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void ReportPinsTheSchemaKeySet()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, SyntheticSequence("SYNTH8"));
            WriteCache(root, "SYNTH8", 1, bard: 1,
                BuffEvent(1_000, "applybuff", BattleVoice, target: 1),
                BuffEvent(19_000, "removebuff", BattleVoice, target: 1));
            var thresholdsFile = FidelityThresholds.Parse(
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""",
                "test");
            var measurement = FidelityFightRunner.Measure(
                new FidelityFightRequest(root, "synthetic", "lindwurm", thresholdsFile.For("lindwurm")));
            var report = FidelityCommand.BuildReport(
                measurement, thresholdsFile, "config/fidelity-thresholds.json", "hash", "2026-10-26",
                reportOnly: false);
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(report, FidelityCommand.JsonOptions));
            var rootElement = document.RootElement;

            AssertKeys(rootElement,
            [
                "schema", "fight", "set", "generatedOn", "mode", "reportOnly", "gate", "definitions", "thresholds",
                "casts", "dot", "buff", "dotExtraTicks", "damage", "controls", "parses", "reasons",
                "blockedByHarness", "untested",
            ]);
            AssertKeys(rootElement.GetProperty("casts"), ["n", "skipped", "note", "canonical", "direct"]);
            AssertKeys(rootElement.GetProperty("dot"),
            [
                "n", "emptyWindows", "passedWindows", "passed", "rate", "scope", "coverage", "failures",
                "tickCountDelta", "logTicks", "worldTicks", "worldTickRatio", "globalRecall", "globalMatched",
                "applies", "excess", "offTarget", "perStatus",
            ]);
            AssertKeys(rootElement.GetProperty("dot").GetProperty("coverage"),
                ["onTargetWindows", "totalWindows", "offTargetWindows", "onTargetTicks", "offTargetTicks", "excludedShare"]);
            AssertKeys(rootElement.GetProperty("buff"),
            [
                "statusId", "n", "matched", "rate", "unanchored", "startDeltaP50Ms", "startDeltaP90Ms",
                "endDeltaP50Ms", "endDeltaP90Ms", "missing", "durationMismatch", "extra", "semantic", "perStatus",
                "rawDiagnostic", "diagnostics", "unmodelled",
            ]);
            AssertKeys(rootElement.GetProperty("buff").GetProperty("rawDiagnostic").GetProperty("perStatus")[0],
                ["statusId", "log", "world", "matched", "startDeltaP50Ms", "startDeltaP90Ms", "endDeltaP50Ms", "endDeltaP90Ms"]);
            AssertKeys(rootElement.GetProperty("damage"), ["threshold", "canonical", "direct", "note"]);
            AssertKeys(rootElement.GetProperty("damage").GetProperty("canonical"),
                ["arm", "available", "n", "unmeasured", "reason", "meanRatio", "spread", "passed", "gated", "note"]);
            AssertKeys(rootElement.GetProperty("controls"), ["identity", "shift300", "dotShift400", "dotShift50"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("identity"), ["cast", "dot", "passed"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("shift300"), ["cast", "threshold", "passed"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("dotShift400"), ["dot", "threshold", "passed"]);
            AssertKeys(rootElement.GetProperty("controls").GetProperty("dotShift50"), ["dot", "threshold", "passed"]);
            AssertKeys(rootElement.GetProperty("thresholds"),
                ["schema", "version", "generatedOn", "source", "hash", "cast", "dot", "buff", "damageSpread"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("cast"),
                ["value", "initial", "measured", "n", "passed", "recalibration"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("dot"),
                ["value", "initial", "measured", "n", "passed", "recalibration"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("buff"),
                ["value", "initial", "measured", "n", "passed", "recalibration"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("cast").GetProperty("recalibration"),
                ["status", "compliant", "rule", "metric", "initial", "measured", "threshold", "margin"]);
            AssertKeys(rootElement.GetProperty("thresholds").GetProperty("damageSpread"),
                ["value", "measured", "n", "gated", "passed", "note"]);
            AssertKeys(rootElement.GetProperty("parses")[0],
                ["report", "fight", "n", "cast", "direct", "dot", "buffAnchored", "buffRaw", "damage", "events"]);
            AssertKeys(rootElement.GetProperty("parses")[0].GetProperty("buffAnchored"),
                ["n", "matched", "rate", "missing", "durationMismatch"]);

            // buff 门只看 141：顶层分母是 141 的 anchored 区间，歌曲只出现在 diagnostics 里。
            var gateStatus = rootElement.GetProperty("buff").GetProperty("statusId").GetUInt32();
            Assert.Equal(BattleVoice, gateStatus);
            var gateRow = measurement.BuffAnchored.Statuses.First(status => status.StatusId == BattleVoice);
            Assert.Equal(gateRow.Anchored, rootElement.GetProperty("buff").GetProperty("n").GetInt32());
            Assert.Equal(gateRow.Matched, rootElement.GetProperty("buff").GetProperty("matched").GetInt32());
            Assert.Equal(3, rootElement.GetProperty("buff").GetProperty("diagnostics")
                .GetProperty("statuses").GetArrayLength());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    private static void AssertKeys(JsonElement element, string[] expected)
    {
        var actual = element.EnumerateObject().Select(property => property.Name).ToArray();
        Assert.Equal(expected, actual);
    }

    private static void AssertAllPassedNull(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.NameEquals("passed"))
                {
                    Assert.Equal(JsonValueKind.Null, property.Value.ValueKind);
                    continue;
                }

                AssertAllPassedNull(property.Value);
            }

            return;
        }

        if (element.ValueKind != JsonValueKind.Array)
            return;
        foreach (var item in element.EnumerateArray())
            AssertAllPassedNull(item);
    }

    [Fact]
    public void TwoRunsProduceByteIdenticalReports()
    {
        var root = NewTempRepository();
        try
        {
            WriteSyntheticSequence(root, SyntheticSequence("SYNTH4"));
            var thresholdsFile = FidelityThresholds.Parse(
                """{"schema":"brd-fidelity-thresholds-v1","version":"7.5","generatedOn":"2026-10-26","fights":{"lindwurm":{"cast":0.99,"dot":0.95,"buff":0.95}}}""",
                "test");
            var request = new FidelityFightRequest(root, "synthetic", "lindwurm", thresholdsFile.For("lindwurm"));

            var first = FidelityCommand.BuildReport(
                FidelityFightRunner.Measure(request), thresholdsFile, "config/fidelity-thresholds.json", "hash",
                "2026-10-26", reportOnly: false);
            var second = FidelityCommand.BuildReport(
                FidelityFightRunner.Measure(request), thresholdsFile, "config/fidelity-thresholds.json", "hash",
                "2026-10-26", reportOnly: false);

            var firstBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(first, FidelityCommand.JsonOptions));
            var secondBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(second, FidelityCommand.JsonOptions));
            Assert.Equal(firstBytes, secondBytes);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    private static FidelityLogTick[] Ticks(uint status, long target, params long[] times)
    {
        var ticks = new FidelityLogTick[times.Length];
        for (var index = 0; index < times.Length; index++)
            ticks[index] = new FidelityLogTick(status, target, times[index]);
        return ticks;
    }

    private static string BuffEvent(long timestamp, string type, uint status, int target) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type,
            sourceID = 1,
            targetID = target,
            ability = new { guid = 1_000_000 + status },
        });

    // death 事件不带 ability、也不该由诗人的 sourceID 过滤；这里故意用别人的 source。
    private static string DeathEvent(long timestamp, int target, int source) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type = "death",
            sourceID = source,
            targetID = target,
        });

    // 合成参考序列：5 发动作，覆盖两条 DoT、战斗之声与一首歌。duration 20 s 让窗口/控制组都非空。
    private static FflogsReferenceSequence SyntheticSequence(string report) => new()
    {
        Rank = 1,
        Player = "Synthetic",
        Server = "Test",
        ReportId = report,
        FightId = 1,
        BardActorId = 1,
        BossActorId = (int)BossActor,
        ADps = 0,
        RDps = 0,
        DurationMs = 20_000,
        Actions =
        [
            Action(1_000, 7_406, "gcd"),
            Action(2_000, 118, "ogcd"),
            Action(3_500, 7_407, "gcd"),
            Action(6_000, 3_559, "ogcd"),
            Action(8_500, 7_406, "gcd"),
        ],
    };

    private static FflogsReferenceSequence.ActionRow Action(long t, long id, string kind) => new()
    {
        T = t,
        Id = id,
        Name = string.Empty,
        Kind = kind,
        Mapped = true,
        Target = "boss",
    };

    private static void WriteSyntheticSequence(string root, FflogsReferenceSequence sequence) =>
        WriteSyntheticSequence(root, "synthetic", sequence);

    private static void WriteSyntheticSequence(string root, string set, FflogsReferenceSequence sequence)
    {
        var directory = Path.Combine(root, "artifacts", "fflogs", set);
        Directory.CreateDirectory(directory);
        FflogsSequenceImporter.WriteJsonl(
            Path.Combine(directory, FflogsSequenceImporter.SequencesFileName), [sequence]);
    }

    private static void WriteCache(string root, string report, int fight, int bard, params string[] lines)
    {
        var directory = Path.Combine(root, "artifacts", "fflogs", "v2", report, "f" + fight);
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "meta.json"),
            JsonSerializer.Serialize(new
            {
                reportCode = report,
                fightId = fight,
                startTime = 0L,
                endTime = 100_000L,
                durationMs = 100_000L,
                bardActorId = bard,
            }));
        File.WriteAllText(
            Path.Combine(directory, "actors.json"),
            """[{"id":46,"name":"Boss","subType":"Boss"},{"id":99,"name":"Add","subType":"NPC"}]""");
        File.WriteAllLines(Path.Combine(directory, "events.jsonl"), lines);
    }

    private static string NewTempRepository()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "AEAssist4.BardAI.Fidelity", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
