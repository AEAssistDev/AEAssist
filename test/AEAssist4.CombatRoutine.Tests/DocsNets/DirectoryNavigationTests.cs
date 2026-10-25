using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 文档规则只要求重要目录有 AGENTS.md；子目录由最近祖先的目录表导航。
// 这条网检查：本工程每个含直属 `.cs` 文件的子目录，都在最近祖先的 AGENTS.md 里被点名。
// 扫描面自检防止目录改名后网悄悄变瞎。
public sealed class DirectoryNavigationTests
{
    private const string ProjectDirectory = "test/AEAssist4.CombatRoutine.Tests";

    private const int MinimumSourceDirectories = 10;

    [Fact]
    public void EverySourceDirectoryIsNamedByItsNearestAgentsDocument()
    {
        var root = RepositoryRoot();
        var project = Path.Combine(root, ProjectDirectory);

        var directories = DirectoriesWithSources(project).ToList();
        Assert.True(directories.Count >= MinimumSourceDirectories,
            $"只找到 {directories.Count} 个含 `.cs` 的子目录（期望 ≥{MinimumSourceDirectories}）——扫描面看起来不对");

        var offenders = new List<string>();

        foreach (var directory in directories)
        {
            var document = NearestAgentsDocument(project, directory);
            var name = Path.GetFileName(directory);

            if (document is null || !File.ReadAllText(document).Contains(name, StringComparison.Ordinal))
            {
                offenders.Add(Path.GetRelativePath(project, directory).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }

        Assert.True(offenders.Count == 0,
            "这些子目录没有被最近祖先的 `AGENTS.md` 点名（共 "
            + offenders.Count.ToString(CultureInfo.InvariantCulture)
            + " 个）：" + Environment.NewLine
            + "  " + string.Join(Environment.NewLine + "  ", offenders) + Environment.NewLine
            + "在父级 `AGENTS.md` 的目录表里补一行职责即可。");
    }

    [Fact]
    public void AProbeDirectoryWithoutADocumentIsRejected()
    {
        var root = RepositoryRoot();
        var probe = Path.Combine(root, ProjectDirectory, "__probe__");

        Assert.NotNull(NearestAgentsDocument(Path.Combine(root, ProjectDirectory), probe));
        Assert.False(File.ReadAllText(NearestAgentsDocument(Path.Combine(root, ProjectDirectory), probe)!)
            .Contains("__probe__", StringComparison.Ordinal));
    }

    private static IEnumerable<string> DirectoriesWithSources(string project)
    {
        foreach (var directory in Directory.EnumerateDirectories(project, "*", SearchOption.AllDirectories))
        {
            if (IsBuildDirectory(directory)) continue;
            if (Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly).Any())
                yield return directory;
        }
    }

    private static string? NearestAgentsDocument(string project, string directory)
    {
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "AGENTS.md");
            if (File.Exists(candidate)) return candidate;
            if (string.Equals(current.FullName, project, StringComparison.OrdinalIgnoreCase)) break;
        }

        return null;
    }

    private static bool IsBuildDirectory(string path)
        => path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static string RepositoryRoot()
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
            string.Format(
                CultureInfo.InvariantCulture,
                "找不到仓库根（含 AEAssist4.sln 的目录）。BaseDirectory={0}，cwd={1}",
                AppContext.BaseDirectory,
                Directory.GetCurrentDirectory()));
    }
}
