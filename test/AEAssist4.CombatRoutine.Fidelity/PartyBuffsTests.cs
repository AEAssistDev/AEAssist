using System.Text;
using System.Text.Json;
using AEAssist4.CombatRoutine.DataPipeline.Axes;
using AEAssist4.CombatRoutine.DataPipeline.Buffs;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// C3 的队友 buff 相位：队友 / 自己 / 未知源归类、缺 `removebuff` 的战斗结束收口、
/// nearest-rank 分位算术、两跑逐字节相同、`brd-party-buffs-v1` 的字段形状。
/// 合成事件只活在测试里；不读仓库里的真实缓存，不重复 C1/C2 的轴测试。
/// </summary>
public sealed class PartyBuffsTests
{
    private static readonly int Bard = (int)JobIds.Current.Actor("axesAndBuffs", "bard");
    private static readonly long Boss = JobIds.Current.Actor("axesAndBuffs", "boss");

    [Fact]
    public void ATeammateBuffAndTheBardsOwnBuffsLandInSeparateSections()
    {
        var events = new EventLog()
            .Buff(5_000, PartyBuffEventType.ApplyBuff, 21, Bard, 1_185, "Brotherhood: Attack")
            .Buff(25_000, PartyBuffEventType.RemoveBuff, 21, Bard, 1_185, "Brotherhood: Attack")
            // 诗人自己的群体 buff：v2 按目标错开记录（自己先，队友后）。
            .Buff(4_000, PartyBuffEventType.ApplyBuff, Bard, Bard, 141, "Battle Voice")
            .Buff(4_100, PartyBuffEventType.ApplyBuff, Bard, 22, 141, "Battle Voice")
            .Buff(24_000, PartyBuffEventType.RemoveBuff, Bard, Bard, 141, "Battle Voice")
            .Buff(24_100, PartyBuffEventType.RemoveBuff, Bard, 22, 141, "Battle Voice")
            // 只挂在队友身上、没挂到诗人自己的群体 buff。
            .Buff(6_000, PartyBuffEventType.ApplyBuff, Bard, 22, 1_934, "Troubadour")
            .Buff(21_000, PartyBuffEventType.RemoveBuff, Bard, 22, 1_934, "Troubadour");

        var report = Analyze(Parse(1, 30_000, events));

        var teammate = Assert.Single(report.TeammateBuffs);
        Assert.Equal(1_185, teammate.StatusId);
        Assert.Equal("teammate", teammate.Section);
        Assert.Equal("Monk", Assert.Single(teammate.Sources).SubType);
        Assert.Equal("Bard", Assert.Single(teammate.Targets).SubType);
        Assert.Equal(5_000L, teammate.FirstStarts.P50);
        Assert.Equal(20_000L, teammate.Durations.P50);

        Assert.Equal([141, 1_934], report.OwnBuffs.Select(row => row.StatusId).ToArray());
        var battleVoice = report.OwnBuffs.Single(row => row.StatusId == 141);
        Assert.Equal("own", battleVoice.Section);
        Assert.True(battleVoice.PartyWide);
        Assert.Equal(["Astrologian", "Bard"], battleVoice.Targets.Select(target => target.SubType).ToArray());
        Assert.Equal("Bard", Assert.Single(battleVoice.Sources).SubType);
        Assert.Equal([(long)Bard], battleVoice.Targets.Single(target => target.SubType == "Bard").ActorIds);
        Assert.Equal([22L], battleVoice.Targets.Single(target => target.SubType == "Astrologian").ActorIds);
        Assert.Equal(4_000L, battleVoice.FirstStarts.P50);
        Assert.Equal(20_000L, battleVoice.Durations.P50);
        // 两个目标的事件折成一次施放，不是两个相位。
        Assert.Equal(1, battleVoice.Applications);

        var troubadour = report.OwnBuffs.Single(row => row.StatusId == 1_934);
        Assert.True(troubadour.PartyWide);
        Assert.Equal(6_000L, troubadour.FirstStarts.P50);
        Assert.Equal(15_000L, troubadour.Durations.P50);
    }

