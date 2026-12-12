using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴仓库（Timelines/<repo>/）扫描与拒绝规则：官方 _baseline 优先，第三方仓库名不得占用 _baseline。
public sealed class EncounterTimelineRepositoryTests
{
    private static readonly string ValidTimeline =
        """{"schemaVersion":4,"acrId":"bard","root":{"kind":"delay","durationMs":100}}""";

    [Fact]
    public void FindsOfficialBaselineRepositoryCandidate()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: true);
        WriteFile(dir.Path, "_baseline/default/bard.json", ValidTimeline);

        var candidate = Assert.Single(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));

        Assert.Equal("bard", candidate.Name);
        Assert.Equal("_baseline", candidate.RepositoryId);
        Assert.Equal("_baseline", candidate.RepositoryDisplayName);
    }

    [Fact]
    public void QualifiesThirdPartyCandidateNamesWithRepositoryId()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "myrepo");
        WriteFile(dir.Path, "myrepo/default/bard.json", ValidTimeline);

        var candidate = Assert.Single(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));

        // 同名文件跨仓库必须可区分：第三方候选名追加 @仓库id，ImGui ID 与选择键都靠它保持唯一。
        Assert.Equal("bard@myrepo", candidate.Name);
        Assert.Equal("myrepo", candidate.RepositoryId);
    }

    [Fact]
    public void ListsBaselineBeforeThirdPartyRepositories()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: true);
        WriteManifest(dir.Path, "myrepo");
        WriteFile(dir.Path, "_baseline/default/bard.json", ValidTimeline);
        WriteFile(dir.Path, "myrepo/default/bard.json", ValidTimeline);

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard");

        Assert.Equal(2, candidates.Count);
        Assert.Equal("bard", candidates[0].Name);
        Assert.Equal("bard@myrepo", candidates[1].Name);
    }

    [Fact]
    public void RejectsBaselineDirectoryWithoutOfficialManifest()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: false);
        WriteFile(dir.Path, "_baseline/default/bard.json", ValidTimeline);

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void RejectsBaselineDirectoryWithNoManifestAtAll()
    {
        using var dir = new TemporaryDirectory();
        WriteFile(dir.Path, "_baseline/default/bard.json", ValidTimeline);

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void RejectsRepositoryWhoseManifestIdDiffersFromDirectoryName()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "myrepo", id: "somebody-else");
        WriteFile(dir.Path, "myrepo/default/bard.json", ValidTimeline);

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void RejectsThirdPartyRepositoryDeclaringItselfOfficial()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "myrepo", official: true);
        WriteFile(dir.Path, "myrepo/default/bard.json", ValidTimeline);

        Assert.Empty(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));
    }

    [Fact]
    public void ResolvesEncounterFromBaselineRepositoryForThirdPartyJobAxis()
    {
        using var dir = new TemporaryDirectory();
        WriteManifest(dir.Path, "_baseline", official: true);
        WriteManifest(dir.Path, "myrepo");

        const string encounterJson =
            """{"schemaVersion":4,"kind":"encounter","id":"m2s","schedule":{"lengthMs":1000,"segments":[]}}""";
        var encounterPath = WriteFile(dir.Path, "_baseline/encounters/1228/m2s.encounter.json", encounterJson);
        using var document = System.Text.Json.JsonDocument.Parse(encounterJson);
        var schedule = TimelineScheduleReader.Read(document.RootElement.GetProperty("schedule"), encounterPath);
        var hash = TimelineScheduleHash.Of(schedule);

        var jobPath = WriteFile(dir.Path, "myrepo/jobs/1228/bard/m2s.job.json", $$"""
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "encounterId": "m2s",
              "encounterHash": "{{hash}}",
              "burstPlan": [],
              "mitigationPlan": []
            }
            """);

        var candidates = new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard");
        var candidate = Assert.Single(candidates, item => item.RepositoryId == "myrepo");
        Assert.Equal(jobPath, candidate.FilePath);

        // 职业轴在第三方仓库、副本轴在官方基线仓库：解析顺序为「本仓库 → _baseline → 旧式扁平」。
        var result = new EncounterTimelineLoader().Load(
            jobPath,
            PackageSessionKey.Create("bard"),
            new HashSet<string>(["burst.on"], StringComparer.Ordinal),
            new HashSet<string>(["cmd"], StringComparer.Ordinal),
            new HashSet<string>(["hotkey.opener"], StringComparer.Ordinal),
            new HashSet<string>(["heavy-shot"], StringComparer.Ordinal),
            new HashSet<string>(["burst.on"], StringComparer.Ordinal));

        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, result.Outcome);
        Assert.NotNull(result.Publication?.Schedule);
    }

    [Fact]
    public void KeepsLegacyFlatLayoutCandidatesUnqualified()
    {
        using var dir = new TemporaryDirectory();
        WriteFile(dir.Path, "default/m9s.json", """{"schemaVersion":4,"acrId":"bard","root":{"kind":"delay","durationMs":100}}""");

        var candidate = Assert.Single(new EncounterTimelineLoader().FindCandidates(dir.Path, 1228, "bard"));

        Assert.Equal("m9s", candidate.Name);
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

    private static string WriteFile(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, "Timelines", relativePath.Replace('/', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        File.WriteAllText(path, content);
        return path;
    }
}
