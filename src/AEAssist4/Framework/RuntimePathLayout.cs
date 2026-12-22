namespace AEAssist4.Framework;

/// <summary>
/// 宿主运行时路径布局：统一解析 Core、Resources、ACR、TimelineSkills、Timelines、Duties 与 Log 目录，
/// 以 Loader 所在运行时根目录为锚点，区分只读程序/云端同步目录与运行期生成目录，避免各模块重复拼接。
/// </summary>
public sealed record RuntimePathLayout(
    string RuntimeRoot,
    string CoreDirectory,
    string ResourcesDirectory,
    string AcrRootDirectory,
    string TimelineSkillsDirectory,
    string TimelinesDirectory,
    string LogDirectory,
    string DutiesDirectory)
{
    /// <summary>兼容旧版 7 参数构造：自动按运行时根目录解析 <see cref="DutiesDirectory"/>。</summary>
    public RuntimePathLayout(
        string RuntimeRoot,
        string CoreDirectory,
        string ResourcesDirectory,
        string AcrRootDirectory,
        string TimelineSkillsDirectory,
        string TimelinesDirectory,
        string LogDirectory)
        : this(
            RuntimeRoot,
            CoreDirectory,
            ResourcesDirectory,
            AcrRootDirectory,
            TimelineSkillsDirectory,
            TimelinesDirectory,
            LogDirectory,
            ResolveDutiesDirectory(RuntimeRoot))
    {
    }

    /// <summary>按显式运行时根目录、Loader 所在目录与插件配置目录解析统一路径布局。</summary>
    public static RuntimePathLayout Resolve(
        string? explicitRuntimeRoot,
        string? assemblyDirectory,
        string? pluginConfigDirectory)
    {
        var rawRoot = !string.IsNullOrWhiteSpace(explicitRuntimeRoot)
            ? explicitRuntimeRoot
            : !string.IsNullOrWhiteSpace(assemblyDirectory)
                ? assemblyDirectory
                : ResolveFallbackAssemblyDirectory();

        var runtimeRoot = NormalizeDirectoryPath(Path.GetFullPath(rawRoot));
        var coreDirectory = ResolveCoreDirectory(runtimeRoot);
        var resourcesDirectory = ResolveResourcesDirectory(runtimeRoot, coreDirectory);
        var acrRootDirectory = ResolveAcrRootDirectory(runtimeRoot);
        var timelineSkillsDirectory = ResolveTimelineSkillsDirectory(runtimeRoot);
        var timelinesDirectory = ResolveTimelinesDirectory(runtimeRoot, pluginConfigDirectory);
        var logDirectory = ResolveLogDirectory(runtimeRoot);
        var dutiesDirectory = ResolveDutiesDirectory(runtimeRoot);

        return new RuntimePathLayout(
            runtimeRoot,
            coreDirectory,
            resourcesDirectory,
            acrRootDirectory,
            timelineSkillsDirectory,
            timelinesDirectory,
            logDirectory,
            dutiesDirectory);
    }

    /// <summary>
    /// 解析 Duties 数据目录：优先取运行时根目录下的 <c>Duties</c>，
    /// 其次识别 <c>Output/&lt;Cfg&gt;/</c> 开发布局兄弟目录；若位于源码仓库开发输出目录且存在 <c>data/duties</c>，
    /// 则回退到仓库内的 <c>data/duties</c>（规则须与 Loader 侧 <c>RuntimeLayout.ResolveDutiesDirectory</c> 逐条一致）。
    /// </summary>
    public static string ResolveDutiesDirectory(string runtimeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeRoot);

        var normalized = NormalizeDirectoryPath(Path.GetFullPath(runtimeRoot));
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

    /// <summary>
    /// 解析 TimelineSkills 目录：优先取运行时根目录下的 <c>TimelineSkills</c>，
    /// 其次识别 <c>Output/&lt;Cfg&gt;/</c> 开发布局。
    /// </summary>
    public static string ResolveTimelineSkillsDirectory(string runtimeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeRoot);

        var normalized = NormalizeDirectoryPath(Path.GetFullPath(runtimeRoot));
        var direct = Path.Combine(normalized, "TimelineSkills");
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(normalized);
        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
            return Path.Combine(parent.FullName, "TimelineSkills");

        return direct;
    }

    /// <summary>
    /// 解析时间轴根目录：优先使用运行时根目录下的 <c>Timelines</c>（或开发布局 <c>Output/&lt;Cfg&gt;/Timelines</c>）；
    /// 若两者均不存在且旧式插件配置目录下已有 <c>Timelines</c>，则兼容读取旧目录；新建场景默认落在运行时根目录下。
    /// </summary>
    public static string ResolveTimelinesDirectory(string runtimeRoot, string? pluginConfigDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeRoot);

        var normalized = NormalizeDirectoryPath(Path.GetFullPath(runtimeRoot));
        var direct = Path.Combine(normalized, "Timelines");
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(normalized);
        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
        {
            var devSibling = Path.Combine(parent.FullName, "Timelines");
            if (Directory.Exists(devSibling))
                return devSibling;
        }

        if (!string.IsNullOrWhiteSpace(pluginConfigDirectory))
        {
            var legacyConfig = Path.Combine(NormalizeDirectoryPath(Path.GetFullPath(pluginConfigDirectory)), "Timelines");
            if (Directory.Exists(legacyConfig))
                return legacyConfig;
        }

        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
            return Path.Combine(parent.FullName, "Timelines");

        return direct;
    }

    /// <summary>
    /// 解析 ACR 根目录：优先使用运行时根目录下的 <c>ACR</c>，
    /// 其次识别 <c>Output/&lt;Cfg&gt;/</c> 开发布局，最后仅在旧式宿主外目录已存在时回退，避免新装污染上级插件目录。
    /// </summary>
    public static string ResolveAcrRootDirectory(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);

        var normalized = NormalizeDirectoryPath(Path.GetFullPath(baseDirectory));
        var direct = Path.Combine(normalized, "ACR");
        if (Directory.Exists(direct))
            return direct;

        var parent = Directory.GetParent(normalized);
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

    /// <summary>定位 Core 主程序集文件：依次探测 <c>Core/</c>、旧式 <c>AEAssist4/</c> 与根目录，最后回退到 Loader 与反射位置。</summary>
    public static string? ResolveCoreAssemblyFilePath(string? baseDir, string? loaderLocation)
    {
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            var normalized = NormalizeDirectoryPath(baseDir);
            var corePath = Path.Combine(normalized, "Core", "AEAssist4.dll");
            if (File.Exists(corePath))
                return corePath;

            var legacyCorePath = Path.Combine(normalized, "AEAssist4", "AEAssist4.dll");
            if (File.Exists(legacyCorePath))
                return legacyCorePath;

            var directCorePath = Path.Combine(normalized, "AEAssist4.dll");
            if (File.Exists(directCorePath))
                return directCorePath;
        }

        if (!string.IsNullOrWhiteSpace(loaderLocation) && File.Exists(loaderLocation))
            return loaderLocation;

        var assemblyLocation = typeof(CoreEntry).Assembly.Location;
        return !string.IsNullOrEmpty(assemblyLocation) && File.Exists(assemblyLocation)
            ? assemblyLocation
            : null;
    }

    private static string ResolveFallbackAssemblyDirectory()
    {
        var locationDir = Path.GetDirectoryName(typeof(CoreEntry).Assembly.Location);
        return !string.IsNullOrWhiteSpace(locationDir) ? locationDir : AppContext.BaseDirectory;
    }

    // Core 目录的规范位置是 `{root}/Core`（与本地构建、发布包布局一致）；只有旧式 `{root}/AEAssist4`
    // 真实存在时才沿用。两者都不存在时返回规范位置，而不是根目录——否则全新安装会把 Core 平铺到 Loader 旁边。
    // 读取侧另有根目录回退（`ResolveCoreAssemblyFilePath`），与 Loader 的 `RuntimeLayout` 逐条一致。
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

    private static string ResolveLogDirectory(string runtimeRoot)
    {
        var parent = Directory.GetParent(runtimeRoot);
        if (parent is not null && IsBuildConfigurationDirectory(parent.Name))
            return Path.Combine(parent.FullName, "Log", new DirectoryInfo(runtimeRoot).Name);

        return Path.Combine(runtimeRoot, "Log");
    }

    private static bool IsBuildConfigurationDirectory(string name) => name is "Debug" or "Release";

    private static string NormalizeDirectoryPath(string path) => Path.TrimEndingDirectorySeparator(path);
}