    [Fact]
    public void UnknownSourcesAreReportedWithAReasonInsteadOfBeingGuessed()
    {
        var events = new EventLog()
            .Buff(1_000, PartyBuffEventType.ApplyBuff, 30, Bard, 999, "Unknown Subtype")
            .Buff(2_000, PartyBuffEventType.ApplyBuff, 24, Bard, 998, "Pet Buff")
            .Buff(3_000, PartyBuffEventType.ApplyBuff, 99, Bard, 997, "Missing Actor")
            .Buff(4_000, PartyBuffEventType.ApplyBuff, 8, Bard, 996, "Same Name As Bard")
            .Buff(5_000, PartyBuffEventType.ApplyBuff, 40, Bard, 995, "Boss Buff");

        var report = Analyze(Parse(1, 10_000, events));

        Assert.Empty(report.TeammateBuffs);
        Assert.Equal(5, report.UnknownSources.Count);
        AssertUnknown(report, 30, PartyBuffsClassifier.Reasons.SubTypeUnknown);
        AssertUnknown(report, 24, PartyBuffsClassifier.Reasons.PetSource);
        AssertUnknown(report, 99, PartyBuffsClassifier.Reasons.NotInActors);
        AssertUnknown(report, 8, PartyBuffsClassifier.Reasons.SameNameAsBard);
        AssertUnknown(report, 40, PartyBuffsClassifier.Reasons.NonPartySubType);
        Assert.All(report.UnknownSources, source => Assert.NotEmpty(source.Statuses));
        Assert.All(report.UnknownSources, source => Assert.Equal(["R1/f1"], source.ParseIds));
    }

    [Fact]
    public void AMissingRemoveBuffIsClosedAtFightEndAndFlagged()
    {
        var events = new EventLog()
            .Buff(1_000, PartyBuffEventType.ApplyBuff, 21, Bard, 1_185, "Brotherhood: Attack")
            .Buff(2_000, PartyBuffEventType.ApplyBuff, 21, Bard, 786, "Battle Litany")
            .Buff(4_000, PartyBuffEventType.RemoveBuff, 21, Bard, 786, "Battle Litany")
            // refresh 只续期：run 仍从 7 000 起算。
            .Buff(7_000, PartyBuffEventType.ApplyBuff, 22, Bard, 1_878, "Divination")
            .Buff(8_000, PartyBuffEventType.RefreshBuff, 22, Bard, 1_878, "Divination")
            .Buff(17_000, PartyBuffEventType.RemoveBuff, 22, Bard, 1_878, "Divination");

        var report = Analyze(Parse(1, 20_000, events));

        var open = report.TeammateBuffs.Single(row => row.StatusId == 1_185);
        Assert.Equal(1, open.Durations.N);
        Assert.Equal(19_000L, open.Durations.P50);
        Assert.Equal(1, open.Durations.MissingRemove);
        Assert.Equal(1, Assert.Single(open.PerParse).MissingRemove);
        Assert.True(open.PerParse[0].FirstApplyMs == 1_000L);

        var closed = report.TeammateBuffs.Single(row => row.StatusId == 786);
        Assert.Equal(0, closed.Durations.MissingRemove);
        Assert.Equal(2_000L, closed.Durations.P50);

        var refreshed = report.TeammateBuffs.Single(row => row.StatusId == 1_878);
        Assert.Equal(2, refreshed.Applications);
        Assert.Equal(1, Assert.Single(refreshed.PerParse).Runs);
        Assert.Equal(10_000L, refreshed.Durations.P50);
        // 首次挂载样本仍是 apply 的那一次，不是 refresh。
        Assert.False(refreshed.PerParse[0].FirstApplyRefresh);
    }

    [Fact]
    public void NearestRankQuantilesOnAKnownSample()
    {
        var sample = Enumerable.Range(1, 20).Select(value => (long)value).ToArray();
        var distribution = PartyBuffQuantiles.Describe(sample);

        Assert.Equal(20, distribution.N);
        Assert.Equal(1L, distribution.Min);
        Assert.Equal(2L, distribution.P10);
        Assert.Equal(5L, distribution.P25);
        Assert.Equal(10L, distribution.P50);
        Assert.Equal(15L, distribution.P75);
        Assert.Equal(18L, distribution.P90);
        Assert.Equal(20L, distribution.Max);

        var empty = PartyBuffQuantiles.Describe([]);
        Assert.Equal(0, empty.N);
        Assert.Null(empty.Min);
        Assert.Null(empty.P50);
        Assert.Null(empty.Max);
        Assert.Throws<ArgumentException>(() => PartyBuffQuantiles.NearestRank([], 50));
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
                $"--out={output}",
                "--generated-on=2026-10-25",
            };

            Assert.Equal(0, PartyBuffsCommand.Run(arguments));
            var firstReport = File.ReadAllBytes(Path.Combine(output, "lindwurm.json"));
            var firstSummary = File.ReadAllBytes(Path.Combine(output, "summary.json"));
            Assert.Equal(0, PartyBuffsCommand.Run(arguments));
            var secondReport = File.ReadAllBytes(Path.Combine(output, "lindwurm.json"));
            var secondSummary = File.ReadAllBytes(Path.Combine(output, "summary.json"));

