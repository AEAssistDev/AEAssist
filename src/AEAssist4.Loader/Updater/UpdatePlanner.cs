using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AEAssist4.Loader.Updater;

// 更新计划的作用域：全量（兼容旧测试/旧逻辑）、仅核心（Core+Resources+ACR）、单个可选包安装/更新、单个可选包卸载。
internal enum UpdatePlanScope
{
    All,
    CoreOnly,
    OptionalModule,
    OptionalModuleUninstall,
}

// 一次更新的执行计划：哪些文件要下载、哪些已一致、哪些上次受管但现在该删。
internal sealed class UpdatePlan
{
    public required UpdateManifest Manifest { get; init; }

    public required RuntimeLayoutSnapshot Layout { get; init; }

    public UpdatePlanScope Scope { get; init; } = UpdatePlanScope.All;

    public string? TargetModuleId { get; init; }

    public string? ManifestETag { get; set; }

    public List<UpdateFileEntry> EffectiveFiles { get; } = [];

    public List<string> EffectivePaths { get; } = [];

    public List<UpdateFileEntry> ToDownload { get; } = [];

    public List<string> Unchanged { get; } = [];

    public List<string> StaleManagedFiles { get; } = [];

    public List<string> SkippedExternalAcrPackages { get; } = [];

    // 因未勾选可选包而跳过的文件所属包（日志用）。
    public List<string> SkippedOptionalModules { get; } = [];

    public Dictionary<string, LocalFileStamp> LocalFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    public long DownloadBytes { get; set; }

    public int EffectiveFileCount { get; set; }

    public bool IsEmpty => ToDownload.Count == 0 && StaleManagedFiles.Count == 0;
}

// 本地内容巡检结果：包含 Core 与各可选内容包的独立状态与待下载差异。
internal sealed record UpdateInspectionResult(
    UpdateCoreStatus Core,
    IReadOnlyList<UpdateOptionalModuleStatus> OptionalModules);

// 独立发布通道的可选内容包（目录元数据 + 对应模块清单）。
internal sealed record UpdateIndependentModuleSource(
    UpdateCatalogModuleInfo Info,
    UpdateManifest Manifest);

// 更新计划与本地状态巡检器：按作用域生成互不干扰的文件变更集合。
internal static class UpdatePlanner
{
    public const string ExternalAcrMarkerFileName = ".acr-source.json";

