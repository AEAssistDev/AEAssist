using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Axes;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// C1/C2 的轴共识：可选中状态机（0→1→0）、逐秒投票与低置信度、1 秒洞合并、
/// 人工轴 ±1000 ms 配对与边界失败、两跑逐字节相同、`brd-axes-v1` 的字段形状。
/// 不读仓库里的真实缓存；合成语料只写临时目录。
/// </summary>
public sealed class AxesConsensusTests
{
    private static readonly int Bard = (int)JobIds.Current.Actor("axesAndBuffs", "bard");
    private static readonly long Boss = JobIds.Current.Actor("axesAndBuffs", "boss");

    [Fact]
    public void TargetabilityStateMachineHandlesZeroOneZero()
    {
        var events = new EventLog()
            .Cast(0)
            .Targetability(1_000, 0)
            .Targetability(3_000, 1)
            .Targetability(5_000, 0);

        var report = Analyze([Parse(1, 7_000, events), Parse(2, 7_000, events)]);

        Assert.Equal(7, report.Seconds.Count);
        Assert.True(report.Seconds[0].Targetable);
        Assert.False(report.Seconds[1].Targetable);
        Assert.False(report.Seconds[2].Targetable);
        Assert.True(report.Seconds[3].Targetable);
        Assert.True(report.Seconds[4].Targetable);
        Assert.False(report.Seconds[5].Targetable);
        Assert.False(report.Seconds[6].Targetable);

        Assert.Equal(2, report.Consensus.UntargetableWindows.Count);
        Assert.Equal((1_000L, 3_000L), (
            report.Consensus.UntargetableWindows[0].StartMs,
            report.Consensus.UntargetableWindows[0].EndMs));
        Assert.Equal((5_000L, 7_000L), (
            report.Consensus.UntargetableWindows[1].StartMs,
            report.Consensus.UntargetableWindows[1].EndMs));
    }

    [Fact]
    public void VotesBelowConfidenceAreUnresolvedWithBothCounts()
    {
        var parses = new List<BardAxesParseInput>();
        for (var rank = 1; rank <= 6; rank++)
        {
            var events = new EventLog().Cast(0).Targetability(2_000, 0);
            parses.Add(Parse(rank, 5_000, events));
        }

        for (var rank = 7; rank <= 10; rank++)
            parses.Add(Parse(rank, 5_000, new EventLog().Cast(0)));

        var report = Analyze(parses);

        var second = report.Seconds[2];
        Assert.False(second.Targetable);
        Assert.Equal(6, second.TargetableVotes);
        Assert.Equal(0.6d, second.TargetableConfidence, 6);
        Assert.False(second.TargetableResolved);
        Assert.False(second.TargetCountResolved);

        Assert.Contains(report.Unresolved, item =>
            item.StartMs == 2_000
            && item.Fact == "targetable"
            && item.Value == 0
            && item.Votes == 6
            && item.OtherVotes == 4
            && item.Voters == 10
            && item.Reason == "below-confidence");
        Assert.Contains(report.Unresolved, item =>
            item.StartMs == 2_000
            && item.Fact == "targetCount"
            && item.Value == 0
            && item.Votes == 6
            && item.OtherVotes == 4);

        // 三个低于 0.8 的秒不能拼成一条「共识」窗。
        Assert.Empty(report.Consensus.UntargetableWindows);

        // 阈值降到 0.5 后同样的票就过线：置信度是唯一的门槛。
        var lower = BardAxesAnalyzer.Analyze(
            parses, "lindwurm", "reference", "2026-10-25", 0.5d, null, null);
        Assert.True(lower.Seconds[2].TargetableResolved);
        var window = Assert.Single(lower.Consensus.UntargetableWindows);
        Assert.Equal((2_000L, 5_000L), (window.StartMs, window.EndMs));
    }

