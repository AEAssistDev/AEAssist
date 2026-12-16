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

    [Fact]
    public void CreateCorePlanExcludesOptionalModulesAndPreservesTheirManagedFiles()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var timelinePath = "Timelines/_baseline/jobs/savage/war/m9s.job.json";
        var timelineTarget = UpdatePlanner.MapTarget(layout, timelinePath);
        Directory.CreateDirectory(Path.GetDirectoryName(timelineTarget)!);
        File.WriteAllText(timelineTarget, "timeline");

        var oldCorePath = "Core/Old.dll";
        var oldCoreTarget = UpdatePlanner.MapTarget(layout, oldCorePath);
        Directory.CreateDirectory(Path.GetDirectoryName(oldCoreTarget)!);
        File.WriteAllText(oldCoreTarget, "old-core");

        var state = new UpdateState { ManagedFiles = [oldCorePath, timelinePath] };
        var manifest = Manifest(
            Entry("Core/AEAssist4.dll", "core"),
            Entry(timelinePath, "timelines"),
            Entry("TimelineSkills/cli/AEAssist4.Timeline.Validator.dll", "timeline-skills"));

        var plan = UpdatePlanner.CreateCorePlan(manifest, layout, state);

        Assert.Equal(UpdatePlanScope.CoreOnly, plan.Scope);
        Assert.Single(plan.EffectiveFiles);
        Assert.Equal("Core/AEAssist4.dll", plan.EffectiveFiles[0].Path);
        Assert.Contains(oldCorePath, plan.StaleManagedFiles);
        Assert.DoesNotContain(timelinePath, plan.StaleManagedFiles);
    }

    [Fact]
    public void CreateOptionalModulePlanTargetsOnlyRequestedModule()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var oldSkill = "TimelineSkills/cli/Old.dll";
        var oldSkillTarget = UpdatePlanner.MapTarget(layout, oldSkill);
        Directory.CreateDirectory(Path.GetDirectoryName(oldSkillTarget)!);
        File.WriteAllText(oldSkillTarget, "old");

        var state = new UpdateState { ManagedFiles = ["Core/AEAssist4.dll", oldSkill] };
        var manifest = Manifest(
            Entry("Core/AEAssist4.dll", "core"),
            Entry("Timelines/_baseline/jobs/savage/war/m9s.job.json", "timelines"),
            Entry("TimelineSkills/cli/AEAssist4.Timeline.Validator.dll", "timeline-skills"));

        var plan = UpdatePlanner.CreateOptionalModulePlan(manifest, layout, state, "timeline-skills");

        Assert.Equal(UpdatePlanScope.OptionalModule, plan.Scope);
        Assert.Equal("timeline-skills", plan.TargetModuleId);
        Assert.Equal(["TimelineSkills/cli/AEAssist4.Timeline.Validator.dll"], plan.EffectivePaths);
        Assert.Equal([oldSkill], plan.StaleManagedFiles);
    }

    [Fact]
    public void CreateOptionalModuleUninstallPlanCollectsManagedAndManifestModuleFiles()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var timelinePath = "Timelines/_baseline/jobs/savage/war/m9s.job.json";
        var target = UpdatePlanner.MapTarget(layout, timelinePath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "timeline");

        var manifest = Manifest(
            Entry("Core/AEAssist4.dll", "core"),
            Entry(timelinePath, "timelines"));

        var plan = UpdatePlanner.CreateOptionalModuleUninstallPlan(manifest, layout, new UpdateState(), "timelines");

        Assert.Equal(UpdatePlanScope.OptionalModuleUninstall, plan.Scope);
        Assert.Empty(plan.ToDownload);
        Assert.Equal([timelinePath], plan.StaleManagedFiles);
    }

    [Fact]
    public void InspectReportsIndependentCoreAndOptionalModuleStates()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var coreBytes = "core-v2"u8.ToArray();
        var timelineBytes = "tl-v1"u8.ToArray();
        var timelineNewBytes = "tl-v2"u8.ToArray();

        var corePath = UpdatePlanner.MapTarget(layout, "Core/AEAssist4.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(corePath)!);
        File.WriteAllBytes(corePath, coreBytes);

        var tlPath = UpdatePlanner.MapTarget(layout, "Timelines/_baseline/jobs/savage/war/m9s.job.json");
        Directory.CreateDirectory(Path.GetDirectoryName(tlPath)!);
        File.WriteAllBytes(tlPath, timelineBytes);

        var coreSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(coreBytes));
        var tlNewSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(timelineNewBytes));

        var manifest = new UpdateManifest
        {
            SchemaVersion = UpdateManifestParser.CurrentSchemaVersion,
            ReleaseVersion = "1.0.2",
            OptionalModules =
            [
                new UpdateOptionalModuleEntry
                {
                    Id = "timelines",
                    DisplayKey = "updater.optional.timelines",
                    DefaultSelected = true,
                    FileCount = 1,
                    SizeBytes = timelineNewBytes.Length,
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
            Files =
            [
                new UpdateFileEntry { Path = "Core/AEAssist4.dll", Module = "core", Size = coreBytes.Length, Sha256 = coreSha },
                new UpdateFileEntry { Path = "Timelines/_baseline/jobs/savage/war/m9s.job.json", Module = "timelines", Size = timelineNewBytes.Length, Sha256 = tlNewSha },
                Entry("TimelineSkills/cli/AEAssist4.Timeline.Validator.dll", "timeline-skills"),
            ],
        };

        var state = new UpdateState
        {
            ReleaseVersion = "1.0.2",
            ModuleVersions = { ["timelines"] = "1.0.1" },
        };

        var inspection = UpdatePlanner.Inspect(manifest, layout, state, installedCoreVersion: "1.0.2", coreAppliedInSession: true);

        Assert.Equal(CoreModuleState.PendingLaunch, inspection.Core.State);
        Assert.Equal(2, inspection.OptionalModules.Count);
        Assert.Equal(OptionalModuleState.UpdateAvailable, inspection.OptionalModules[0].State);
        Assert.Equal("1.0.1", inspection.OptionalModules[0].InstalledVersion);
        Assert.Equal(OptionalModuleState.NotInstalled, inspection.OptionalModules[1].State);
    }

    [Fact]
    public void CreateCorePlanPreservesInstalledOptionalModulesEvenWhenOldManifestOmitsOptionalModules()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var timelinePath = "Timelines/_baseline/jobs/savage/war/m9s.job.json";
        var timelineTarget = UpdatePlanner.MapTarget(layout, timelinePath);
        Directory.CreateDirectory(Path.GetDirectoryName(timelineTarget)!);
        File.WriteAllText(timelineTarget, "new-timeline");

        var state = new UpdateState
        {
            ManagedFiles = ["Core/Old.dll", timelinePath],
            ModuleVersions = { ["timelines"] = "1.0.6" },
        };
        var oldManifest = new UpdateManifest
        {
            SchemaVersion = UpdateManifestParser.CurrentSchemaVersion,
            ReleaseVersion = "1.0.0",
            OptionalModules = null,
            Files =
            [
                Entry("Core/AEAssist4.dll", "core"),
                Entry("Timelines/_baseline/jobs/savage/war/old.job.json", "timelines"),
            ],
        };

        var plan = UpdatePlanner.CreateCorePlan(oldManifest, layout, state);

        Assert.Equal(["Core/AEAssist4.dll"], plan.EffectivePaths);
        Assert.DoesNotContain(timelinePath, plan.StaleManagedFiles);
        Assert.DoesNotContain(plan.ToDownload, f => f.Path.StartsWith("Timelines/", StringComparison.Ordinal));
    }

    [Fact]
    public void InspectUsesIndependentModuleChannelAndCorePlanPreservesIndependentFiles()
    {
        using var temp = new TemporaryDirectory();
        var layout = RuntimeLayout.ResolveForRoot(Path.Combine(temp.Path, "runtime"));
        var coreBytes = "core-v6"u8.ToArray();
        var tlOldBytes = "tl-v6"u8.ToArray();
        var tlNewBytes = "tl-v7"u8.ToArray();

        var coreTarget = UpdatePlanner.MapTarget(layout, "Core/AEAssist4.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(coreTarget)!);
        File.WriteAllBytes(coreTarget, coreBytes);

        var tlTarget = UpdatePlanner.MapTarget(layout, "Timelines/_baseline/jobs/savage/war/m9s.job.json");
        Directory.CreateDirectory(Path.GetDirectoryName(tlTarget)!);
        File.WriteAllBytes(tlTarget, tlOldBytes);

        var coreSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(coreBytes));
        var tlNewSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(tlNewBytes));

        var coreManifest = new UpdateManifest
        {
            SchemaVersion = UpdateManifestParser.CurrentSchemaVersion,
            ReleaseVersion = "1.0.6",
            OptionalModules = [],
            Files =
            [
                new UpdateFileEntry { Path = "Core/AEAssist4.dll", Module = "core", Size = coreBytes.Length, Sha256 = coreSha },
            ],
        };

        var independentManifest = new UpdateManifest
        {
            SchemaVersion = UpdateManifestParser.CurrentSchemaVersion,
            ReleaseVersion = "1.0.7",
            Files =
            [
                new UpdateFileEntry
                {
                    Path = "Timelines/_baseline/jobs/savage/war/m9s.job.json",
                    Module = "timelines",
                    Size = tlNewBytes.Length,
                    Sha256 = tlNewSha,
                },
            ],
        };

        var moduleInfo = new UpdateCatalogModuleInfo
        {
            Id = "timelines",
            Version = "1.0.7",
            ReleaseId = "tl107",
            DisplayKey = "updater.optional.timelines",
            DefaultSelected = true,
            FileCount = 1,
            SizeBytes = tlNewBytes.Length,
        };

        var state = new UpdateState
        {
            ReleaseVersion = "1.0.6",
            ManagedFiles = ["Core/AEAssist4.dll", "Timelines/_baseline/jobs/savage/war/m9s.job.json"],
            ModuleVersions = { ["timelines"] = "1.0.6" },
        };

        var corePlan = UpdatePlanner.CreateCorePlan(coreManifest, layout, state, ["timelines"]);
        Assert.DoesNotContain("Timelines/_baseline/jobs/savage/war/m9s.job.json", corePlan.StaleManagedFiles);

        var inspection = UpdatePlanner.Inspect(
            coreManifest,
            layout,
            state,
            installedCoreVersion: "1.0.6",
            coreAppliedInSession: false,
            independentModules: [new UpdateIndependentModuleSource(moduleInfo, independentManifest)]);

        Assert.Equal(CoreModuleState.UpToDate, inspection.Core.State);
        var timelinesStatus = Assert.Single(inspection.OptionalModules);
        Assert.Equal("timelines", timelinesStatus.Id);
        Assert.Equal(OptionalModuleState.UpdateAvailable, timelinesStatus.State);
        Assert.Equal("1.0.6", timelinesStatus.InstalledVersion);
        Assert.Equal("1.0.7", timelinesStatus.TargetVersion);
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
