using System.Globalization;
using System.Text;
using AEAssist4.CombatRoutine.DataPipeline.Top20;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// R0.1/R0.2 的冻结清单：合成语料上的行身份、已知性、候选缓存选择、报告级分组与划分、
/// 排除原因、边界与确定性。只写临时目录，不读仓库里的真实缓存。
/// </summary>
public sealed class Top20AuditTests
{
    private const string Report = "AbCdEfGh12345678";
    private static readonly int BardActor = (int)JobIds.Current.Actor("top20", "bard");
    private static readonly int BossActor = (int)JobIds.Current.Actor("top20", "boss");
    private const string GeneratedOn = "2026-10-30";

    [Fact]
    public void CompleteParseIsIncludedAndRequiredGatesPass()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            var result = Audit(corpus, Path.Combine(root, "Schedules"));

            Assert.Equal(0, result.ExitCode);
            var row = Assert.Single(result.Manifest.Rows);
            Assert.Equal("reference#01", row.Identity.ParseId);
            Assert.Equal(Report, row.Identity.Report);
            Assert.Equal(BardActor, row.Identity.BardActorId);
            Assert.Equal("report:" + Report, row.ReportGroup);
            Assert.Equal("bard:Tester", row.PlayerGroup);
            Assert.Equal(Top20Knownness.Declared, row.PlayerGroupKnownness);
            Assert.True(row.Cache.IdentityHitRate >= Top20Audit.MinimumIdentityHitRate);
            Assert.True(row.Cache.EventCountMatches);
            Assert.Equal(3, row.Cache.SourceFiles.Count);
            Assert.All(row.Cache.SourceFiles, file => Assert.Equal(64, file.Sha256.Length));

            var attributes = Observation(row, "attributes");
            Assert.Equal(Top20Knownness.Known, attributes.Knownness);
            Assert.NotNull(attributes.Source);
            Assert.Equal(100d, attributes.Values!["level"]);
            Assert.Equal(3549d, attributes.Values["criticalHit"]);

            var digest = row.Digest;
            Assert.Equal(3, digest.Lines);
            Assert.True(digest.CombatantInfoPresent);
            Assert.Equal([BossActor], digest.BossActorIds);
            Assert.Equal(1, digest.BardCastEvents);
            Assert.Equal(1, digest.BardDamageEvents);

            Assert.Equal(Top20Knownness.Partial, row.Environment.Completeness);
            Assert.Contains("target-lifecycles", row.Environment.Missing);
            Assert.Equal(64, row.Environment.Hash.Length);

            // R1.3：证据分栏。合成语料里没有 targetabilityupdate、没有队友 applybuff、
            // 没有物品使用，所以世界侧只剩 fightStart/durationMs/bossActorId 与 prepull 来源。
            Assert.Equal(Top20Knownness.Known, row.Environment.WorldFacts.FightStart.Knownness);
            Assert.Equal("1000", row.Environment.WorldFacts.FightStart.Value);
            Assert.Equal(Top20Knownness.Known, row.Environment.WorldFacts.DurationMs.Knownness);
            Assert.Equal(60000, row.Environment.WorldFacts.DurationMs.Value);
            Assert.Equal(BossActor, row.Environment.WorldFacts.BossActorId.Value);
            Assert.Empty(row.Environment.WorldFacts.Targetability);
            Assert.Empty(row.Environment.WorldFacts.PartyBuffs);
            Assert.Empty(row.Environment.WorldFacts.ItemUses);
            Assert.Equal("combatantinfo.auras", row.Environment.WorldFacts.PrePullSource.Value);
            // 预测栏必须点名被扣留的东西：规划器不许预知未来队友 buff 与精确击杀点。
            Assert.Contains("future party buff windows", row.Environment.PolicyForecast.Withheld);

            Assert.All(
                result.Manifest.Gates.Where(gate => gate.Required),
                gate => Assert.True(string.Equals(gate.Status, Top20GateStatus.Pass, StringComparison.Ordinal), gate.Id + ": " + gate.Detail));
            Assert.All(
                result.Manifest.Gates.Where(gate => !gate.Required),
                gate => Assert.Equal(Top20GateStatus.Untested, gate.Status));

