namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// ACR 仓库根的发现。宿主测试有一份同名工具，但两边认的 sln 不同：
/// 这里认 `AEAssist.ACR.sln`，宿主认 `AEAssist4.sln`。
/// </summary>
public static class RepositoryRoots
{
    /// <summary>从测试输出目录向上找 ACR 解决方案；找不到就让测试失败，别静默跳过。</summary>
    public static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AEAssist.ACR.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("AEAssist.ACR.sln not found above " + AppContext.BaseDirectory);
    }

    /// <summary>
    /// 找一个含 `Output/&lt;配置&gt;/ACR` 的目录：本仓开发时 ACR 包按构建配置落在宿主仓根的
    /// `Output/Debug|Release|Experimental/ACR/`（宿主按插件目录的上级找 ACR），独立成仓后落点就在 ACR 仓自己根下。
    /// 两种布局都要认。
    /// </summary>
    public static string OutputRoot()
    {
        var acrRoot = Find();
        foreach (var candidate in new[] { acrRoot, Path.GetDirectoryName(acrRoot) })
        {
            if (candidate is not null && Directory.Exists(Path.Combine(candidate, "Output", Configuration, "ACR")))
            {
                return candidate;
            }
        }

        return acrRoot;
    }

    /// <summary>
    /// 测试程序集所在配置（Debug / Release / Experimental）。ACR 包与日志都按配置分目录，
    /// 所以读产物之前必须先知道自己这一份是哪一档。
    /// </summary>
    public static string Configuration
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null)
            {
                if (directory.Name is "Debug" or "Release" or "Experimental")
                {
                    return directory.Name;
                }

                directory = directory.Parent;
            }

            return "Release";
        }
    }
}
