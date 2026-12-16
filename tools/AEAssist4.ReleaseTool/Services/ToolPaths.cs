namespace AEAssist4.ReleaseTool.Services;

// 工具默认路径：从当前目录或 exe 目录向上找 AEAssist4.sln，定位仓库根与 Output 目录。
public static class ToolPaths
{
    public static string? DetectRepoRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var directory = string.IsNullOrWhiteSpace(start) ? null : new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                    return directory.FullName;

                directory = directory.Parent;
            }
        }

        return null;
    }

    public static string DefaultOssDirectory()
        => DetectRepoRoot() is { } root
            ? Path.Combine(root, "Output", "Release", "OssRelease")
            : string.Empty;

    public static string DefaultAcrDirectory()
        => DetectRepoRoot() is { } root
            ? Path.Combine(root, "Output", "Release", "ACR")
            : string.Empty;

    public static string DefaultTimelinesDirectory()
        => DetectRepoRoot() is { } root
            ? Path.Combine(root, "acr", "config", "timelines", "_baseline")
            : string.Empty;

    public static string DefaultTimelineSkillsDirectory()
        => DetectRepoRoot() is { } root
            ? Path.Combine(root, "Output", "Release", "TimelineSkills")
            : string.Empty;

    public static string DefaultModuleDirectory(string moduleId)
    {
        var definition = AEAssist4.ReleaseTool.Core.ReleaseModuleCatalog.GetRequired(moduleId);
        return DetectRepoRoot() is { } root
            ? Path.GetFullPath(Path.Combine(root, definition.DefaultRelativeSourcePath.Replace('/', Path.DirectorySeparatorChar)))
            : string.Empty;
    }

    // 版本文件始终在仓库根 `version.json`，由发布工具在成功后自增，并随 git 提交。
    public static string DefaultVersionFile()
        => DetectRepoRoot() is { } root
            ? Path.Combine(root, "version.json")
            : Path.Combine(Environment.CurrentDirectory, "version.json");

    // 默认配置文件：仓库根的 config/local/release.json（已被 .gitignore 忽略，可存明文密钥）。
    // 脱离仓库运行时回退到 %APPDATA%\AEAssist4\release.json，避免写只读的安装目录。
    public static string DefaultConfigPath()
        => DetectRepoRoot() is { } root
            ? Path.Combine(root, "config", "local", "release.json")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AEAssist4", "release.json");

    // 优先级：--config 参数 > AEASSIST4_RELEASE_CONFIG > 默认路径。
    public static string ResolveConfigPath(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
            return Path.GetFullPath(explicitPath);

        var fromEnvironment = Environment.GetEnvironmentVariable("AEASSIST4_RELEASE_CONFIG");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
            return Path.GetFullPath(fromEnvironment);

        return DefaultConfigPath();
    }

    // 配置里的输入目录按仓库根解析；找不到仓库根时退回当前目录。
    public static string ResolveInputPath(string value)
    {
        var text = value.Trim();
        if (Path.IsPathRooted(text))
            return Path.GetFullPath(text);

        var root = DetectRepoRoot() ?? Environment.CurrentDirectory;
        return Path.GetFullPath(Path.Combine(root, text));
    }
}