            Assert.Equal("lindwurm", row.Identity.FightName);
            Assert.Equal(Top20Knownness.Declared, row.Fight.Encounter.Knownness);
            Assert.Equal(104, row.Fight.Encounter.Value);
            Assert.Equal(Top20Knownness.Declared, row.Fight.Patch.Knownness);
            Assert.Equal("7.5", row.Fight.Patch.Value);

            Assert.Equal("none", result.Manifest.Boundary.NetworkAccess);
            Assert.Equal("none", result.Manifest.Boundary.CredentialsRead);
            Assert.Equal("none", result.Manifest.Boundary.CorpusWrites);
            Assert.Equal(1, result.Manifest.Counts.RowsIncluded);
            Assert.Equal(0, result.Manifest.Counts.RowsExcluded);
            Assert.Equal(1, result.Manifest.Counts.ReportClusters);
            Assert.Equal(1, result.Manifest.Counts.PlayerClusters);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void MissingEventsFileIsExcludedInsteadOfBecomingAZeroRow()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root, includeEvents: false);
            var result = Audit(corpus, Path.Combine(root, "Schedules"));

            Assert.Equal(1, result.ExitCode);
            Assert.Empty(result.Manifest.Rows);
            var exclusion = Assert.Single(result.Manifest.Exclusions);
            Assert.Equal("cache-invalid", exclusion.Reason);
            Assert.Equal("reference#01", exclusion.ParseId);
            Assert.False(string.IsNullOrEmpty(exclusion.Detail));

            Assert.Equal(Top20GateStatus.Fail, Gate(result, "cache-completeness").Status);
            Assert.Equal(Top20GateStatus.Fail, Gate(result, "sequence-identity").Status);

            var incomplete = Assert.Single(result.Manifest.Source.IncompleteCacheDirectories);
            Assert.Contains("events.jsonl", incomplete.Missing);
            Assert.Equal(0, result.Manifest.Counts.RowsIncluded);
            Assert.Equal(1, result.Manifest.Counts.RowsExcluded);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void SparseCombatantInfoLeavesSubstatsUnknownWithReason()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root, combatantInfo: SparseCombatantInfo);
            var result = Audit(corpus, Path.Combine(root, "Schedules"));

            Assert.Equal(0, result.ExitCode);
            var row = Assert.Single(result.Manifest.Rows);

            var substats = Observation(row, "substats");
            Assert.Equal(Top20Knownness.Unknown, substats.Knownness);
            Assert.Null(substats.Values);
            Assert.False(string.IsNullOrEmpty(substats.Reason));
            Assert.Contains("determination", substats.Reason);

            var attributes = Observation(row, "attributes");
            Assert.Equal(Top20Knownness.Partial, attributes.Knownness);
            Assert.NotNull(attributes.Source);
            Assert.Contains("dexterity", attributes.Reason);

            var mainStat = Observation(row, "main-stat");
            Assert.Equal(Top20Knownness.Unknown, mainStat.Knownness);
            Assert.Null(mainStat.Values);

            var gear = Observation(row, "gear");
            Assert.Equal(Top20Knownness.Unknown, gear.Knownness);
            Assert.Null(gear.Values);
            Assert.False(string.IsNullOrEmpty(gear.Reason));

            Assert.Equal(Top20GateStatus.Pass, Gate(result, "unknown-never-zero").Status);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void DuplicateCachesSelectTheCopyThatReproducesTheSequence()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            WriteCache(
                corpus,
                CacheRelative("v2-b"),
                bardActor: BardActor,
                events: EventLines(castAt: 2_115, combatantInfo: FullCombatantInfo));
            WriteCache(
                corpus,
                CacheRelative("v2"),
                bardActor: 6,
                events: EventLines(castAt: 40_000, combatantInfo: FullCombatantInfo));

            var result = Audit(corpus, Path.Combine(root, "Schedules"));

            Assert.Equal(0, result.ExitCode);
            var row = Assert.Single(result.Manifest.Rows);
            Assert.Equal("v2-b/" + Report + "/f1", row.Cache.CachePath);
            Assert.Equal(1d, row.Cache.IdentityHitRate, 4);
            Assert.Equal(2, row.Cache.Candidates.Count);
            var selected = Assert.Single(row.Cache.Candidates, candidate => candidate.Selected);
            Assert.Equal("v2-b/" + Report + "/f1", selected.Path);
            Assert.Equal(BardActor, selected.MetaBardActorId);
            var other = Assert.Single(row.Cache.Candidates, candidate => !candidate.Selected);
            Assert.Equal(6, other.MetaBardActorId);
            Assert.True(other.IdentityHitRate < 1d);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void SameReportDifferentFightsShareOneClusterAndOneSplit()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            WriteSequences(corpus, (1, 1), (2, 2));
            WriteCache(
                corpus,
                CacheRelative("v2", fight: 2),
                bardActor: BardActor,
                events: EventLines(castAt: 2_115, combatantInfo: FullCombatantInfo));

            var result = Audit(corpus, Path.Combine(root, "Schedules"));

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(2, result.Manifest.Rows.Count);
            var assignment = Assert.Single(result.Manifest.Splits.Assignments);
            Assert.Equal(Report, assignment.Report);
            Assert.All(result.Manifest.Rows, row => Assert.Equal(assignment.Split, row.Split));
            Assert.All(result.Manifest.Rows, row => Assert.Equal(assignment.Bucket, row.SplitBucket));
            var cluster = Assert.Single(result.Manifest.Clusters.Reports);
            Assert.Equal(2, cluster.Rows);
            Assert.Equal(2, result.Manifest.Rows.Select(row => row.Identity.FightId).Distinct().Count());
            Assert.Equal(["lindwurm"], cluster.Fights);
            Assert.Empty(result.Manifest.Splits.Leakage);
            Assert.Equal(Top20GateStatus.Pass, Gate(result, "split-report-disjoint").Status);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void RerunsAreByteIdenticalAndNeverTouchTheTokenFile()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            WriteToken(corpus, "secret-token-value");
            var schedules = Path.Combine(root, "Schedules");
            var first = Path.Combine(root, "out", "first.json");
            var second = Path.Combine(root, "out", "second.json");

            Assert.Equal(0, RunCommand(corpus, schedules, first));
            Assert.Equal(0, RunCommand(corpus, schedules, second));

            var firstBytes = File.ReadAllBytes(first);
            var secondBytes = File.ReadAllBytes(second);
            Assert.Equal(firstBytes, secondBytes);
            Assert.False(File.Exists(first + ".staging"));

            var text = Encoding.UTF8.GetString(firstBytes);
            Assert.DoesNotContain(".token.json", text, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-token-value", text, StringComparison.Ordinal);
            Assert.Contains("\"schema\": \"brd-top20-manifest\"", text, StringComparison.Ordinal);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void OutPathInsideTheCorpusIsRejectedAsUsageError()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            var schedules = Path.Combine(root, "Schedules");
            Assert.Equal(2, RunCommand(corpus, schedules, Path.Combine(corpus, "top20-audit.json")));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void MissingSourceCommitFailsProvenanceAndNothingElse()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            var result = Top20Audit.Run(new Top20AuditRequest(
                Corpus: corpus,
                GeneratedOn: GeneratedOn,
                SourceCommit: null,
                SourceWorktree: "dirty",
                SchedulesDirectory: Path.Combine(root, "Schedules"),
                Sets: ["reference"]));

            Assert.Equal(1, result.ExitCode);
            Assert.Equal(Top20GateStatus.Fail, Gate(result, "source-provenance").Status);
            Assert.Equal(Top20Knownness.Unknown, result.Manifest.Source.SourceCommit.Knownness);
            Assert.Null(result.Manifest.Source.SourceCommit.Value);
            Assert.All(
                result.Manifest.Gates.Where(gate => gate.Required && gate.Id != "source-provenance"),
                gate => Assert.Equal(Top20GateStatus.Pass, gate.Status));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void DeclarationMismatchFailsDeclarationSourceAndLeavesIdentityUnknown()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            var schedules = Path.Combine(root, "Schedules");
            File.WriteAllText(
                Path.Combine(schedules, "lindwurm.json"),
                """{"id":"lindwurm","encounter":999,"zone":1327,"patch":"7.5"}""");

            var result = Audit(corpus, schedules);

            Assert.Equal(1, result.ExitCode);
            Assert.Equal(Top20GateStatus.Fail, Gate(result, "declaration-source").Status);
            var row = Assert.Single(result.Manifest.Rows);
            Assert.Equal(Top20Knownness.Unknown, row.Fight.Encounter.Knownness);
            Assert.Null(row.Fight.Encounter.Value);
            Assert.False(string.IsNullOrEmpty(row.Fight.Encounter.Reason));
            Assert.Equal(1327, row.Fight.Zone.Value);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void UnknownSetNameIsRejectedAsUsageError()
    {
        var root = NewTempRoot();
        try
        {
            var corpus = BuildCorpus(root);
            var schedules = Path.Combine(root, "Schedules");
            var outPath = Path.Combine(root, "out", "audit.json");
            var exit = Top20AuditCommand.Run(
            [
                "--corpus=" + corpus,
                "--out=" + outPath,
                "--generated-on=" + GeneratedOn,
                "--source-commit=abc1234",
                "--source-worktree=dirty",
                "--schedules=" + schedules,
                "--set=reference-999",
            ]);

            Assert.Equal(2, exit);
            Assert.False(File.Exists(outPath));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    private static Top20AuditResult Audit(string corpus, string schedules) =>
        Top20Audit.Run(new Top20AuditRequest(
            Corpus: corpus,
            GeneratedOn: GeneratedOn,
            SourceCommit: "abc1234",
            SourceWorktree: "dirty",
            SchedulesDirectory: schedules,
            Sets: ["reference"]));

    private static int RunCommand(string corpus, string schedules, string outPath) =>
        Top20AuditCommand.Run(
        [
            "--corpus=" + corpus,
            "--out=" + outPath,
            "--generated-on=" + GeneratedOn,
            "--source-commit=abc1234",
            "--source-worktree=dirty",
            "--schedules=" + schedules,
            "--set=reference",
        ]);

    private static Top20Gate Gate(Top20AuditResult result, string id) =>
        result.Manifest.Gates.Single(gate => string.Equals(gate.Id, id, StringComparison.Ordinal));

    private static Top20Observation Observation(Top20ManifestRow row, string key) =>
        row.Observations.Single(observation => string.Equals(observation.Key, key, StringComparison.Ordinal));

    private static string BuildCorpus(string root, bool includeEvents = true, string combatantInfo = FullCombatantInfo)
    {
        var corpus = Path.Combine(root, "fflogs");
        var schedules = Path.Combine(root, "Schedules");
        Directory.CreateDirectory(schedules);
        File.WriteAllText(Path.Combine(schedules, "lindwurm.json"), """{"id":"lindwurm","encounter":104,"zone":1327,"patch":"7.5"}""");
        File.WriteAllText(Path.Combine(schedules, "m1s.json"), """{"id":"m1s","encounter":101,"zone":73}""");
        File.WriteAllText(Path.Combine(schedules, "m2s.json"), """{"id":"m2s","encounter":102,"zone":73}""");

        Directory.CreateDirectory(Path.Combine(corpus, "reference"));
        WriteSequences(corpus, (1, 1));

        WriteCache(
            corpus,
            CacheRelative("v2", fight: 1),
            bardActor: BardActor,
            events: EventLines(castAt: 2_115, combatantInfo: combatantInfo),
            includeEvents: includeEvents);
        return corpus;
    }

    private static string CacheRelative(string group, int fight = 1) =>
        string.Create(CultureInfo.InvariantCulture, $"{group}/{Report}/f{fight}");

    private static void WriteSequences(string corpus, params (int Rank, int Fight)[] rows)
    {
        var builder = new StringBuilder();
        foreach (var (rank, fight) in rows)
        {
            builder.Append(
                """{"rank":@RANK@,"player":"Tester","server":"","patch":0,"reportId":"@REPORT@","fightId":@FIGHT@,"bardActorId":@BARD@,"bossActorId":@BOSS@,"aDPS":0,"rDPS":0,"durationMs":60000,"kill":true,"actions":[{"t":1115,"id":7407,"name":"stormbite","kind":"gcd","mapped":true,"target":"boss"}]}"""
                    .Replace("@RANK@", rank.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("@REPORT@", Report, StringComparison.Ordinal)
                    .Replace("@FIGHT@", fight.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("@BARD@", BardActor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("@BOSS@", BossActor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
            builder.Append('\n');
        }

        File.WriteAllText(Path.Combine(corpus, "reference", "reference-sequences.jsonl"), builder.ToString());
    }

    private static void WriteCache(
        string corpus,
        string relative,
        int bardActor,
        IReadOnlyList<string> events,
        bool includeEvents = true)
    {
        var directory = Path.Combine(corpus, relative);
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "meta.json"),
            """{"reportCode":"@REPORT@","fightId":@FIGHT@,"realm":"cn","fightName":"Vamp Fatale","startTime":1000,"endTime":61000,"durationMs":60000,"bardActorId":@BARD@,"kill":true,"fetchedAtUtc":"2026-10-30T00:00:00Z","eventCount":@COUNT@,"requests":1}"""
                .Replace("@REPORT@", Report, StringComparison.Ordinal)
                .Replace("@FIGHT@", FightOf(relative).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("@BARD@", bardActor.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("@COUNT@", events.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        File.WriteAllText(
            Path.Combine(directory, "actors.json"),
            """[{"id":9,"gameId":23,"name":"Tester","subType":"Player"},{"id":20,"gameId":0,"name":"Vamp Fatale","subType":"Boss"}]""");

        if (includeEvents)
            File.WriteAllText(Path.Combine(directory, "events.jsonl"), string.Join('\n', events) + "\n");
    }

    private static int FightOf(string relative)
    {
        var name = Path.GetFileName(relative);
        return int.Parse(name.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture);
    }

    private static void WriteToken(string corpus, string value) =>
        File.WriteAllText(
            Path.Combine(corpus, "reference", ".token.json"),
            """{"access_token":"@TOKEN@"}""".Replace("@TOKEN@", value, StringComparison.Ordinal));

    private static IReadOnlyList<string> EventLines(int castAt, string combatantInfo) =>
    [
        CombatantInfoAt(1_000, combatantInfo),
        """{"timestamp":@T@,"type":"cast","sourceID":9,"targetID":20,"ability":{"guid":7407,"name":"stormbite"}}"""
            .Replace("@T@", castAt.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal),
        """{"timestamp":2500,"type":"damage","sourceID":9,"targetID":20,"ability":{"guid":7407,"name":"stormbite"},"amount":1234}""",
    ];

    private static string CombatantInfoAt(long timestamp, string body) =>
        """{"timestamp":@T@,"type":"combatantinfo","sourceID":9,@BODY@}"""
            .Replace("@T@", timestamp.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("@BODY@", body.Trim(), StringComparison.Ordinal);

    private const string FullCombatantInfo = """
"level":100,"simulatedCrit":0.275,"simulatedDirectHit":0.31,"strength":400,"dexterity":6841,"vitality":5200,"intelligence":300,"mind":280,"piety":160,"attack":7000,"directHit":2035,"criticalHit":3549,"attackMagicPotency":900,"healMagicPotency":800,"determination":2509,"skillSpeed":420,"spellSpeed":420,"tenacity":420,"gear":[],"auras":[]
""";

    private const string SparseCombatantInfo = """
"level":100,"simulatedCrit":0.275,"simulatedDirectHit":0.31,"gear":[],"auras":[]
""";

    private static string NewTempRoot() => Path.Combine(
        Path.GetTempPath(),
        "dsh-top20-audit",
        Guid.NewGuid().ToString("N"));

    private static void DeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响断言结果。
        }
    }
}
