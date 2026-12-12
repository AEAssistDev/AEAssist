using System;
using System.IO;

namespace AEAssist4.Loader.Updater;

// Loader 侧的运行目录解析：必须与 Core 的 `AEAssist4.Framework.RuntimePathLayout` 逐条一致。
// Loader 对 Core 零编译依赖，不能直接引用那个类型；两边规则由宿主测试
// `Loader/RuntimeLayoutParityTests` 逐项对照锁定，改动任一侧都要同步。
public sealed record RuntimeLayoutSnapshot(
    string RuntimeRoot,
    string CoreDirectory,
    string ResourcesDirectory,
    string AcrRootDirectory,
    string TimelineSkillsDirectory);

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

        return ResolveForRoot(runtimeRoot);
    }

    public static RuntimeLayoutSnapshot ResolveForRoot(string runtimeRoot)
    {
        var root = Normalize(runtimeRoot);
        var coreDirectory = ResolveCoreDirectory(root);
        var resourcesDirectory = ResolveResourcesDirectory(root, coreDirectory);
        var acrRootDirectory = ResolveAcrRootDirectory(root);
        var timelineSkillsDirectory = ResolveTimelineSkillsDirectory(root);

        return new RuntimeLayoutSnapshot(root, coreDirectory, resourcesDirectory, acrRootDirectory, timelineSkillsDirectory);
    }

    // 运行时根优先取 Loader 同级已有 Core 的目录；其次取 {pluginConfigDir}/Runtime；
    // 都没有时按“就地更新”把 Loader 目录当作新安装根。
    private static string ResolveRuntimeRoot(string loaderDirectory, string? pluginConfigDirectory)
    {
        if (HasCore(loaderDirectory))
            return loaderDirectory;

        if (pluginConfigDirectory is not null)
        {
            var managedRoot = Path.Combine(pluginConfigDirectory, "Runtime");
            if (HasCore(managedRoot))
                return managedRoot;
        }

        return loaderDirectory;
    }

    private static bool HasCore(string runtimeRoot)
    {
        return File.Exists(Path.Combine(runtimeRoot, "Core", "AEAssist4.dll"))
            || File.Exists(Path.Combine(runtimeRoot, "AEAssist4", "AEAssist4.dll"));
    }

    private static string ResolveCoreDirectory(string runtimeRoot)
    {
        var coreDir = Path.Combine(runtimeRoot, "Core");
        if (Directory.Exists(coreDir) || File.Exists(Path.Combine(coreDir, "AEAssist4.dll")))
            return coreDir;

        var legacyDir = Path.Combine(runtimeRoot, "AEAssist4");
        if (Directory.Exists(legacyDir) || File.Exists(Path.Combine(legacyDir, "AEAssist4.dll")))
            return legacyDir;

        return runtimeRoot;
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

    private static bool IsBuildConfigurationDirectory(string name) => name is "Debug" or "Release";

    private static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        return Path.TrimEndingDirectorySeparator(full);
    }
}
