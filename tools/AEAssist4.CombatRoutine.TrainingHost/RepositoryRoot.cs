namespace AEAssist4.CombatRoutine.TrainingHost;

/// <summary>
/// 仓库根目录的发现。机制 profile 这类"随源码走、不随构建走"的文件从仓库源路径读
/// （与 `benchmark-profile.json` 同法），所以 `dotnet run` 与 `Output/` 下的 exe 都找得到同一份。
/// </summary>
public static class RepositoryRoot
{
    /// <summary>从 `AppContext.BaseDirectory` 向上找 `AEAssist4.sln`；找不到当场抛，不回退到当前目录。</summary>
    public static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
            directory = directory.Parent;

        return directory?.FullName
            ?? throw new DirectoryNotFoundException($"AEAssist4.sln not found above {AppContext.BaseDirectory}.");
    }
}
