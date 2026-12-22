using System;
using System.IO;
using System.Security;

namespace AEAssist4.Loader.Updater;

// Loader 侧的运行目录解析：必须与 Core 的 `AEAssist4.Framework.RuntimePathLayout` 逐条一致。
// Loader 对 Core 零编译依赖，不能直接引用那个类型；两边规则由宿主测试
// `Loader/RuntimeLayoutParityTests` 逐项对照锁定，改动任一侧都要同步。
public sealed record RuntimeLayoutSnapshot(
    string RuntimeRoot,
    string CoreDirectory,
    string ResourcesDirectory,
    string AcrRootDirectory,
    string TimelineSkillsDirectory,
    string TimelinesDirectory,
    string DutiesDirectory)
{
    public RuntimeLayoutSnapshot(
        string RuntimeRoot,
        string CoreDirectory,
        string ResourcesDirectory,
        string AcrRootDirectory,
        string TimelineSkillsDirectory,
        string TimelinesDirectory)
        : this(
            RuntimeRoot,
            CoreDirectory,
            ResourcesDirectory,
            AcrRootDirectory,
            TimelineSkillsDirectory,
            TimelinesDirectory,
            RuntimeLayout.ResolveDutiesDirectory(RuntimeRoot))
    {
    }
}

public static class RuntimeLayout
{
    public static RuntimeLayoutSnapshot Resolve(
        string? loaderDirectory,
        string? pluginConfigDirectory,
        string? explicitRuntimeRoot = null)
    {
        var loaderDir = Normalize(string.IsNullOrWhiteSpace(loaderDirectory) ? AppContext.BaseDirectory : loaderDirectory);
        var configDir = string.IsNullOrWhiteSpace(pluginConfigDirectory) ? null : Normalize(pluginConfigDirectory);

        var runtimeRoot = Normalize(!string.IsNullOrWhiteSpace(explicitRuntimeRoot)
            ? explicitRuntimeRoot
            : ResolveRuntimeRoot(loaderDir, configDir));

        return ResolveForRoot(runtimeRoot, configDir);
    }

    public static RuntimeLayoutSnapshot ResolveForRoot(string runtimeRoot, string? pluginConfigDirectory = null)
    {
        var root = Normalize(runtimeRoot);
        var coreDirectory = ResolveCoreDirectory(root);
        var resourcesDirectory = ResolveResourcesDirectory(root, coreDirectory);
        var acrRootDirectory = ResolveAcrRootDirectory(root);
        var timelineSkillsDirectory = ResolveTimelineSkillsDirectory(root);
        var timelinesDirectory = ResolveTimelinesDirectory(root, pluginConfigDirectory);
        var dutiesDirectory = ResolveDutiesDirectory(root);

        return new RuntimeLayoutSnapshot(root, coreDirectory, resourcesDirectory, acrRootDirectory, timelineSkillsDirectory, timelinesDirectory, dutiesDirectory);
    }

    // Loader 目录可写时优先沿用同级已有 Core（或将其作为全新安装的就地更新根）；
    // 不可写时统一回退到 {pluginConfigDir}/Runtime，避免只读安装目录在更新应用阶段抛权限异常。
    private static string ResolveRuntimeRoot(string loaderDirectory, string? pluginConfigDirectory)
    {
        if (pluginConfigDirectory is null)
            return loaderDirectory;

        var managedRoot = Path.Combine(pluginConfigDirectory, "Runtime");
        if (!IsDirectoryWritable(loaderDirectory))
            return managedRoot;

        if (HasInstalledCore(loaderDirectory))
            return loaderDirectory;

        if (HasInstalledCore(managedRoot))
            return managedRoot;

        return loaderDirectory;
    }

