namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 仓库内路径的两件事：相对路径按 ACR 仓根解析、打印时只给仓库内相对路径
/// （不把绝对路径写进产物 / 日志）。命令层共用这一份，别再各写一份 `Resolve` / `Display`。
/// 解析规则（宿主仓根写法 `acr/…`、产物树 `artifacts/…` 的去向）全在
/// <see cref="RepositoryRoot"/>，这里只做转发。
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
