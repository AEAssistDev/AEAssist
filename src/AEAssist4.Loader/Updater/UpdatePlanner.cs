using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AEAssist4.Loader.Updater;

// 一次更新的执行计划：哪些文件要下载、哪些已一致、哪些上次受管但现在该删。
internal sealed class UpdatePlan
{
    public required UpdateManifest Manifest { get; init; }

    public required RuntimeLayoutSnapshot Layout { get; init; }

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

internal static class UpdatePlanner
{
    public const string ExternalAcrMarkerFileName = ".acr-source.json";

    public static UpdatePlan Create(
        UpdateManifest manifest,
        RuntimeLayoutSnapshot layout,
        UpdateState state,
        IReadOnlyCollection<string>? enabledOptionalModules = null)
    {
        var plan = new UpdatePlan { Manifest = manifest, Layout = layout };
        var effective = new List<UpdateFileEntry>(manifest.Files.Count);
        var skippedPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var optionalModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (manifest.OptionalModules is { Count: > 0 } optionalEntries)
        {
            foreach (var entry in optionalEntries)
                optionalModules.Add(entry.Id);
        }

        // 未显式给出选择时按清单默认值；老清单没有 optionalModules，于是全部走必需路径。
        var enabled = enabledOptionalModules is null
            ? new HashSet<string>(
                (manifest.OptionalModules ?? []).Where(static entry => entry.DefaultSelected).Select(static entry => entry.Id),
                StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(enabledOptionalModules, StringComparer.OrdinalIgnoreCase);

        foreach (var file in manifest.Files)
        {
            var module = file.Module ?? UpdatePathRules.GetModuleForPath(file.Path);
            if (module is not null && optionalModules.Contains(module) && !enabled.Contains(module))
            {
                if (!plan.SkippedOptionalModules.Contains(module, StringComparer.OrdinalIgnoreCase))
                    plan.SkippedOptionalModules.Add(module);
                continue;
            }
            if (string.Equals(module, "acr", StringComparison.Ordinal))
            {
                var package = GetAcrPackage(file.Path);
                if (package is null)
                    continue;

                if (skippedPackages.Contains(package))
                    continue;

                // 外部 ACR 仓库安装的包带 `.acr-source.json`；Loader 不碰它们，避免和 Core 的
                // `AcrRepositoryService` 争抢同一目录的版本状态。
                if (IsExternalAcrPackage(layout.AcrRootDirectory, package))
                {
                    skippedPackages.Add(package);
                    plan.SkippedExternalAcrPackages.Add(package);
                    continue;
                }
            }

            effective.Add(file);
        }

        plan.EffectiveFileCount = effective.Count;
        plan.EffectiveFiles.AddRange(effective);
        plan.EffectivePaths.AddRange(effective.Select(static file => file.Path));
        var effectivePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in effective)
        {
            effectivePaths.Add(file.Path);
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

        // 只删除“上次由 Loader 管理、这次清单不再包含”的文件；首次运行没有状态，不删任何东西。
        foreach (var stale in state.ManagedFiles)
        {
            if (string.IsNullOrWhiteSpace(stale) || effectivePaths.Contains(stale))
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

        return plan;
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
