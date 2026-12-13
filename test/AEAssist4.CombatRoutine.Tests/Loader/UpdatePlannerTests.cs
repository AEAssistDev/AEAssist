using System.Security.Cryptography;
using System.Text;
using AEAssist4.Loader.Updater;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// 更新计划：差异分类、首次安装不删除、外部 ACR 跳过、受管旧文件清理。
public sealed class UpdatePlannerTests
{
    [Fact]
    public void FirstRunDownloadsEverythingAndDeletesNothing()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        var manifest = Manifest(Entry("Core/AEAssist4.dll", "core", "core-a"), Entry("ACR/BardAI/BardAI.dll", "acr", "bard"));

        var plan = UpdatePlanner.Create(manifest, layout, new UpdateState());

        Assert.Equal(2, plan.ToDownload.Count);
        Assert.Empty(plan.Unchanged);
        Assert.Empty(plan.StaleManagedFiles);
        Assert.Equal(2, plan.EffectiveFileCount);
    }

    [Fact]
    public void FreshRootMapsCoreFilesUnderCoreDirectory()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        Directory.CreateDirectory(root);
        var layout = RuntimeLayout.ResolveForRoot(root);

        Assert.Equal(
            Path.GetFullPath(Path.Combine(root, "Core", "AEAssist4.dll")),
            Path.GetFullPath(UpdatePlanner.MapTarget(layout, "Core/AEAssist4.dll")));
        Assert.Equal(
            Path.GetFullPath(Path.Combine(root, "Core", "zh-Hans", "AEAssist4.resources.dll")),
            Path.GetFullPath(UpdatePlanner.MapTarget(layout, "Core/zh-Hans/AEAssist4.resources.dll")));
        Assert.Equal(
            Path.GetFullPath(Path.Combine(root, "Resources", "icon.png")),
            Path.GetFullPath(UpdatePlanner.MapTarget(layout, "Resources/icon.png")));
        Assert.Equal(
            Path.GetFullPath(Path.Combine(root, "TimelineSkills", "cli", "validator.dll")),
            Path.GetFullPath(UpdatePlanner.MapTarget(layout, "TimelineSkills/cli/validator.dll")));
    }

    [Fact]
    public void TimelineEntryMapsUnderTheTimelinesDirectory()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);

        var target = UpdatePlanner.MapTarget(layout, "Timelines/_baseline/jobs/savage/war/m9s.job.json");

        Assert.Equal(
            Path.Combine(layout.TimelinesDirectory, "_baseline", "jobs", "savage", "war", "m9s.job.json"),
            Path.GetFullPath(target));
    }

    [Fact]
    public void MatchingHashMarksFileUnchangedAndKeepsCachedStamp()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        var bytes = Encoding.UTF8.GetBytes("core-a");
        var target = Path.Combine(layout.CoreDirectory, "AEAssist4.dll");
        Directory.CreateDirectory(layout.CoreDirectory);
        File.WriteAllBytes(target, bytes);

        var info = new FileInfo(target);
        var state = new UpdateState
        {
            LocalFiles =
            {
                ["Core/AEAssist4.dll"] = new LocalFileStamp
                {
                    Size = info.Length,
                    MtimeUtcTicks = info.LastWriteTimeUtc.Ticks,
                    Sha256 = Sha(bytes),
                },
            },
        };

        var plan = UpdatePlanner.Create(Manifest(Entry("Core/AEAssist4.dll", "core", "core-a")), layout, state);

        Assert.Empty(plan.ToDownload);
        Assert.Single(plan.Unchanged);
        Assert.Equal("Core/AEAssist4.dll", plan.Unchanged[0]);
    }

    [Fact]
    public void StaleManagedFileIsDeletedOnlyWhenItExistsAndIsNotInManifest()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        var oldPath = Path.Combine(layout.CoreDirectory, "Old.dll");
        var gonePath = Path.Combine(layout.CoreDirectory, "Gone.dll");
        Directory.CreateDirectory(layout.CoreDirectory);
        File.WriteAllText(oldPath, "old");

        var state = new UpdateState { ManagedFiles = ["Core/Old.dll", "Core/Gone.dll"] };
        var plan = UpdatePlanner.Create(Manifest(Entry("Core/New.dll", "core", "new")), layout, state);

        Assert.Equal(new[] { "Core/Old.dll" }, plan.StaleManagedFiles);
    }

    [Fact]
    public void EmbeddedLogoUpgradeOnlyRetiresManagedResources()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        Directory.CreateDirectory(layout.ResourcesDirectory);
        File.WriteAllText(Path.Combine(layout.ResourcesDirectory, "AE2Logo.png"), "old");
        File.WriteAllText(Path.Combine(layout.ResourcesDirectory, "custom.png"), "external");

        var state = new UpdateState { ManagedFiles = ["Resources/AE2Logo.png"] };
        var plan = UpdatePlanner.Create(Manifest(Entry("Core/AEAssist4.dll", "core", "new")), layout, state);

        Assert.Equal("Resources/AE2Logo.png", Assert.Single(plan.StaleManagedFiles));
    }

    [Fact]
    public void ExternalAcrPackageIsSkippedEntirely()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        var packageDir = Path.Combine(layout.AcrRootDirectory, "External");
        Directory.CreateDirectory(packageDir);
        File.WriteAllText(Path.Combine(packageDir, UpdatePlanner.ExternalAcrMarkerFileName), "{}");

        var manifest = Manifest(
            Entry("ACR/External/External.dll", "acr", "external"),
            Entry("ACR/BardAI/BardAI.dll", "acr", "bard"));

        var plan = UpdatePlanner.Create(manifest, layout, new UpdateState());

        Assert.Contains("External", plan.SkippedExternalAcrPackages);
        Assert.DoesNotContain(plan.EffectivePaths, path => path.Contains("External", StringComparison.Ordinal));
        Assert.Single(plan.ToDownload);
    }

    [Fact]
    public void ExternalAcrPackageIsSkippedEvenWhenLegacyManifestOmitsModule()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        var packageDir = Path.Combine(layout.AcrRootDirectory, "External");
        Directory.CreateDirectory(packageDir);
        File.WriteAllText(Path.Combine(packageDir, UpdatePlanner.ExternalAcrMarkerFileName), "{}");

        var plan = UpdatePlanner.Create(
            Manifest(Entry("ACR/External/External.dll", null, "external")),
            layout,
            new UpdateState());

        Assert.Contains("External", plan.SkippedExternalAcrPackages);
        Assert.Empty(plan.ToDownload);
    }

    [Fact]
    public void RemovedAcrPackageKeepsInstalledFiles()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        var oldPath = Path.Combine(layout.AcrRootDirectory, "Old", "Old.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(oldPath)!);
        File.WriteAllText(oldPath, "old");

        var state = new UpdateState { ManagedFiles = ["ACR/Old/Old.dll"] };
        var plan = UpdatePlanner.Create(Manifest(Entry("Core/AEAssist4.dll", "core", "core-a")), layout, state);

        Assert.Empty(plan.StaleManagedFiles);
    }

    [Fact]
    public void StaleFileInsideStillPublishedAcrPackageIsDeleted()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(temp.Path);
        var stale = Path.Combine(layout.AcrRootDirectory, "BardAI", "Removed.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, "old");

        var state = new UpdateState { ManagedFiles = ["ACR/BardAI/Removed.dll"] };
        var manifest = Manifest(Entry("ACR/BardAI/BardAI.dll", "acr", "bard"));

        var plan = UpdatePlanner.Create(manifest, layout, state);

        Assert.Equal(new[] { "ACR/BardAI/Removed.dll" }, plan.StaleManagedFiles);
    }

    private static UpdateManifest Manifest(params UpdateFileEntry[] files) => new()
    {
        SchemaVersion = 1,
        Files = [.. files],
    };

    private static UpdateFileEntry Entry(string path, string? module, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new UpdateFileEntry
        {
            Path = path,
            Module = module,
            Size = bytes.Length,
            Sha256 = Sha(bytes),
        };
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
