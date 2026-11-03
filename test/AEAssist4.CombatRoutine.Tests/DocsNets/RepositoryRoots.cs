using System;
using System.IO;

namespace AEAssist4.CombatRoutine.Tests;

// 文档网辅助类：从测试程序集与当前目录各往上找一次 AEAssist4.sln 定位仓库根目录。
internal static class RepositoryRoots
{
    public static string Find()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                    return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            $"找不到仓库根（含 AEAssist4.sln 的目录）。BaseDirectory={AppContext.BaseDirectory}，cwd={Directory.GetCurrentDirectory()}");
    }
}