    [Fact]
    public void AOneSecondHoleIsBridgedButLongerHolesAreNot()
    {
        var bridged = new EventLog()
            .Cast(0)
            .Targetability(1_000, 0)
            .Targetability(3_000, 1)
            .Targetability(4_000, 0)
            .Targetability(6_000, 1);

        var report = Analyze([Parse(1, 8_000, bridged), Parse(2, 8_000, bridged)]);
        var window = Assert.Single(report.Consensus.UntargetableWindows);
        Assert.Equal((1_000L, 6_000L), (window.StartMs, window.EndMs));
        Assert.Equal(5, window.Seconds);

        // 洞变成 2 秒：不再桥接，回到两段。
        var split = new EventLog()
            .Cast(0)
            .Targetability(1_000, 0)
            .Targetability(3_000, 1)
            .Targetability(5_000, 0)
            .Targetability(7_000, 1);

        var splitReport = Analyze([Parse(1, 8_000, split), Parse(2, 8_000, split)]);
        Assert.Equal(2, splitReport.Consensus.UntargetableWindows.Count);
        Assert.Equal((1_000L, 3_000L), (
            splitReport.Consensus.UntargetableWindows[0].StartMs,
            splitReport.Consensus.UntargetableWindows[0].EndMs));
        Assert.Equal((5_000L, 7_000L), (
            splitReport.Consensus.UntargetableWindows[1].StartMs,
            splitReport.Consensus.UntargetableWindows[1].EndMs));
    }

    [Fact]
    public void ComparisonMatchesWithinOneSecondAndFailsOnEndBoundary()
    {
        var report = Analyze(
            [Parse(1, 8_000, UntargetableFromOneToFive()), Parse(2, 8_000, UntargetableFromOneToFive())],
            new BardAxesScheduleAxis("manual", 8_000, [new BardAxesSpan(1_500, 4_500)], []));
        var match = Assert.Single(report.Comparison.Matched);
        Assert.True(match.Matched);
        Assert.Equal(-500L, match.DStart);
        Assert.Equal(500L, match.DEnd);
        Assert.Equal("pass", report.Gate.Status);
        Assert.Equal(0, report.Gate.ExitCode);

        var boundary = Analyze(
            [Parse(1, 8_000, UntargetableFromOneToFive()), Parse(2, 8_000, UntargetableFromOneToFive())],
            new BardAxesScheduleAxis("manual", 8_000, [new BardAxesSpan(1_500, 7_000)], []));
        var boundaryMatch = Assert.Single(boundary.Comparison.Matched);
        Assert.False(boundaryMatch.Matched);
        Assert.Equal("boundary-mismatch", boundaryMatch.Category);
        Assert.Equal("fail", boundary.Gate.Status);
        Assert.Equal(1, boundary.Gate.ExitCode);
    }

    [Fact]
    public void EmptyManualAgainstMachineWindowsIsNoBaselineButBothEmptyPasses()
    {
        var manual = new BardAxesScheduleAxis("manual", 8_000, [], []);
        var noBaseline = Analyze(
            [Parse(1, 8_000, UntargetableFromOneToFive()), Parse(2, 8_000, UntargetableFromOneToFive())],
            manual);
        Assert.Equal("no-baseline", noBaseline.Gate.Status);
        Assert.Equal(0, noBaseline.Gate.ExitCode);
        Assert.Single(noBaseline.Comparison.Unmatched);

        var bothEmpty = Analyze([Parse(2, 8_000, new EventLog().Cast(0))], manual);
        Assert.Equal("pass", bothEmpty.Gate.Status);
        Assert.Empty(bothEmpty.Consensus.UntargetableWindows);
    }

