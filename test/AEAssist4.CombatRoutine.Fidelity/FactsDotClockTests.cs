using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Facts;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// B2 的 DoT 全局时钟复核：用合成 events.jsonl 覆盖相位、切段、去重、语料去重与确定性。
/// 不读真实 artifacts，所有样本都在临时目录里现造。
/// </summary>
public sealed class FactsDotClockTests
{
    private static readonly uint Caustic = JobIds.Current.Statuses.CausticBite;
    private static readonly uint Storm = JobIds.Current.Statuses.Stormbite;
    private static readonly uint CausticAbility = FidelityReplayFacts.StatusGuidOffset + Caustic;
    private static readonly uint StormAbility = FidelityReplayFacts.StatusGuidOffset + Storm;
    private static readonly int Bard = (int)JobIds.Current.Actor("dotClock", "bard");
    private static readonly int Target = (int)JobIds.Current.Actor("dotClock", "target");

    [Fact]
    public void TwoDotsAppliedAtDifferentTimesButTickingTogetherAreAGlobalClock()
    {
        var lines = new[]
        {
            Cast(100_000),
            Apply(101_000, CausticAbility),
            Apply(101_500, StormAbility),
            Tick(103_000, CausticAbility, packet: 1),
            Tick(103_000, StormAbility, packet: 2),
            Tick(106_000, CausticAbility, packet: 3),
            Tick(106_000, StormAbility, packet: 4),
            Tick(109_000, CausticAbility, packet: 5),
            Tick(109_000, StormAbility, packet: 6),
        };

        var report = Analyze(lines, endTime: 200_000, startTime: 100_000);

        Assert.Equal("global-clock", report.Conclusion);
        Assert.Equal(2, report.Applications);
        Assert.Equal(3, report.UniqueTickTimestamps);
        Assert.Equal(3, report.SharedTickTimestamps);
        Assert.Equal(1d, report.SharedTickRatio, 3);
        Assert.Contains(report.Segments, segment => segment.StartMs == 1_000);
        Assert.Contains(report.Segments, segment => segment.FirstTickDelayMs == 2_000);
        Assert.Contains(report.Segments, segment => segment.FirstTickDelayMs == 1_500);
    }

    [Fact]
    public void PerDotPhaseIsNotAGlobalClock()
    {
        var lines = new[]
        {
            Cast(0),
            Apply(1_000, CausticAbility),
            Apply(2_000, StormAbility),
            Tick(4_000, CausticAbility, packet: 1),
            Tick(5_000, StormAbility, packet: 2),
            Tick(7_000, CausticAbility, packet: 3),
            Tick(8_000, StormAbility, packet: 4),
        };

        var report = Analyze(lines);

        Assert.NotEqual("global-clock", report.Conclusion);
        Assert.Equal("inconclusive", report.Conclusion);
        Assert.Equal(0, report.SharedTickTimestamps);
        Assert.All(report.Segments, segment => Assert.Equal(3_000, segment.FirstTickDelayMs));
    }

    [Fact]
    public void ARefreshStartsANewSegmentAndOldTicksStayInTheOldOne()
    {
        var lines = new[]
        {
            Cast(0),
            Apply(1_000, CausticAbility),
            Tick(3_000, CausticAbility, packet: 1),
            Tick(6_000, CausticAbility, packet: 2),
            Apply(7_000, CausticAbility), // refresh
            Tick(10_000, CausticAbility, packet: 3),
        };

        var report = Analyze(lines, endTime: 12_000);

        Assert.Equal(2, report.Applications);
        var first = report.Segments[0];
        var second = report.Segments[1];
        Assert.Equal((1_000L, 7_000L, 2, "refresh"), (first.StartMs, first.EndMs, first.Ticks, first.EndedBy));
        Assert.Equal((7_000L, 12_000L, 1, "fight-end"), (second.StartMs, second.EndMs, second.Ticks, second.EndedBy));
    }

    [Fact]
    public void RemovedebuffEndsTheSegmentEarly()
    {
        var lines = new[]
        {
            Cast(0),
            Apply(1_000, CausticAbility),
            Tick(3_000, CausticAbility, packet: 1),
            Remove(5_000, CausticAbility),
            Tick(6_000, CausticAbility, packet: 2), // 段已结束，不应计入
        };

        var report = Analyze(lines);

        var segment = Assert.Single(report.Segments);
        Assert.Equal(5_000L, segment.EndMs);
        Assert.Equal("removedebuff", segment.EndedBy);
        Assert.Equal(1, segment.Ticks);
    }

