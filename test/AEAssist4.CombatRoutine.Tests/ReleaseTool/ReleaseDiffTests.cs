using AEAssist4.ReleaseTool.Core;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.ReleaseTool;

// 云端差异：只上传变化文件，只清理受管目录与本次发布的 ACR 包。
public sealed class ReleaseDiffTests
{
    [Theory]
    [InlineData("Timelines/_baseline/jobs/savage/war/m9s.job.json", "timelines")]
    [InlineData("Timelines/thirdparty/jobs/savage/war/m9s.job.json", null)]
    [InlineData("Timelines/encounters/default/m9s.encounter.json", null)]
    [InlineData("TimelineSkills/cli/a.dll", "timeline-skills")]
    public void InfersTimelineModulesOnlyForTheOfficialBaselineRepository(string path, string? expected)
    {
        // 只有 Timelines/_baseline/ 下的文件归 Loader 管；第三方仓库目录留给各自的仓库工具。
        Assert.Equal(expected, ReleasePathRules.InferModule(path));
    }

    [Fact]
    public void FirstPublishUploadsEverything()
    {
        var local = Manifest(
            Entry("Core/a.dll", "aa"),
            Entry("ACR/BardAI/BardAI.dll", "bb"));

        var plan = ReleaseDiff.Compute(local, null, new ReleaseDiffOptions());

        Assert.True(plan.FirstPublish);
        Assert.Equal(
            new[] { "ACR/BardAI/BardAI.dll", "Core/a.dll" },
            plan.Upload.Select(f => f.Path));
        Assert.Empty(plan.Delete);
        Assert.Empty(plan.Unchanged);
    }

    [Fact]
    public void ChangedAndNewFilesUploadUnchangedSkipped()
    {
        var local = Manifest(
            Entry("Core/same.dll", "aa"),
            Entry("Core/changed.dll", "bb"),
            Entry("Core/new.dll", "cc"));
        var remote = Manifest(
            Entry("Core/same.dll", "aa"),
            Entry("Core/changed.dll", "old"));

        var plan = ReleaseDiff.Compute(local, remote, new ReleaseDiffOptions());

        Assert.Equal(
            new[] { "Core/changed.dll", "Core/new.dll" },
            plan.Upload.Select(f => f.Path));
        Assert.Equal(new[] { "Core/same.dll" }, plan.Unchanged.Select(f => f.Path));
    }

    [Fact]
    public void DeletesStaleFilesOnlyUnderManagedRootsAndSelectedAcrPackages()
    {
        var local = Manifest(Entry("Core/new.dll", "new"));
        var remote = Manifest(
            Entry("Core/old.dll", "old"),
            Entry("Resources/old.png", "old"),
            Entry("TimelineSkills/old.txt", "old"),
            Entry("ACR/BardAI/old.dll", "old"),
            Entry("ACR/GoneAI/old.dll", "old"),
            Entry("Timelines/user.json", "user"));

        var plan = ReleaseDiff.Compute(local, remote, new ReleaseDiffOptions
        {
            SelectedAcrPackages = ["BardAI"],
        });

        Assert.Equal(
            new[]
            {
                "ACR/BardAI/old.dll",
                "Core/old.dll",
                "Resources/old.png",
                "TimelineSkills/old.txt",
            },
            plan.Delete.Select(f => f.Path));
        Assert.DoesNotContain(plan.Delete, f => f.Path.StartsWith("ACR/GoneAI/", StringComparison.Ordinal));
        Assert.DoesNotContain(plan.Delete, f => f.Path.StartsWith("Timelines/", StringComparison.Ordinal));
    }

    [Fact]
    public void KeepStaleNeverDeletes()
    {
        var local = Manifest(Entry("Core/new.dll", "new"));
        var remote = Manifest(Entry("Core/old.dll", "old"));

        var plan = ReleaseDiff.Compute(local, remote, new ReleaseDiffOptions
        {
            KeepStale = true,
            SelectedAcrPackages = ["BardAI"],
        });

        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void DiffsAndDeletesLoaderFilesAlongsideContentFiles()
    {
        var local = new ReleaseManifest
        {
            SchemaVersion = 1,
            Files = [Entry("Core/a.dll", "core1")],
            Loader = new ReleaseLoaderPackage
            {
                Version = "1.0.6",
                Files =
                [
                    new ReleaseFileEntry { Path = "Loader/AEAssist4.Loader.dll", Module = "loader", Size = 1, Sha256 = "newdll" },
                    new ReleaseFileEntry { Path = "Loader/AEAssist4.Loader.json", Module = "loader", Size = 1, Sha256 = "samejson" },
                ],
            },
        };
        var remote = new ReleaseManifest
        {
            SchemaVersion = 1,
            Files = [Entry("Core/a.dll", "core1")],
            Loader = new ReleaseLoaderPackage
            {
                Version = "1.0.5",
                Files =
                [
                    new ReleaseFileEntry { Path = "Loader/AEAssist4.Loader.dll", Module = "loader", Size = 1, Sha256 = "olddll" },
                    new ReleaseFileEntry { Path = "Loader/AEAssist4.Loader.json", Module = "loader", Size = 1, Sha256 = "samejson" },
                    new ReleaseFileEntry { Path = "Loader/AEAssist4.Loader.pdb", Module = "loader", Size = 1, Sha256 = "oldpdb" },
                ],
            },
        };

        var plan = ReleaseDiff.Compute(local, remote, new ReleaseDiffOptions());

        Assert.Equal(["Loader/AEAssist4.Loader.dll"], plan.Upload.Select(f => f.Path));
        Assert.Equal(["Loader/AEAssist4.Loader.pdb"], plan.Delete.Select(f => f.Path));
        Assert.Contains(plan.Unchanged, f => f.Path == "Loader/AEAssist4.Loader.json");
    }

    private static ReleaseManifest Manifest(params ReleaseFileEntry[] files) => new()
    {
        SchemaVersion = 1,
        Files = [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)],
    };

    private static ReleaseFileEntry Entry(string path, string sha) => new()
    {
        Path = path,
        Module = ReleasePathRules.InferModule(path) ?? "other",
        Size = 1,
        Sha256 = sha,
    };
}
