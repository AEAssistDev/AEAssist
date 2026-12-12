using AEAssist4.Loader.Updater;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// 更新计划：可选内容包只安装勾选的模块，取消勾选后其受管文件会被清理。
public sealed class UpdatePlannerOptionalModulesTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void SkipsFilesOfUnselectedOptionalModules()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var manifest = Manifest(
            Entry("Core/AEAssist4.dll", "core"),
            Entry("Timelines/_baseline/jobs/savage/war/m9s.job.json", "timelines"),
            Entry("TimelineSkills/cli/AEAssist4.Timeline.Validator.dll", "timeline-skills"));

        var plan = UpdatePlanner.Create(
            manifest,
            layout,
            new UpdateState(),
            enabledOptionalModules: ["timelines"]);

        Assert.Equal(2, plan.EffectiveFileCount);
        Assert.DoesNotContain(plan.EffectivePaths, path => path.StartsWith("TimelineSkills/", StringComparison.Ordinal));
        Assert.Contains("timeline-skills", plan.SkippedOptionalModules);
        Assert.DoesNotContain("timelines", plan.SkippedOptionalModules);
    }

    [Fact]
    public void FallsBackToManifestDefaultsWhenSelectionIsUnknown()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var manifest = Manifest(
            Entry("Core/AEAssist4.dll", "core"),
            Entry("Timelines/_baseline/jobs/savage/war/m9s.job.json", "timelines"),
            Entry("TimelineSkills/cli/AEAssist4.Timeline.Validator.dll", "timeline-skills"));

        var plan = UpdatePlanner.Create(manifest, layout, new UpdateState());

        // 默认勾选 timelines，所以只跳过 timeline-skills。
        Assert.Equal(2, plan.EffectiveFileCount);
        Assert.Equal(["timeline-skills"], plan.SkippedOptionalModules);
    }

    [Fact]
    public void DeletesManagedFilesOfOptionalModuleThatIsNoLongerSelected()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var skillsPath = "TimelineSkills/cli/AEAssist4.Timeline.Validator.dll";
        var skillsTarget = UpdatePlanner.MapTarget(layout, skillsPath);
        Directory.CreateDirectory(Path.GetDirectoryName(skillsTarget)!);
        File.WriteAllText(skillsTarget, "old");

        var state = new UpdateState { ManagedFiles = ["Core/AEAssist4.dll", skillsPath] };
        var manifest = Manifest(
            Entry("Core/AEAssist4.dll", "core"),
            Entry("Timelines/_baseline/jobs/savage/war/m9s.job.json", "timelines"),
            Entry(skillsPath, "timeline-skills"));

        var plan = UpdatePlanner.Create(manifest, layout, state, enabledOptionalModules: []);

        Assert.Contains(skillsPath, plan.StaleManagedFiles);
        Assert.DoesNotContain(skillsPath, plan.EffectivePaths);
    }

    private static UpdateManifest Manifest(params UpdateFileEntry[] files) => new()
    {
        SchemaVersion = UpdateManifestParser.CurrentSchemaVersion,
        ReleaseVersion = "2026.12.12.1425",
        OptionalModules =
        [
            new UpdateOptionalModuleEntry
            {
                Id = "timelines",
                DisplayKey = "updater.optional.timelines",
                DefaultSelected = true,
                FileCount = 1,
                SizeBytes = 10,
            },
            new UpdateOptionalModuleEntry
            {
                Id = "timeline-skills",
                DisplayKey = "updater.optional.timelineSkills",
                DefaultSelected = false,
                FileCount = 1,
                SizeBytes = 20,
            },
        ],
        Files = [.. files],
    };

    private static UpdateFileEntry Entry(string path, string module) => new()
    {
        Path = path,
        Module = module,
        Size = 10,
        Sha256 = Sha,
    };
}