    [Fact]
    public void CalculatedDamageAndDuplicateDamageDoNotDoubleTheTickCount()
    {
        var lines = new[]
        {
            Cast(0),
            Apply(1_000, CausticAbility),
            Tick(3_000, CausticAbility, packet: 7),
            Tick(3_000, CausticAbility, packet: 7, type: "calculateddamage"),
            Tick(3_000, CausticAbility, packet: 7), // 同一 packet 的重复行
        };

        var report = Analyze(lines);

        Assert.Equal(1, Assert.Single(report.Segments).Ticks);
    }

    [Fact]
    public void TheSameReportAndFightUnderTwoRootsIsCountedOnce()
    {
        var root = NewTempDirectory();
        try
        {
            var lines = new[] { Cast(0), Apply(1_000, CausticAbility), Tick(3_000, CausticAbility, packet: 1) };
            WriteCache(root, "R1", 5, lines, "v2");
            WriteCache(root, "R1", 5, lines, "v2-www");
            var reportPath = Path.Combine(root, "report.json");

            var exit = FactsDotClockCommand.Run([$"--corpus={root}", $"--report={reportPath}"]);

            Assert.Equal(0, exit);
            using var document = JsonDocument.Parse(File.ReadAllText(reportPath));
            Assert.Equal(1, document.RootElement.GetProperty("parses").GetInt32());
            Assert.Equal(1, document.RootElement.GetProperty("applications").GetInt32());
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void TwoRunsProduceTheSameBytes()
    {
        var root = NewTempDirectory();
        try
        {
            var lines = new[]
            {
                Cast(0),
                Apply(1_000, CausticAbility),
                Apply(1_500, StormAbility),
                Tick(3_000, CausticAbility, packet: 1),
                Tick(3_000, StormAbility, packet: 2),
            };
            WriteCache(root, "R2", 7, lines, "v2");
            var reportPath = Path.Combine(root, "report.json");

            Assert.Equal(0, FactsDotClockCommand.Run([$"--corpus={root}", $"--report={reportPath}"]));
            var first = File.ReadAllBytes(reportPath);
            Assert.Equal(0, FactsDotClockCommand.Run([$"--corpus={root}", $"--report={reportPath}"]));
            var second = File.ReadAllBytes(reportPath);

            Assert.Equal(first, second);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    private static FactsDotClockReport Analyze(string[] lines, long endTime = 100_000, long startTime = 0)
    {
        var parse = new FactsParseInput("R", 1, startTime, endTime, Bard, lines);
        return FactsDotClockAnalyzer.Analyze([parse], "synthetic");
    }

    private static string Cast(long timestamp) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type = "cast",
            sourceID = Bard,
            targetID = Target,
            ability = new { guid = 7_407 },
            packetID = 1,
        });

    private static string Apply(long timestamp, uint ability) => Event(timestamp, "applydebuff", ability, 1);

    private static string Remove(long timestamp, uint ability) => Event(timestamp, "removedebuff", ability, 1);

    private static string Tick(long timestamp, uint ability, int packet, string type = "damage") =>
        Event(timestamp, type, ability, packet);

    private static string Event(long timestamp, string type, uint ability, int packet) =>
        JsonSerializer.Serialize(new
        {
            timestamp,
            type,
            sourceID = Bard,
            targetID = Target,
            ability = new { guid = ability },
            packetID = packet,
        });

    private static void WriteCache(
        string root,
        string report,
        int fight,
        string[] lines,
        string rootFolder)
    {
        var directory = Path.Combine(root, rootFolder, report, $"f{fight}");
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "meta.json"),
            JsonSerializer.Serialize(new
            {
                reportCode = report,
                fightId = fight,
                startTime = 0L,
                endTime = 100_000L,
                bardActorId = Bard,
            }));
        File.WriteAllText(Path.Combine(directory, "actors.json"), "[]");
        File.WriteAllLines(Path.Combine(directory, "events.jsonl"), lines);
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
}