    [Fact]
    public void TwoRunsProduceByteIdenticalReports()
    {
        var root = NewTempDirectory();
        try
        {
            WriteSyntheticCorpus(root);
            var output = Path.Combine(root, "out");
            var arguments = new[]
            {
                "--set=reference",
                $"--corpus={Path.Combine(root, "fflogs")}",
                $"--schedules={Path.Combine(root, "schedules")}",
                $"--out={output}",
                "--generated-on=2026-10-25",
            };

            Assert.Equal(0, BardAxesCommand.Run(arguments));
            var firstReport = File.ReadAllBytes(Path.Combine(output, "lindwurm.json"));
            var firstSummary = File.ReadAllBytes(Path.Combine(output, "summary.json"));
            var manualBefore = File.ReadAllBytes(Path.Combine(root, "schedules", "lindwurm.json"));
            Assert.Equal(0, BardAxesCommand.Run(arguments));
            var secondReport = File.ReadAllBytes(Path.Combine(output, "lindwurm.json"));
            var secondSummary = File.ReadAllBytes(Path.Combine(output, "summary.json"));

            Assert.Equal(firstReport, secondReport);
            Assert.Equal(firstSummary, secondSummary);
            // 人工轴是权威：机器轴只能读它，不能覆盖。
            Assert.Equal(manualBefore, File.ReadAllBytes(Path.Combine(root, "schedules", "lindwurm.json")));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void TheReportShapeIsPinnedByTheSchemaTest()
    {
        var root = NewTempDirectory();
        try
        {
            WriteSyntheticCorpus(root);
            var output = Path.Combine(root, "out");
            Assert.Equal(0, BardAxesCommand.Run([
                "--set=reference",
                $"--corpus={Path.Combine(root, "fflogs")}",
                $"--schedules={Path.Combine(root, "schedules")}",
                $"--out={output}",
                "--generated-on=2026-10-25",
            ]));

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "lindwurm.json")));
            var report = document.RootElement;
            Assert.Equal(
                [
                    "comparison", "confidence", "consensus", "fight", "gate", "generatedOn", "method",
                    "parses", "resolutionMs", "schema", "seconds", "set", "unresolved",
                ],
                Keys(report));
            Assert.Equal("brd-axes-v1", report.GetProperty("schema").GetString());
            Assert.Equal("lindwurm", report.GetProperty("fight").GetString());
            Assert.Equal("reference", report.GetProperty("set").GetString());
            Assert.Equal("2026-10-25", report.GetProperty("generatedOn").GetString());
            Assert.Equal(1_000, report.GetProperty("resolutionMs").GetInt32());
            Assert.Equal(0.8d, report.GetProperty("confidence").GetDouble(), 6);

            Assert.Equal(["ids", "n", "sources"], Keys(report.GetProperty("parses")));
            Assert.Equal(3, report.GetProperty("parses").GetProperty("n").GetInt32());
            Assert.Equal(
                [
                    "bardActorId", "bossActorIds", "cache", "durationMs", "id", "identityHitRate",
                    "openEndedTargetability", "rank", "targetabilityEvents",
                ],
                Keys(report.GetProperty("parses").GetProperty("sources")[0]));

            Assert.Equal(
                [
                    "bossActorSource", "grid", "initialTargetability", "stop", "voting", "windows",
                ],
                Keys(report.GetProperty("method")));

            var second = report.GetProperty("seconds")[0];
            Assert.Equal(
                [
                    "resolved", "startMs", "stop", "stopConfidence", "stopResolved", "stopVotes",
                    "targetCount", "targetCountConfidence", "targetCountResolved", "targetCountVotes",
                    "targetable", "targetableConfidence", "targetableResolved", "targetableVotes", "voters",
                ],
                Keys(second));
            Assert.Equal(0, second.GetProperty("startMs").GetInt64());
            Assert.Equal(3, second.GetProperty("voters").GetInt32());

            var unresolved = report.GetProperty("unresolved");
            Assert.NotEmpty(unresolved.EnumerateArray());
            Assert.Equal(
                [
                    "confidence", "fact", "otherVotes", "reason", "startMs", "value", "voters", "votes",
                ],
                Keys(unresolved[0]));

            Assert.Equal(
                ["stopWindows", "targetCountWindows", "untargetableWindows"],
                Keys(report.GetProperty("consensus")));
            var window = Assert.Single(report.GetProperty("consensus").GetProperty("untargetableWindows").EnumerateArray());
            Assert.Equal(["confidence", "endMs", "minVoters", "seconds", "startMs"], Keys(window));
            Assert.Equal(1_000L, window.GetProperty("startMs").GetInt64());
            Assert.Equal(5_000L, window.GetProperty("endMs").GetInt64());

            var comparison = report.GetProperty("comparison");
            Assert.Equal(
                [
                    "draft", "manualLengthMs", "manualSource", "manualStatus", "manualTargetableWindows",
                    "manualUntargetableWindows", "matched", "unmatched",
                ],
                Keys(comparison));
            var matched = Assert.Single(comparison.GetProperty("matched").EnumerateArray());
            Assert.Equal(
                ["category", "dEnd", "dStart", "machineEnd", "machineStart", "manualEnd", "manualStart", "matched"],
                Keys(matched));
            Assert.True(matched.GetProperty("matched").GetBoolean());

            var draft = comparison.GetProperty("draft");
            Assert.Equal(["diffs", "source", "status", "windows"], Keys(draft));
            Assert.Equal("explained", draft.GetProperty("status").GetString());
            var diff = Assert.Single(draft.GetProperty("diffs").EnumerateArray());
            Assert.Equal(
                [
                    "category", "consensusEnd", "consensusStart", "dEnd", "dStart", "detail",
                    "draftEnd", "draftStart", "explained",
                ],
                Keys(diff));

            var gate = report.GetProperty("gate");
            Assert.Equal(
                [
                    "c1Status", "draftStatus", "exitCode", "explainedUnmatched", "matchedWindows",
                    "matchedWithinTolerance", "reason", "status", "unexplainedUnmatched",
                ],
                Keys(gate));
            Assert.Equal("pass", gate.GetProperty("status").GetString());
            Assert.Equal(0, gate.GetProperty("exitCode").GetInt32());

            using var summaryDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "summary.json")));
            Assert.Equal(["generatedOn", "schema", "sets"], Keys(summaryDocument.RootElement));
            var row = Assert.Single(summaryDocument.RootElement.GetProperty("sets").EnumerateArray());
            Assert.Equal(
                [
                    "exitCode", "fight", "gate", "manualWindows", "matched", "matchedWithinTolerance",
                    "parses", "seconds", "set", "stopWindows", "targetCountWindows",
                    "unexplainedUnmatched", "unmatchedMachine", "unmatchedManual", "unresolvedSeconds",
                    "untargetableWindows",
                ],
                Keys(row));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void CommandExitsOneWhenTheManualAxisCannotBeReproduced()
    {
        var root = NewTempDirectory();
        try
        {
            WriteSyntheticCorpus(root);
            File.WriteAllText(
                Path.Combine(root, "schedules", "lindwurm.json"),
                JsonSerializer.Serialize(new
                {
                    id = "lindwurm",
                    schemaVersion = 2,
                    schedule = new
                    {
                        lengthMs = 7_000L,
                        segments = new[]
                        {
                            new { startMs = 3_000L, endMs = 6_000L, window = "untargetable" },
                        },
                    },
                }));

            var exit = BardAxesCommand.Run([
                "--set=reference",
                $"--corpus={Path.Combine(root, "fflogs")}",
                $"--schedules={Path.Combine(root, "schedules")}",
                $"--out={Path.Combine(root, "out")}",
                "--generated-on=2026-10-25",
            ]);

            Assert.Equal(1, exit);
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "out", "lindwurm.json")));
            Assert.Equal("fail", document.RootElement.GetProperty("gate").GetProperty("status").GetString());
            var unmatched = document.RootElement.GetProperty("comparison").GetProperty("unmatched");
            Assert.Contains(unmatched.EnumerateArray(), item =>
                item.GetProperty("side").GetString() == "manual"
                && item.GetProperty("category").GetString() == "manual-from-cast-gaps");
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void MissingOrMalformedGeneratedOnExitsTwo()
    {
        Assert.Equal(2, BardAxesCommand.Run(["--set=reference"]));
        Assert.Equal(2, BardAxesCommand.Run(["--set=reference", "--generated-on=2026-13-99"]));
    }

    private static BardAxesReport Analyze(
        IReadOnlyList<BardAxesParseInput> parses,
        BardAxesScheduleAxis? manual = null,
        BardAxesScheduleAxis? draft = null) =>
        BardAxesAnalyzer.Analyze(parses, "lindwurm", "reference", "2026-10-25", 0.8d, manual, draft);

    private static BardAxesParseInput Parse(int rank, long durationMs, EventLog events) =>
        new(
            "reference",
            rank,
            "R" + rank,
            1,
            0,
            durationMs,
            Bard,
            [Boss],
            "actors.json",
            events.Items,
            "v2/R" + rank + "/f1",
            1d);

    private static EventLog UntargetableFromOneToFive() =>
        new EventLog()
            .Cast(0)
            .Targetability(1_000, 0)
            .Targetability(5_000, 1);

    private static string[] Keys(JsonElement element) =>
        element.EnumerateObject()
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static void WriteSyntheticCorpus(string root)
    {
        var fflogs = Path.Combine(root, "fflogs");
        var schedules = Path.Combine(root, "schedules");
        Directory.CreateDirectory(schedules);

        var sequenceLines = new List<string>
        {
            JsonSerializer.Serialize(new
            {
                rank = 1,
                reportId = "R1",
                fightId = 1,
                bardActorId = Bard,
                durationMs = 7_000,
                actions = new[] { new { t = 0, id = 100, kind = "gcd", mapped = true } },
            }),
            JsonSerializer.Serialize(new
            {
                rank = 2,
                reportId = "R2",
                fightId = 1,
                bardActorId = Bard,
                durationMs = 7_000,
                actions = new[] { new { t = 0, id = 100, kind = "gcd", mapped = true } },
            }),
            JsonSerializer.Serialize(new
            {
                rank = 3,
                reportId = "R3",
                fightId = 1,
                bardActorId = Bard,
                durationMs = 7_000,
                actions = new[] { new { t = 5_000, id = 100, kind = "gcd", mapped = true } },
            }),
        };
        Directory.CreateDirectory(Path.Combine(fflogs, "reference"));
        File.WriteAllLines(
            Path.Combine(fflogs, "reference", "reference-sequences.jsonl"),
            sequenceLines,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        foreach (var (report, castAt) in new[] { ("R1", 0L), ("R2", 0L), ("R3", 5_000L) })
        {
            var directory = Path.Combine(fflogs, "v2", report, "f1");
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "meta.json"),
                JsonSerializer.Serialize(new
                {
                    reportCode = report,
                    fightId = 1,
                    startTime = 0L,
                    endTime = 7_000L,
                    durationMs = 7_000L,
                    bardActorId = Bard,
                }));
            File.WriteAllText(
                Path.Combine(directory, "actors.json"),
                JsonSerializer.Serialize(new object[]
                {
                    new { id = Bard, name = "Bard", subType = "Bard" },
                    new { id = Boss, name = "Boss", subType = "Boss" },
                }));
            File.WriteAllLines(
                Path.Combine(directory, "events.jsonl"),
                new[]
                {
                    JsonSerializer.Serialize(new
                    {
                        timestamp = castAt,
                        type = "cast",
                        sourceID = Bard,
                        targetID = Boss,
                        ability = new { guid = 100 },
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 1_000L,
                        type = "targetabilityupdate",
                        sourceID = Boss,
                        targetID = Boss,
                        targetable = 0,
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 5_000L,
                        type = "targetabilityupdate",
                        sourceID = Boss,
                        targetID = Boss,
                        targetable = 1,
                    }),
                },
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        File.WriteAllText(
            Path.Combine(schedules, "lindwurm.json"),
            JsonSerializer.Serialize(new
            {
                id = "lindwurm",
                schemaVersion = 2,
                schedule = new
                {
                    lengthMs = 7_000L,
                    segments = new[]
                    {
                        new { startMs = 1_500L, endMs = 4_500L, window = "untargetable" },
                    },
                },
            }));
        Directory.CreateDirectory(Path.Combine(fflogs, "schedules"));
        File.WriteAllText(
            Path.Combine(fflogs, "schedules", "lindwurm-draft.json"),
            JsonSerializer.Serialize(new
            {
                id = "lindwurm-draft",
                schemaVersion = 1,
                lengthMs = 7_000L,
                segments = new[]
                {
                    new { startMs = 1_400L, endMs = 4_500L, window = "untargetable" },
                },
            }));
    }

    private static string NewTempDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "AEAssist4.CombatRoutine.Fidelity", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    /// <summary>测试用的事件构造器：`Order` 只在这个实例内递增，避免并行测试共享可变状态。</summary>
    private sealed class EventLog
    {
        private readonly List<BardAxesEvent> _items = [];
        private int _order;

        public IReadOnlyList<BardAxesEvent> Items => _items;

        public EventLog Cast(long at)
        {
            _items.Add(new BardAxesEvent(at, BardAxesEventType.Cast, Bard, Boss, null, 100, _order++));
            return this;
        }

        public EventLog Targetability(long at, int targetable)
        {
            _items.Add(new BardAxesEvent(
                at, BardAxesEventType.TargetabilityUpdate, Boss, Boss, targetable, 0, _order++));
            return this;
        }
    }
}