    private static bool IsDirectoryWritable(string directoryPath)
    {
        try
        {
            if (File.Exists(directoryPath))
                return false;

            foreach (var candidate in new[]
                     {
                         Path.Combine(directoryPath, "Core", "AEAssist4.dll"),
                         Path.Combine(directoryPath, "AEAssist4", "AEAssist4.dll"),
                         Path.Combine(directoryPath, "AEAssist4.dll"),
                     })
            {
                if (File.Exists(candidate) && (File.GetAttributes(candidate) & FileAttributes.ReadOnly) != 0)
                    return false;
            }

            var probeDir = directoryPath;
            while (!string.IsNullOrEmpty(probeDir) && !Directory.Exists(probeDir))
            {
                if (File.Exists(probeDir))
                    return false;
                probeDir = Path.GetDirectoryName(probeDir);
            }

            if (string.IsNullOrEmpty(probeDir) || !CanCreateProbeFile(probeDir))
                return false;

            var coreDir = Path.Combine(directoryPath, "Core");
            if (Directory.Exists(coreDir) && !CanCreateProbeFile(coreDir))
                return false;

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    private static bool CanCreateProbeFile(string existingDirectory)
    {
        var probePath = Path.Combine(existingDirectory, $".aeassist-write-probe-{Guid.NewGuid():N}.tmp");
        using (new FileStream(
                   probePath,
                   FileMode.CreateNew,
                   FileAccess.Write,
                   FileShare.None,
                   bufferSize: 1,
                   FileOptions.DeleteOnClose))
        {
        }

        return true;
    }

    // 已安装 Core 的三个历史位置：规范 `Core/`、旧式 `AEAssist4/`、以及早期版本平铺到运行时根目录的形态。
    // 只要任一处存在就认为该根目录已装过 Core；返回规范位置之前先看是否存在，读取侧（CoreBridge）另有回退。
    public static bool HasInstalledCore(string runtimeRoot)
    {
        return File.Exists(Path.Combine(runtimeRoot, "Core", "AEAssist4.dll"))
            || File.Exists(Path.Combine(runtimeRoot, "AEAssist4", "AEAssist4.dll"))
            || File.Exists(Path.Combine(runtimeRoot, "AEAssist4.dll"));
    }

    // Core 目录的规范位置是 `{root}/Core`（与本地构建、发布包布局一致）。只有旧式 `{root}/AEAssist4`
    // 真实存在时才继续沿用；两者都不存在时返回规范位置而不是根目录，避免全新安装把 Core 文件平铺到 Loader 旁边。
    // 平铺形态由 `HasInstalledCore` 与读取侧回退识别，更新时由安装器迁移进 `Core/`。
    private static string ResolveCoreDirectory(string runtimeRoot)
    {
        var coreDir = Path.Combine(runtimeRoot, "Core");
        if (Directory.Exists(coreDir) || File.Exists(Path.Combine(coreDir, "AEAssist4.dll")))
            return coreDir;

        var legacyDir = Path.Combine(runtimeRoot, "AEAssist4");
        if (Directory.Exists(legacyDir) || File.Exists(Path.Combine(legacyDir, "AEAssist4.dll")))
            return legacyDir;

        return coreDir;
    }

    private static string ResolveResourcesDirectory(string runtimeRoot, string coreDirectory)
    {
        var direct = Path.Combine(runtimeRoot, "Resources");
        if (Directory.Exists(direct))
            return direct;

        var inCore = Path.Combine(coreDirectory, "Resources");
        if (Directory.Exists(inCore))
            return inCore;

        return direct;
    }

    private static string ResolveAcrRootDirectory(string runtimeRoot)
    {
        var direct = Path.Combine(runtimeRoot, "ACR");
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(runtimeRoot);
        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
            return Path.Combine(parent.FullName, "ACR");

        if (parent?.Parent is { } grandParent)
        {
            var legacy = Path.Combine(grandParent.FullName, "ACR");
            if (Directory.Exists(legacy))
                return legacy;
        }

        return direct;
    }

    // 与 Core 的 `RuntimePathLayout.ResolveTimelinesDirectory` 逐条一致：直接子目录 → 开发布局兄弟目录 →
    // 旧式插件配置目录（仅已存在时）→ 开发布局兄弟目录兜底 → 运行时根下。
    private static string ResolveTimelinesDirectory(string runtimeRoot, string? pluginConfigDirectory)
    {
        var direct = Path.Combine(runtimeRoot, "Timelines");
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(runtimeRoot);
        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
        {
            var devSibling = Path.Combine(parent.FullName, "Timelines");
            if (Directory.Exists(devSibling))
                return devSibling;
        }

        if (!string.IsNullOrWhiteSpace(pluginConfigDirectory))
        {
            var legacyConfig = Path.Combine(Normalize(pluginConfigDirectory), "Timelines");
            if (Directory.Exists(legacyConfig))
                return legacyConfig;
        }

        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
            return Path.Combine(parent.FullName, "Timelines");

        return direct;
    }

    private static string ResolveTimelineSkillsDirectory(string runtimeRoot)
    {
        var direct = Path.Combine(runtimeRoot, "TimelineSkills");
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(runtimeRoot);
        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
            return Path.Combine(parent.FullName, "TimelineSkills");

        return direct;
    }

    // 与 Core 的 `RuntimePathLayout.ResolveDutiesDirectory` 逐条一致：直接子目录 → 开发布局兄弟目录 →
    // 仓库开发输出目录（仅当存在 AEAssist4.sln 与 data/duties 时）→ 开发布局兄弟目录兜底 → 运行时根下。
    public static string ResolveDutiesDirectory(string runtimeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeRoot);

        var normalized = Normalize(runtimeRoot);
        var direct = Path.Combine(normalized, "Duties");
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(normalized);
        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
        {
            var devSibling = Path.Combine(parent.FullName, "Duties");
            if (Directory.Exists(devSibling))
                return devSibling;

            var outputDir = parent.Parent;
            var repoRoot = outputDir?.Parent;
            if (outputDir is not null
                && string.Equals(outputDir.Name, "Output", StringComparison.OrdinalIgnoreCase)
                && repoRoot is not null
                && File.Exists(Path.Combine(repoRoot.FullName, "AEAssist4.sln")))
            {
                var repoDuties = Path.Combine(repoRoot.FullName, "data", "duties");
                if (Directory.Exists(repoDuties))
                    return repoDuties;
            }

            return devSibling;
        }

        return direct;
    }

    private static bool IsBuildConfigurationDirectory(string name) => name is "Debug" or "Release";

    private static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(full);
    }
}
