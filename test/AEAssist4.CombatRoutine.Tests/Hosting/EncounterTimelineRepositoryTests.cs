using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴仓库（Timelines/<repo>/）扫描与拒绝规则：官方 _baseline 优先，第三方仓库名不得占用 _baseline。
public sealed class EncounterTimelineRepositoryTests
{
    private const string ValidScript = """
        using AEAssist4.CombatRoutine.Contracts;
        public sealed class RepoJobScript : ITimelineJobScript
        {
            public void Configure(ITimelineJobPlan plan)
            {
                plan.Phases("*");
                plan.OnPhaseEnter("*").ApplyMutation("burst.on");
            }
        }
        """;

    [Fact]
    public void FindsOfficialBaselineRepositoryCandidate()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: true);
        var hash = WriteEncounter(dir.Path, "_baseline/encounters/default/m2s.encounter.json", "m2s");
        WriteJobPackage(dir.Path, "_baseline/jobs/default/bard/bard.job.json", "bard", "m2s", hash);

        var candidate = Assert.Single(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));

        Assert.Equal("bard.job", candidate.Name);
        Assert.Equal("_baseline", candidate.RepositoryId);
        Assert.Equal("_baseline", candidate.RepositoryDisplayName);
    }

    [Fact]
    public void QualifiesThirdPartyCandidateNamesWithRepositoryId()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "myrepo");
        var hash = WriteEncounter(dir.Path, "myrepo/encounters/default/m2s.encounter.json", "m2s");
        WriteJobPackage(dir.Path, "myrepo/jobs/default/bard/bard.job.json", "bard", "m2s", hash);

        var candidate = Assert.Single(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));

        Assert.Equal("bard.job@myrepo", candidate.Name);
        Assert.Equal("myrepo", candidate.RepositoryId);
    }

    [Fact]
    public void ListsBaselineBeforeThirdPartyRepositories()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: true);
        WriteManifest(dir.Path, "myrepo");
        var hash = WriteEncounter(dir.Path, "_baseline/encounters/default/m2s.encounter.json", "m2s");
        WriteJobPackage(dir.Path, "_baseline/jobs/default/bard/bard.job.json", "bard", "m2s", hash);
        WriteJobPackage(dir.Path, "myrepo/jobs/default/bard/bard.job.json", "bard", "m2s", hash);

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard");

        Assert.Equal(2, candidates.Count);
        Assert.Equal("bard.job", candidates[0].Name);
        Assert.Equal("bard.job@myrepo", candidates[1].Name);
    }

    [Fact]
    public void RejectsBaselineDirectoryWithoutOfficialManifest()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: false);
        WriteFile(dir.Path, "_baseline/default/bard.json", """{"schemaVersion":4,"acrId":"bard","encounterId":"m2s","encounterHash":"0123456789abcdef","scripts":["s.cs"]}""");

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void RejectsBaselineDirectoryWithNoManifestAtAll()
    {
        using var dir = new TemporaryDirectory();
        WriteFile(dir.Path, "_baseline/default/bard.json", """{"schemaVersion":4,"acrId":"bard","encounterId":"m2s","encounterHash":"0123456789abcdef","scripts":["s.cs"]}""");

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void RejectsRepositoryWhoseManifestIdDiffersFromDirectoryName()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "myrepo", id: "somebody-else");
        WriteFile(dir.Path, "myrepo/default/bard.json", """{"schemaVersion":4,"acrId":"bard","encounterId":"m2s","encounterHash":"0123456789abcdef","scripts":["s.cs"]}""");

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void RejectsThirdPartyRepositoryDeclaringItselfOfficial()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "myrepo", official: true);
        WriteFile(dir.Path, "myrepo/default/bard.json", """{"schemaVersion":4,"acrId":"bard","encounterId":"m2s","encounterHash":"0123456789abcdef","scripts":["s.cs"]}""");

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void ResolvesEncounterFromBaselineRepositoryForThirdPartyJobAxis()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: true);
        WriteManifest(dir.Path, "myrepo");

        var hash = WriteEncounter(dir.Path, "_baseline/encounters/1228/m2s.encounter.json", "m2s");
        var jobPath = WriteJobPackage(dir.Path, "myrepo/jobs/1228/bard/m2s.job.json", "bard", "m2s", hash);

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard");
        var candidate = Assert.Single(candidates, item => item.RepositoryId == "myrepo");
        Assert.Equal(jobPath, candidate.FilePath);

        var result = new EncounterTimelineLoader().Load(
            jobPath,
            PackageSessionKey.Create("bard"),
            new HashSet<string>(["burst.on"], StringComparer.Ordinal),
            new HashSet<string>(["cmd"], StringComparer.Ordinal),
            new HashSet<string>(["hotkey.opener"], StringComparer.Ordinal),
            new HashSet<string>(["heavy-shot"], StringComparer.Ordinal),
            new HashSet<string>(["burst.ready"], StringComparer.Ordinal));

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
        Assert.NotNull(result.Publication?.Schedule);
        Assert.NotNull(result.Publication?.JobPlan);
        result.CompiledScript?.Dispose();
    }

    [Fact]
    public void KeepsLegacyFlatLayoutCandidatesUnqualified()
    {
        using var dir = new TemporaryDirectory();
        var hash = WriteEncounter(dir.Path, "encounters/default/m9s.encounter.json", "m9s");
        WriteJobPackage(dir.Path, "jobs/default/bard/m9s.job.json", "bard", "m9s", hash);

        var candidate = Assert.Single(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));

        Assert.Equal("m9s.job", candidate.Name);
        Assert.Equal("_baseline", candidate.RepositoryId);
    }

    private static void WriteManifest(string root, string repository, string? id = null, bool official = false)
        => WriteFile(
            root,
            Path.Combine(repository, "timeline-repo.json"),
            $$"""
              {
                "schema": "aeassist4-timeline-repo-v1",
                "id": "{{id ?? repository}}",
                "displayName": "{{repository}}",
                "official": {{(official ? "true" : "false")}}
              }
              """);

    private static string WriteEncounter(string root, string relativePath, string id)
    {
        var json = $$$"""{"schemaVersion":4,"kind":"encounter","id":"{{{id}}}","schedule":{"lengthMs":1000,"segments":[]}}""";
        var path = WriteFile(root, relativePath, json);
        using var doc = JsonDocument.Parse(json);
        return TimelineScheduleHash.Of(TimelineScheduleReader.Read(doc.RootElement.GetProperty("schedule"), path));
    }

    private static string WriteJobPackage(string root, string relativeJobPath, string acrId, string encounterId, string hash)
    {
        var jobPath = Path.Combine(root, "Timelines", relativeJobPath.Replace('/', Path.DirectorySeparatorChar));
        var jobDir = Path.GetDirectoryName(jobPath)!;
        var scriptsDir = Path.Combine(jobDir, "scripts");
        Directory.CreateDirectory(scriptsDir);
        File.WriteAllText(Path.Combine(scriptsDir, "Job.cs"), ValidScript);
        File.WriteAllText(jobPath, $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "{{acrId}}",
              "encounterId": "{{encounterId}}",
              "encounterHash": "{{hash}}",
              "scripts": [ "scripts/Job.cs" ]
            }
            """);
        return jobPath;
    }

    private static string WriteFile(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, "Timelines", relativePath.Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        File.WriteAllText(path, content);
        return path;
    }
}
