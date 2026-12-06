using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Bard;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 应对轴的解析与指纹：守的是"两份轴不许静默错配"这件事。
// 解析器严格到未知字段都拒——拼错的字段名一旦被当成默认值，运行时就会按错的节奏开爆发，
// 而这种错误在模拟里看不出来（那一份应对轴自己还是自洽的）。
public sealed class BardResponseTests
{
    private const string GoodDocument = """
    {
      "schemaVersion": 1,
      "fightId": "lindwurm",
      "scheduleHash": "0123456789abcdef",
      "lengthMs": 384023,
      "burstWindows": [ { "startMs": 5200, "endMs": 25100 }, { "startMs": 125200, "endMs": 145100 } ],
      "songAxis": [ { "song": "mages-ballad", "cutLeadMs": 1800 }, { "song": "armys-paeon", "cutLeadMs": 1600 } ],
      "burstHead": [ { "action": "raging-strikes", "gcdOffset": 0 }, { "action": "barrage", "gcdOffset": 2, "gcdOffsetWhenHeadUnweavable": 3 } ],
      "apexHold": { "ragingRemainingAtLeastMs": 8000, "ragingCooldownBelowMs": 12000 },
      "burstHeadHold": [ 16496 ],
      "dotPhaseBlacklist": [ { "startMs": 118000, "endMs": 126000, "reason": "untargetable" } ],
      "parameters": { "songCutWeaveLeadMs": 800, "burstStepSkipGraceMs": 5000 },
      "solver": { "name": "bard-response-solve-v1", "generatedOn": "2026-11-19", "budget": 240, "fitSet": "reference", "selectSet": "reference-101", "verifySet": "reference-102" }
    }
    """;

    [Fact]
    public void AWellFormedDocumentParsesIntoPureValues()
    {
        var response = BardResponseReader.Read(Parse(GoodDocument), "<inline>");

        Assert.Equal(1, response.SchemaVersion);
        Assert.Equal("lindwurm", response.FightId);
        Assert.Equal("0123456789abcdef", response.ScheduleHash);
        Assert.Equal(384023, response.LengthMs);
        Assert.Equal(2, response.BurstWindows.Count);
        Assert.Equal(new BardResponseWindow(5200, 25100), response.BurstWindows[0]);
        Assert.Equal(2, response.SongAxis.Count);
        Assert.Equal("mages-ballad", response.SongAxis[0].Song);
        Assert.Equal(2, response.BurstHead.Count);
        Assert.Equal(3, response.BurstHead[1].GcdOffsetWhenHeadUnweavable);
        Assert.Equal(8000, response.ApexHold?.RagingRemainingAtLeastMs);
        Assert.Equal([16496], response.BurstHeadHold);
        Assert.Equal("untargetable", response.DotPhaseBlacklist[0].Reason);
        Assert.Equal(800, response.Parameters.SongCutWeaveLeadMs);
        Assert.Equal("reference-102", response.Solver.VerifySet);
    }

    [Fact]
    public void AnUnknownFieldIsRejectedInsteadOfBecomingADefault()
    {
        var document = GoodDocument.Replace("\"lengthMs\": 384023,", "\"lengthMs\": 384023,\n      \"burstWindow\": [],", StringComparison.Ordinal);
        var exception = Assert.Throws<FormatException>(() => BardResponseReader.Read(Parse(document), "<inline>"));
        Assert.Contains("unknown field 'burstWindow'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AWrongSchemaVersionIsRejected()
    {
        var document = GoodDocument.Replace("\"schemaVersion\": 1,", "\"schemaVersion\": 2,", StringComparison.Ordinal);
        var exception = Assert.Throws<FormatException>(() => BardResponseReader.Read(Parse(document), "<inline>"));
        Assert.Contains("schemaVersion=2", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OverlappingOrUnsortedWindowsAreRejected()
    {
        var document = GoodDocument.Replace(
            "[ { \"startMs\": 5200, \"endMs\": 25100 }, { \"startMs\": 125200, \"endMs\": 145100 } ]",
            "[ { \"startMs\": 5200, \"endMs\": 25100 }, { \"startMs\": 20000, \"endMs\": 145100 } ]",
            StringComparison.Ordinal);
        var exception = Assert.Throws<FormatException>(() => BardResponseReader.Read(Parse(document), "<inline>"));
        Assert.Contains("overlapping or unsorted", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AWindowPastTheFightLengthIsRejected()
    {
        var document = GoodDocument.Replace("\"lengthMs\": 384023,", "\"lengthMs\": 100000,", StringComparison.Ordinal);
        var exception = Assert.Throws<FormatException>(() => BardResponseReader.Read(Parse(document), "<inline>"));
        Assert.Contains("past lengthMs=100000", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingScheduleHashIsRejected()
    {
        // 只替换属性本身、不带换行：原始字符串保留工作树的换行符（`core.autocrlf=true` 时是 CRLF），
        // 把 `\n` 写进匹配串会让断言随机看 checkout 方式。留下空行不影响 JSON。
        var document = GoodDocument.Replace("\"scheduleHash\": \"0123456789abcdef\",", string.Empty, StringComparison.Ordinal);
        var exception = Assert.Throws<FormatException>(() => BardResponseReader.Read(Parse(document), "<inline>"));
        Assert.Contains("'scheduleHash'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHashTracksTheWholeScheduleAndNotJustItsLength()
    {
        var baseline = Schedule();
        var hash = BardResponseHash.Of(baseline);

        Assert.Equal(hash, BardResponseHash.Of(Schedule()));
        Assert.Equal(16, hash.Length);

        var movedSegment = new TimelineSchedule(
            384023,
            [new TimelineSegment(120_000, 127_000, TimelineWindowFlags.Untargetable)],
            [],
            [],
            []);
        Assert.NotEqual(hash, BardResponseHash.Of(movedSegment));

        var longerFight = new TimelineSchedule(
            384_100,
            [new TimelineSegment(120_000, 126_000, TimelineWindowFlags.Untargetable)],
            [new TimelineDotBlacklistEntry(4532)],
            [new TimelineTarget("boss", 4321, TimelineTargetRole.Focus, 0, null, [])],
            [new TimelineBurstWindow(5200, 25100, TimelineBurstMode.Allowed)]);
        Assert.NotEqual(hash, BardResponseHash.Of(longerFight));
    }

    private static TimelineSchedule Schedule() => new(
        384023,
        [new TimelineSegment(120_000, 126_000, TimelineWindowFlags.Untargetable)],
        [new TimelineDotBlacklistEntry(4532)],
        [new TimelineTarget("boss", 4321, TimelineTargetRole.Focus, 0, null, [])],
        [new TimelineBurstWindow(5200, 25100, TimelineBurstMode.Allowed)]);

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