    // 全量更新计划（保留兼容旧调用点与现有单元测试）：同时涵盖必需模块与已勾选的可选模块。
    public static UpdatePlan Create(
        UpdateManifest manifest,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        IReadOnlyCollection<string>? enabledOptionalModules = null)
    {
        var plan = new UpdatePlan
        {
            Manifest = manifest,
            Layout = layout,
            Scope = UpdatePlanScope.All,
        };

        var effective = new List<UpdateFileEntry>(manifest.Files.Count);
        var skippedPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var optionalModules = UpdatePathRules.CollectOptionalModuleIds(manifest, state);

        // 未显式给出选择时按清单默认值；老清单没有 optionalModules，于是全部走必需路径。
        var enabled = enabledOptionalModules is null
            ? new HashSet<string>(
                (manifest.OptionalModules ?? []).Where(static entry => entry.DefaultSelected).Select(static entry => entry.Id),
                StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(enabledOptionalModules, StringComparer.OrdinalIgnoreCase);

        foreach (var file in manifest.Files)
        {
            var module = ResolveModule(file);
            if (module is not null && optionalModules.Contains(module) && !enabled.Contains(module))
            {
                if (!plan.SkippedOptionalModules.Contains(module, StringComparer.OrdinalIgnoreCase))
                    plan.SkippedOptionalModules.Add(module);
                continue;
            }

            if (!IncludeIfAcrAllowed(file, module, layout, skippedPackages, plan))
                continue;

            effective.Add(file);
        }

        PopulateFileDiffs(plan, effective, layout, state);
        PopulateStaleFiles(plan, effective, layout, state, path => UpdatePathRules.GetModuleForPath(path) is not null);
        return plan;
    }

    // 仅更新 Core 必需内容（Core / Resources / 非外部 ACR），完全保留所有可选内容包文件与状态。
    public static UpdatePlan CreateCorePlan(
        UpdateManifest manifest,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        IEnumerable<string>? extraOptionalModuleIds = null)
    {
        var plan = new UpdatePlan
        {
            Manifest = manifest,
            Layout = layout,
            Scope = UpdatePlanScope.CoreOnly,
        };

        var effective = new List<UpdateFileEntry>(manifest.Files.Count);
        var skippedPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var optionalModules = UpdatePathRules.CollectOptionalModuleIds(manifest, state, extraOptionalModuleIds);

        foreach (var file in manifest.Files)
        {
            var module = ResolveModule(file);
            if (module is not null && optionalModules.Contains(module))
            {
                if (!plan.SkippedOptionalModules.Contains(module, StringComparer.OrdinalIgnoreCase))
                    plan.SkippedOptionalModules.Add(module);
                continue;
            }

            if (!IncludeIfAcrAllowed(file, module, layout, skippedPackages, plan))
                continue;

            effective.Add(file);
        }

        PopulateFileDiffs(plan, effective, layout, state);
        PopulateStaleFiles(
            plan,
            effective,
            layout,
            state,
            path =>
            {
                var module = UpdatePathRules.GetModuleForPath(path);
                return module is not null && !optionalModules.Contains(module);
            });

        return plan;
    }

    // 仅安装或更新指定可选内容包（不触碰 Core、ACR 与其他可选包）。
    public static UpdatePlan CreateOptionalModulePlan(
        UpdateManifest manifest,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        string moduleId)
    {
        var plan = new UpdatePlan
        {
            Manifest = manifest,
            Layout = layout,
            Scope = UpdatePlanScope.OptionalModule,
            TargetModuleId = moduleId,
        };

        var effective = new List<UpdateFileEntry>();
        foreach (var file in manifest.Files)
        {
            var module = ResolveModule(file);
            if (string.Equals(module, moduleId, StringComparison.OrdinalIgnoreCase))
                effective.Add(file);
        }

        PopulateFileDiffs(plan, effective, layout, state);
        PopulateStaleFiles(
            plan,
            effective,
            layout,
            state,
            path => string.Equals(UpdatePathRules.GetModuleForPath(path), moduleId, StringComparison.OrdinalIgnoreCase));

        return plan;
    }

    // 仅卸载指定可选内容包：不下载任何文件，只清理该包受管且磁盘上真实存在的文件。
    public static UpdatePlan CreateOptionalModuleUninstallPlan(
        UpdateManifest manifest,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        string moduleId)
    {
        var plan = new UpdatePlan
        {
            Manifest = manifest,
            Layout = layout,
            Scope = UpdatePlanScope.OptionalModuleUninstall,
            TargetModuleId = moduleId,
        };

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var managed in state.ManagedFiles)
        {
            if (string.IsNullOrWhiteSpace(managed))
                continue;

            if (string.Equals(UpdatePathRules.GetModuleForPath(managed), moduleId, StringComparison.OrdinalIgnoreCase))
                candidates.Add(managed);
        }

        foreach (var file in manifest.Files)
        {
            var module = ResolveModule(file);
            if (string.Equals(module, moduleId, StringComparison.OrdinalIgnoreCase))
                candidates.Add(file.Path);
        }

        foreach (var path in candidates.OrderBy(static item => item, StringComparer.Ordinal))
        {
            string target;
            try
            {
                target = MapTarget(layout, path);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (File.Exists(target))
                plan.StaleManagedFiles.Add(path);
        }

        return plan;
    }

    // 对照所选版本清单巡检 Core 与每个可选内容包的本地状态与差异体积；优先使用独立可选包通道。
    public static UpdateInspectionResult Inspect(
        UpdateManifest manifest,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        string? installedCoreVersion,
        bool coreAppliedInSession,
        IReadOnlyList<UpdateIndependentModuleSource>? independentModules = null)
    {
        var extraIds = independentModules?.Select(static item => item.Info.Id);
        var corePlan = CreateCorePlan(manifest, layout, state, extraIds);
        var hasCore = RuntimeLayout.HasInstalledCore(layout.RuntimeRoot);
        var targetVersion = manifest.ReleaseVersion ?? string.Empty;

        long coreTotalBytes = 0;
        foreach (var file in corePlan.EffectiveFiles)
            coreTotalBytes += file.Size;

        var coreState = ResolveCoreState(
            hasCore,
            installedCoreVersion,
            targetVersion,
            corePlan,
            coreAppliedInSession);

        var coreStatus = new UpdateCoreStatus(
            coreState,
            installedCoreVersion,
            targetVersion,
            corePlan.EffectiveFileCount,
            coreTotalBytes,
            corePlan.ToDownload.Count,
            corePlan.DownloadBytes,
            corePlan.StaleManagedFiles.Count);

        var optionalStatuses = new List<UpdateOptionalModuleStatus>();
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (independentModules is not null)
        {
            foreach (var source in independentModules)
            {
                if (!covered.Add(source.Info.Id))
                    continue;

                optionalStatuses.Add(InspectOptionalModule(
                    source.Manifest,
                    layout,
                    state,
                    installedCoreVersion,
                    source.Info.Id,
                    source.Info.DisplayKey,
                    source.Info.DefaultSelected,
                    source.Info.Version,
                    source.Info.FileCount,
                    source.Info.SizeBytes));
            }
        }

        foreach (var entry in manifest.OptionalModules ?? [])
        {
            if (!covered.Add(entry.Id))
                continue;

            optionalStatuses.Add(InspectOptionalModule(
                manifest,
                layout,
                state,
                installedCoreVersion,
                entry.Id,
                entry.DisplayKey,
                entry.DefaultSelected,
                targetVersion,
                entry.FileCount,
                entry.SizeBytes));
        }

        return new UpdateInspectionResult(coreStatus, optionalStatuses);
    }

    private static UpdateOptionalModuleStatus InspectOptionalModule(
        UpdateManifest moduleManifest,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        string? installedCoreVersion,
        string moduleId,
        string displayKey,
        bool defaultSelected,
        string targetVersion,
        int fileCount,
        long sizeBytes)
    {
        var modulePlan = CreateOptionalModulePlan(moduleManifest, layout, state, moduleId);
        var anyLocal = HasAnyLocalModuleFile(modulePlan, layout, state, moduleId);

        string? moduleInstalledVersion = null;
        if (anyLocal)
        {
            if (state.ModuleVersions.TryGetValue(moduleId, out var recorded) && !string.IsNullOrWhiteSpace(recorded))
            {
                moduleInstalledVersion = recorded;
            }
            else if (modulePlan.IsEmpty && !string.IsNullOrWhiteSpace(targetVersion))
            {
                moduleInstalledVersion = targetVersion;
            }
            else if (!string.IsNullOrWhiteSpace(installedCoreVersion))
            {
                moduleInstalledVersion = installedCoreVersion;
            }
            else if (!string.IsNullOrWhiteSpace(state.ReleaseVersion))
            {
                moduleInstalledVersion = state.ReleaseVersion;
            }
        }

        OptionalModuleState moduleState;
        if (!anyLocal)
        {
            moduleState = OptionalModuleState.NotInstalled;
        }
        else if (modulePlan.IsEmpty)
        {
            moduleState = OptionalModuleState.UpToDate;
        }
        else if (!string.IsNullOrWhiteSpace(moduleInstalledVersion)
            && string.Equals(moduleInstalledVersion, targetVersion, StringComparison.Ordinal))
        {
            moduleState = OptionalModuleState.NeedsRepair;
        }
        else
        {
            moduleState = OptionalModuleState.UpdateAvailable;
        }

        return new UpdateOptionalModuleStatus(
            moduleId,
            displayKey,
            defaultSelected,
            moduleState,
            moduleInstalledVersion,
            targetVersion,
            fileCount,
            sizeBytes,
            modulePlan.ToDownload.Count,
            modulePlan.DownloadBytes,
            modulePlan.StaleManagedFiles.Count);
    }

    public static string MapTarget(RuntimeLayoutSnapshot layout, string path)
    {
        if (!UpdatePathRules.TryNormalize(path, out var normalized, out var error))
            throw new ArgumentException($"Invalid update path '{path}': {error}", nameof(path));

        string baseDirectory;
        string relative;

        if (normalized.StartsWith("Core/", StringComparison.Ordinal))
        {
            baseDirectory = layout.CoreDirectory;
            relative = normalized["Core/".Length..];
        }
        else if (normalized.StartsWith("Resources/", StringComparison.Ordinal))
        {
            baseDirectory = layout.ResourcesDirectory;
            relative = normalized["Resources/".Length..];
        }
        else if (normalized.StartsWith("TimelineSkills/", StringComparison.Ordinal))
        {
            baseDirectory = layout.TimelineSkillsDirectory;
            relative = normalized["TimelineSkills/".Length..];
        }
        else if (normalized.StartsWith("ACR/", StringComparison.Ordinal))
        {
            baseDirectory = layout.AcrRootDirectory;
            relative = normalized["ACR/".Length..];
        }
        else if (normalized.StartsWith("Timelines/", StringComparison.Ordinal))
        {
            baseDirectory = layout.TimelinesDirectory;
            relative = normalized["Timelines/".Length..];
        }
        else if (normalized.StartsWith("Duties/", StringComparison.Ordinal))
        {
            baseDirectory = layout.DutiesDirectory;
            relative = normalized["Duties/".Length..];
        }
        else
        {
            throw new ArgumentException($"Path '{path}' is outside the managed roots.", nameof(path));
        }

        var combined = Path.GetFullPath(Path.Combine(baseDirectory, relative.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(baseDirectory);
        if (!combined.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Path '{path}' escapes its managed root.", nameof(path));

        return combined;
    }

    public static string? GetAcrPackage(string path)
    {
        if (!path.StartsWith("ACR/", StringComparison.Ordinal))
            return null;

        var remainder = path["ACR/".Length..];
        var slash = remainder.IndexOf('/');
        if (slash <= 0)
            return null;

        return remainder[..slash];
    }

    public static bool IsExternalAcrPackage(string acrRootDirectory, string package)
    {
        try
        {
            return File.Exists(Path.Combine(acrRootDirectory, package, ExternalAcrMarkerFileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static CoreModuleState ResolveCoreState(
        bool hasCore,
        string? installedVersion,
        string targetVersion,
        UpdatePlan corePlan,
        bool coreAppliedInSession)
    {
        if (!hasCore)
            return CoreModuleState.NotInstalled;

        if (corePlan.IsEmpty)
        {
            return coreAppliedInSession
                ? CoreModuleState.PendingLaunch
                : CoreModuleState.UpToDate;
        }

        if (!string.IsNullOrWhiteSpace(installedVersion)
            && string.Equals(installedVersion, targetVersion, StringComparison.Ordinal))
        {
            return CoreModuleState.NeedsRepair;
        }

        if (!string.IsNullOrWhiteSpace(installedVersion)
            && UpdateVersionNumber.TryParse(installedVersion, out var installedNumber)
            && UpdateVersionNumber.TryParse(targetVersion, out var targetNumber)
            && targetNumber.CompareTo(installedNumber) < 0)
        {
            return CoreModuleState.RollbackAvailable;
        }

        return CoreModuleState.UpdateAvailable;
    }

    private static bool HasAnyLocalModuleFile(
        UpdatePlan modulePlan,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        string moduleId)
    {
        foreach (var file in modulePlan.EffectiveFiles)
        {
            try
            {
                if (File.Exists(MapTarget(layout, file.Path)))
                    return true;
            }
            catch (ArgumentException)
            {
                // 忽略非法路径。
            }
        }

        foreach (var managed in state.ManagedFiles)
        {
            if (!string.Equals(UpdatePathRules.GetModuleForPath(managed), moduleId, StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                if (File.Exists(MapTarget(layout, managed)))
                    return true;
            }
            catch (ArgumentException)
            {
                // 忽略非法路径。
            }
        }

        return false;
    }

    private static string? ResolveModule(UpdateFileEntry file) =>
        file.Module ?? UpdatePathRules.GetModuleForPath(file.Path);

    private static bool IncludeIfAcrAllowed(
        UpdateFileEntry file,
        string? module,
        RuntimeLayoutSnapshot layout,
        HashSet<string> skippedPackages,
        UpdatePlan plan)
    {
        if (!string.Equals(module, "acr", StringComparison.Ordinal))
            return true;

        var package = GetAcrPackage(file.Path);
        if (package is null)
            return false;

        if (skippedPackages.Contains(package))
            return false;

        // 外部 ACR 仓库安装的包带 `.acr-source.json`；Loader 不碰它们，避免和 Core 的
        // `AcrRepositoryService` 争抢同一目录的版本状态。
        if (IsExternalAcrPackage(layout.AcrRootDirectory, package))
        {
            skippedPackages.Add(package);
            plan.SkippedExternalAcrPackages.Add(package);
            return false;
        }

        return true;
    }

    private static void PopulateFileDiffs(
        UpdatePlan plan,
        List<UpdateFileEntry> effective,
        RuntimeLayoutSnapshot layout,
        UpdateState state)
    {
        plan.EffectiveFileCount = effective.Count;
        plan.EffectiveFiles.AddRange(effective);
        plan.EffectivePaths.AddRange(effective.Select(static file => file.Path));

        foreach (var file in effective)
        {
            var target = MapTarget(layout, file.Path);
            var stamp = DescribeLocalFile(file, target, state, out var unchanged);

            if (unchanged)
            {
                plan.Unchanged.Add(file.Path);
                if (stamp is not null)
                    plan.LocalFiles[file.Path] = stamp;
                continue;
            }

            plan.ToDownload.Add(file);
            plan.DownloadBytes += file.Size;
        }
    }

    private static void PopulateStaleFiles(
        UpdatePlan plan,
        List<UpdateFileEntry> effective,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        Func<string, bool> scopeFilter)
    {
        var effectivePaths = new HashSet<string>(plan.EffectivePaths, StringComparer.OrdinalIgnoreCase);

        // 只删除「上次由 Loader 管理、属于当前作用域且本次清单不再包含」的文件；首次运行没有状态，不删任何东西。
        foreach (var stale in state.ManagedFiles)
        {
            if (string.IsNullOrWhiteSpace(stale) || effectivePaths.Contains(stale))
                continue;

            if (!scopeFilter(stale))
                continue;

            var module = UpdatePathRules.GetModuleForPath(stale);
            if (module is null)
                continue;

            if (string.Equals(module, "acr", StringComparison.Ordinal))
            {
                var package = GetAcrPackage(stale);
                if (package is null || !HasAnyFileForPackage(effective, package))
                    continue;

                if (IsExternalAcrPackage(layout.AcrRootDirectory, package))
                    continue;
            }

            string target;
            try
            {
                target = MapTarget(layout, stale);
            }
            catch (ArgumentException)
            {
                continue;
            }

            if (File.Exists(target))
                plan.StaleManagedFiles.Add(stale);
        }
    }

    private static bool HasAnyFileForPackage(List<UpdateFileEntry> files, string package)
    {
        var prefix = "ACR/" + package + "/";
        foreach (var file in files)
        {
            if (file.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static LocalFileStamp? DescribeLocalFile(
        UpdateFileEntry file,
        string target,
        UpdateState state,
        out bool unchanged)
    {
        unchanged = false;

        if (!FileHashing.TryReadStamp(target, out var stamp))
            return null;

        if (stamp.Size != file.Size)
            return stamp;

        if (state.LocalFiles.TryGetValue(file.Path, out var cached)
            && cached.Size == stamp.Size
            && cached.MtimeUtcTicks == stamp.MtimeUtcTicks
            && string.Equals(cached.Sha256, file.Sha256, StringComparison.Ordinal))
        {
            stamp.Sha256 = file.Sha256;
            unchanged = true;
            return stamp;
        }

        if (!FileHashing.TryComputeSha256(target, out var size, out var sha256))
            return stamp;

        stamp.Size = size;
        stamp.Sha256 = sha256;
        unchanged = size == file.Size && string.Equals(sha256, file.Sha256, StringComparison.Ordinal);
        return stamp;
    }
}
