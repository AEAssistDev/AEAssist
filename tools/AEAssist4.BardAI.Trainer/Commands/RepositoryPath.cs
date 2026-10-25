namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 仓库内路径的两件事：相对路径按**仓库根**解析、打印时只给仓库内相对路径
/// （不把绝对路径写进产物 / 日志）。命令层共用这一份，别再各写一份 `Resolve` / `Display`。
/// </summary>
internal static class RepositoryPath
{
    /// <summary>按仓库根解析相对路径；绝对路径原样规范化。</summary>
    public static string Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(RepositoryRoot.Find(), path));
    }

    /// <summary>空值退回 <paramref name="fallback"/>，再按仓库根解析。</summary>
    public static string Resolve(string? path, string fallback) =>
        Resolve(string.IsNullOrWhiteSpace(path) ? fallback : path);

    /// <summary>能表示成仓库内相对路径就用它（正斜杠），否则只留文件名。</summary>
    public static string Display(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var root = RepositoryRoot.Find();
        var relative = Path.GetRelativePath(root, path);
        if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            return relative.Replace('\\', '/');
        return Path.GetFileName(path);
    }
}