            Assert.Equal(firstReport, secondReport);
            Assert.Equal(firstSummary, secondSummary);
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
            Assert.Equal(0, PartyBuffsCommand.Run([
                "--set=reference",
                $"--corpus={Path.Combine(root, "fflogs")}",
                $"--out={output}",
                "--generated-on=2026-10-25",
            ]));

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "lindwurm.json")));
            var report = document.RootElement;
            Assert.Equal(
                [
                    "fight", "generatedOn", "method", "minSamples", "ownBuffs", "parses", "schema",
                    "set", "teammateBuffs", "unknownSources", "warnings",
                ],
                Keys(report));
            Assert.Equal("brd-party-buffs-v1", report.GetProperty("schema").GetString());
            Assert.Equal("lindwurm", report.GetProperty("fight").GetString());
            Assert.Equal("reference", report.GetProperty("set").GetString());
            Assert.Equal("2026-10-25", report.GetProperty("generatedOn").GetString());
            Assert.Equal(10, report.GetProperty("minSamples").GetInt32());

            Assert.Equal(["ids", "n", "sources"], Keys(report.GetProperty("parses")));
            Assert.Equal(2, report.GetProperty("parses").GetProperty("n").GetInt32());
            Assert.Equal(
                ["bardActorId", "cache", "durationMs", "events", "id", "rank"],
                Keys(report.GetProperty("parses").GetProperty("sources")[0]));

            Assert.Equal(
                [
                    "classification", "durations", "minSamples", "overlap", "quantile",
                    "starts", "target",
                ],
                Keys(report.GetProperty("method")));

            var teammate = Assert.Single(report.GetProperty("teammateBuffs").EnumerateArray());
            Assert.Equal(
                [
                    "allStarts", "applications", "durations", "firstStarts", "name", "overlap",
                    "parses", "partyWide", "perParse", "sampleWarning", "section", "sources",
                    "statusId", "targets",
                ],
                Keys(teammate));
            Assert.Equal(1_185, teammate.GetProperty("statusId").GetInt32());
            Assert.Equal("teammate", teammate.GetProperty("section").GetString());
            Assert.Equal(
                ["max", "min", "n", "p10", "p25", "p50", "p75", "p90"],
                Keys(teammate.GetProperty("firstStarts")));
            Assert.Equal(
                ["max", "min", "missingRemove", "n", "p10", "p25", "p50", "p75", "p90"],
                Keys(teammate.GetProperty("durations")));
            Assert.Equal(["counts", "resolutionMs"], Keys(teammate.GetProperty("overlap")));
            Assert.Equal(1_000, teammate.GetProperty("overlap").GetProperty("resolutionMs").GetInt32());
            Assert.Equal(
                ["applications", "firstApplyMs", "firstApplyRefresh", "id", "missingRemove", "rank", "runs"],
                Keys(teammate.GetProperty("perParse")[0]));
            Assert.Equal(
                ["actorIds", "applications", "parses", "subType"],
                Keys(teammate.GetProperty("sources")[0]));

            var own = Assert.Single(report.GetProperty("ownBuffs").EnumerateArray());
            Assert.Equal(141, own.GetProperty("statusId").GetInt32());
            Assert.Equal("own", own.GetProperty("section").GetString());
            Assert.True(own.GetProperty("partyWide").GetBoolean());
            Assert.Equal(2, own.GetProperty("targets").GetArrayLength());

            var unknown = report.GetProperty("unknownSources");
            Assert.NotEmpty(unknown.EnumerateArray());
            Assert.Equal(
                ["applications", "name", "parseIds", "reason", "sourceId", "statuses", "subType"],
                Keys(unknown[0]));
            Assert.Equal(
                ["applications", "name", "statusId"],
                Keys(unknown[0].GetProperty("statuses")[0]));

            var warning = report.GetProperty("warnings");
            Assert.NotEmpty(warning.EnumerateArray());
            Assert.Equal(
                ["code", "detail", "n", "name", "section", "statusId"],
                Keys(warning[0]));

            using var summaryDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "summary.json")));
            Assert.Equal(["generatedOn", "schema", "sets"], Keys(summaryDocument.RootElement));
            var row = Assert.Single(summaryDocument.RootElement.GetProperty("sets").EnumerateArray());
            Assert.Equal(
                [
                    "belowMinSamples", "fight", "ownApplications", "ownStatuses", "parses", "set",
                    "teammateApplications", "teammateStatuses", "unknownSources",
                ],
                Keys(row));
            Assert.Equal(
                ["n", "name", "section", "statusId"],
                Keys(row.GetProperty("belowMinSamples")[0]));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void MissingOrMalformedGeneratedOnExitsTwo()
    {
        Assert.Equal(2, PartyBuffsCommand.Run(["--set=reference"]));
        Assert.Equal(2, PartyBuffsCommand.Run(["--set=reference", "--generated-on=2026-13-99"]));
        Assert.Equal(2, PartyBuffsCommand.Run(["--set=bogus", "--generated-on=2026-10-25"]));
    }

    private static void AssertUnknown(PartyBuffsReport report, long sourceId, string reason)
    {
        Assert.Contains(report.UnknownSources, source =>
            source.SourceId == sourceId && string.Equals(source.Reason, reason, StringComparison.Ordinal));
    }

    private static PartyBuffsReport Analyze(params BardAxesParseInput[] parses) =>
        PartyBuffsAnalyzer.Analyze(parses, "lindwurm", "reference", "2026-10-25");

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
            1d,
            Actors);

    private static readonly BardAxesActor[] Actors =
    [
        new(Bard, "Bard", "Bard"),
        new(21, "Monk", "Monk"),
        new(22, "Astro", "Astrologian"),
        new(24, "Eos", "Pet"),
        new(30, "Mystery", "Unknown"),
        new(40, "Boss", "Boss"),
        new(10, "Lindwurm", "Boss"),
        // 与诗人同名但 actor id 不同：FFLogs 的 actors 是整份报告的，不能当作另一个队友。
        new(8, "Bard", "Bard"),
    ];

    private static string[] Keys(JsonElement element) =>
        element.EnumerateObject()
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static void WriteSyntheticCorpus(string root)
    {
        var fflogs = Path.Combine(root, "fflogs");
        Directory.CreateDirectory(Path.Combine(fflogs, "reference"));
        var sequences = new List<string>();
        for (var rank = 1; rank <= 2; rank++)
        {
            sequences.Add(JsonSerializer.Serialize(new
            {
                rank,
                reportId = "R" + rank,
                fightId = 1,
                bardActorId = Bard,
                durationMs = 10_000,
                actions = new[] { new { t = 0, id = 100, kind = "gcd", mapped = true } },
            }));
        }

        File.WriteAllLines(
            Path.Combine(fflogs, "reference", "reference-sequences.jsonl"),
            sequences,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        for (var rank = 1; rank <= 2; rank++)
        {
            var report = "R" + rank;
            var directory = Path.Combine(fflogs, "v2", report, "f1");
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "meta.json"),
                JsonSerializer.Serialize(new
                {
                    reportCode = report,
                    fightId = 1,
                    startTime = 0L,
                    endTime = 10_000L,
                    durationMs = 10_000L,
                    bardActorId = Bard,
                }));
            File.WriteAllText(
                Path.Combine(directory, "actors.json"),
                JsonSerializer.Serialize(Actors.Select(actor => new
                {
                    id = actor.Id,
                    name = actor.Name,
                    subType = actor.SubType,
                })));
            File.WriteAllLines(
                Path.Combine(directory, "events.jsonl"),
                new[]
                {
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 0L,
                        type = "cast",
                        sourceID = Bard,
                        targetID = Boss,
                        ability = new { guid = 100, name = "Heavy Shot" },
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 1_000L,
                        type = "applybuff",
                        sourceID = 21,
                        targetID = Bard,
                        ability = new { guid = 1_001_185, name = "Brotherhood: Attack" },
                        duration = 20_000L,
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 6_000L,
                        type = "removebuff",
                        sourceID = 21,
                        targetID = Bard,
                        ability = new { guid = 1_001_185, name = "Brotherhood: Attack" },
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 2_000L,
                        type = "applybuff",
                        sourceID = Bard,
                        targetID = Bard,
                        ability = new { guid = 1_000_141, name = "Battle Voice" },
                        duration = 20_000L,
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 2_100L,
                        type = "applybuff",
                        sourceID = Bard,
                        targetID = 21,
                        ability = new { guid = 1_000_141, name = "Battle Voice" },
                        duration = 20_000L,
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 7_000L,
                        type = "removebuff",
                        sourceID = Bard,
                        targetID = Bard,
                        ability = new { guid = 1_000_141, name = "Battle Voice" },
                    }),
                    JsonSerializer.Serialize(new
                    {
                        timestamp = 3_000L,
                        type = "applybuff",
                        sourceID = 30,
                        targetID = Bard,
                        ability = new { guid = 1_000_999, name = "Unknown Buff" },
                        duration = 5_000L,
                    }),
                },
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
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

        public EventLog Buff(long at, string type, long sourceId, long targetId, uint statusId, string name)
        {
            _items.Add(new BardAxesEvent(
                at,
                type,
                sourceId,
                targetId,
                null,
                statusId + 1_000_000u,
                _order++,
                name,
                null));
            return this;
        }
    }
}
