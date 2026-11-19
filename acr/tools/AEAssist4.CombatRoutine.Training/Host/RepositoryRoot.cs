namespace AEAssist4.CombatRoutine.Training;

/// <summary>
/// ACR 仓库根与宿主夹具的发现。
/// 仓库根认 `AEAssist.ACR.sln`（独立成仓后它就在根上）。在本仓开发时 ACR 工具的输出落在宿主仓的
/// `Output/Tools/`，向上只会碰到宿主的 `AEAssist4.sln` 与旁边的 `acr/`，所以那个形态也认。
/// 宿主夹具（`Simulation` 的机制 profile 与 boss 轴）不读宿主源码目录，而是读构建期
/// 从 `$(HostFixturesDir)` 复制进输出目录的 `host-fixtures/`——ACR 只吃宿主编译产物。
/// </summary>
public static class RepositoryRoot
{
    /// <summary>从 <paramref name="start"/> 向上找 ACR 根；找不到当场抛，不回退到当前目录。</summary>
    public static string Find(string? start = null)
    {
        var directory = new DirectoryInfo(start ?? AppContext.BaseDirectory);
        while (directory is not null)
        {
            var own = Path.Combine(directory.FullName, "AEAssist.ACR.sln");
            if (File.Exists(own)) return directory.FullName;

            // 单仓双根的开发形态：宿主 sln 旁有 acr/ 子目录。
            var nested = Path.Combine(directory.FullName, "acr", "AEAssist.ACR.sln");
            if (File.Exists(nested)) return Path.GetDirectoryName(nested)!;

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            $"AEAssist.ACR.sln not found above {start ?? AppContext.BaseDirectory}.");
    }

    /// <summary>
    /// 含 `artifacts/` 的根：单仓开发时宿主仓根（`Output/Tools/` 里的 ACR 工具与 ACR 测试都把产物
    /// 写回宿主 `artifacts/`，CI 也按宿主根上传），独立成仓时就是 ACR 根。
    /// </summary>
    public static string ArtifactsRoot => Path.Combine(ArtifactParent, "artifacts");

    /// <summary>产物树的父目录：单仓开发时是宿主仓根，独立成仓时是 ACR 根。</summary>
    public static string ArtifactParent
    {
        get
        {
            var parent = Path.GetDirectoryName(Find());
            return parent is not null && File.Exists(Path.Combine(parent, "AEAssist4.sln"))
                ? parent
                : Find();
        }
    }

    /// <summary>
    /// 按 ACR 根解析相对路径，并吸收宿主仓根写法：
    /// 开头的 `acr/` 先剥掉；`artifacts/…` 落到 <see cref="ArtifactsRoot"/>（宿主的产物树），
    /// 其余（`config/…`、`test/…`、`docs/…`）落在 ACR 根。绝对路径原样规范化。
    /// </summary>
    public static string Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Path.IsPathRooted(path)) return Path.GetFullPath(path);

        var relative = path.Replace('\\', '/').TrimStart('/');
        if (relative.StartsWith("acr/", StringComparison.OrdinalIgnoreCase))
            relative = relative[4..];

        var baseDirectory = relative.StartsWith("artifacts/", StringComparison.OrdinalIgnoreCase)
            ? ArtifactParent
            : Find();
        return Path.GetFullPath(Path.Combine(baseDirectory, relative));
    }

    /// <summary>能表示成 ACR 仓内相对路径就用它（正斜杠），否则只留文件名。</summary>
    public static string Display(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var relative = Path.GetRelativePath(Find(), path);
        if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            return relative.Replace('\\', '/');
        return Path.GetFileName(path);
    }


    /// <summary>宿主夹具根：构建期从宿主 SDK 复制到输出目录的 `host-fixtures/`。</summary>
    public static string HostFixtures => Path.Combine(AppContext.BaseDirectory, "host-fixtures");

    /// <summary>机制 profile 目录（随宿主 SDK 导出的 `fixtures/Profiles`）。</summary>
    public static string HostProfilesDirectory => Path.Combine(HostFixtures, "Profiles");

    /// <summary>boss 时间轴目录（随宿主 SDK 导出的 `fixtures/Schedules`）。</summary>
    public static string HostSchedulesDirectory => Path.Combine(HostFixtures, "Schedules");
}
