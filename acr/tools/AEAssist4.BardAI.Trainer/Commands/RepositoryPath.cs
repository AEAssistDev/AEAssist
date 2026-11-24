namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 命令层的路径口径：相对路径按 ACR 仓根解析，打印只给仓库内相对路径（不把绝对路径写进产物）。
/// 解析规则全在 <see cref="RepositoryRoot"/>，这里只做转发。
/// </summary>
internal static class RepositoryPath
{
    /// <summary>按 ACR 仓根解析相对路径；`acr/` 前缀剥掉，`artifacts/` 落到宿主的产物树。</summary>
    public static string Resolve(string path) =>
        RepositoryRoot.Resolve(path);

    /// <summary>空值退回 <paramref name="fallback"/>，再按仓库根解析。</summary>
    public static string Resolve(string? path, string fallback) =>
        Resolve(string.IsNullOrWhiteSpace(path) ? fallback : path);

    /// <summary>能表示成仓库内相对路径就用它（正斜杠），否则只留文件名。</summary>
    public static string Display(string path) =>
        RepositoryRoot.Display(path);
}
