using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.BardAI.Fidelity;

/// <summary>
/// 钉住 `docs/contracts/brd-top20-boundary-v1.md`（R0.4 任务边界）的四张表：源码 owner 矩阵必须与各
/// `.csproj` 的 `<Compile Include>` 逐项相等；`AEAssist.ACR.Shared` 不得长成工程；Core 不得引用 ACR 包；
/// 删除清单里每个符号必须有声明且类别/阶段在冻结集合内；必测项只能四态且证据文件必须存在。
/// 表格与工程文件对不上时这里红——不允许文档与实际落点各说一套。
/// </summary>
public sealed class Top20BoundaryTests
{
    private const string ContractPath = "docs/contracts/brd-top20-boundary-v1.md";

    private const string SharedMarker = "ACR.Shared/";

    private static readonly string[] Categories = ["保留", "改造", "删除", "仅测试"];

    private static readonly string[] Stages =
    [
        "R0.1", "R0.2", "R0.3", "R0.4",
        "R1.1", "R1.2", "R1.3", "R1.4",
        "R2.1", "R2.2", "R3.1", "R3.2",
        "R4.1", "R4.2", "R4.3",
        "R5", "R6",
    ];

    private static readonly string[] GateStatuses = ["PASS", "FAIL", "UNTESTED", "NOT-APPLICABLE"];

    // 已经交付并拿到证据的阶段。没进这一组就写 PASS 会红：把"以后会测"写成 PASS
    // 是这张表最容易退化成一句空话的方式。
    private static readonly string[] CompletedStages = ["R0.1", "R0.2", "R0.3", "R0.4", "R1.1", "R1.2", "R1.3", "R2.1", "R2.2", "R3.1", "R3.2", "R4.1", "R4.2", "R4.3"];

    private static readonly string[] DecisionStates = ["已定", "进行中", "未决"];

    [Fact]
    public void TheOwnerMatrixMatchesEveryProjectFile()
    {
        var root = RepositoryRoot();
        var rows = Table(root, "## 源码 owner 矩阵");
        Assert.Equal(5, rows.Count);

        var declared = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            Assert.Equal(3, row.Count);
            var project = Unquote(row[0]);
            var projectFile = Path.Combine(root, project, Path.GetFileName(project) + ".csproj");
            Assert.True(File.Exists(projectFile), projectFile + " does not exist");

            if (row[1].Trim() == "无")
            {
                Assert.Empty(SharedSources(projectFile));

                // 宿主与包之间只有 Contracts：Core 一旦引用 ACR 包，单 DLL 与可回收 ALC 的前提就破了。
                Assert.DoesNotContain("AEAssist.ACR", File.ReadAllText(projectFile), StringComparison.Ordinal);
                continue;
            }

            var expected = row[1]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Unquote)
                .ToHashSet(StringComparer.Ordinal);
            Assert.Equal(Expected(expected), Expected(SharedSources(projectFile)));
            declared[Path.GetRelativePath(root, projectFile).Replace('\\', '/')] = expected;
        }

        // 反向：真正链接共享源码的工程恰好是矩阵里列出的那些，多一个少一个都红。
        var actual = EnumerateProjects(root)
            .Where(project => SharedSources(project).Count > 0)
            .Select(project => Path.GetRelativePath(root, project).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(Expected(declared.Keys), Expected(actual));
    }

    [Fact]
    public void TheSharedSourceTreeIsNotAProject()
    {
        var root = RepositoryRoot();
        var shared = Path.Combine(root, "src", "AEAssist.ACR.Shared");
        Assert.True(Directory.Exists(shared));

        // 它一旦有工程文件，"链接源码"就退化成"引用工程"，包内那份类型身份随之改变。
        Assert.Empty(Directory.EnumerateFiles(shared, "*.csproj", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(shared, "*.props", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(shared, "*.targets", SearchOption.AllDirectories));
    }

    [Fact]
    public void EveryDeletionRowNamesARealSymbolAndAFrozenStage()
    {
        var root = RepositoryRoot();
        var declarations = DeclaredTypes(root);
        var rows = Table(root, "## 逐符号删除清单");
        Assert.True(rows.Count >= 50, "the deletion list shrank to " + rows.Count + " rows");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            Assert.Equal(4, row.Count);
            var symbol = Unquote(row[0]);
            Assert.True(seen.Add(symbol), symbol + " is listed twice");
            Assert.Contains(row[1].Trim(), Categories);
            Assert.Contains(row[2].Trim(), Stages);
            Assert.False(string.IsNullOrWhiteSpace(row[3]), symbol + " has no evidence");

            // 一行如果已经真的删了（证据格里写「已删（阶段）」），它就该在 src 下找不到声明；
            // 反过来说，还找得到的符号不许自称已删。两边都判，删完只改文档会在这一条上红。
            var markedDeleted = row[3].Contains("已删", StringComparison.Ordinal);
            if (markedDeleted)
            {
                Assert.False(declarations.Contains(symbol), symbol + " is marked deleted but is still declared under src");
            }
            else
            {
                Assert.True(declarations.Contains(symbol), symbol + " is not declared anywhere under src");
            }
        }
    }

    [Fact]
    public void EveryMustTestRowIsFrozenAndItsEvidenceExists()
    {
        var root = RepositoryRoot();
        var rows = Table(root, "## 必测项证据");
        Assert.True(rows.Count >= 30, "the must-test table shrank to " + rows.Count + " rows");

        foreach (var row in rows)
        {
            Assert.Equal(5, row.Count);
            var item = row[0].Trim();
            AssertStageList(row[2], item);
            Assert.Contains(row[3].Trim(), GateStatuses);

            foreach (var path in CitedPaths(row[1]))
            {
                var resolved = Path.Combine(root, path);
                if (!File.Exists(resolved) && path.StartsWith("docs/plans/", StringComparison.Ordinal))
                {
                    var archived = Path.Combine(root, "docs", "archive", "plans", Path.GetFileName(path));
                    if (File.Exists(archived))
                    {
                        resolved = archived;
                    }
                }
                Assert.True(File.Exists(resolved), item + " cites a missing file: " + path);
            }

            // 只有**已经交付**的阶段能写 PASS / NOT-APPLICABLE：未来的必测项一律 UNTESTED 或 FAIL，
            // 不许出现"以后会测"的 PASS。已交付集合就在 CompletedStages 里，改它是一次显式的声明。
            var status = row[3].Trim();
            if (status is "PASS" or "NOT-APPLICABLE")
            {
                foreach (var stage in row[2].Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    Assert.Contains(stage, CompletedStages);
                }
            }
        }

        Assert.Contains(rows, row => row[3].Trim() == "UNTESTED");
    }

    [Fact]
    public void EveryOpenDecisionCarriesAnOwnerAndAState()
    {
        var root = RepositoryRoot();
        var rows = Table(root, "## 未决决策");
        Assert.True(rows.Count >= 10, "the decision table shrank to " + rows.Count + " rows");

        foreach (var row in rows)
        {
            Assert.Equal(4, row.Count);
            Assert.False(string.IsNullOrWhiteSpace(row[0]), "decision has no name");
            AssertStageList(row[1], row[0].Trim());
            Assert.False(string.IsNullOrWhiteSpace(row[2]), row[0].Trim() + " has no evidence source");
            Assert.Contains(row[3].Trim(), DecisionStates);
        }
    }

    private static void AssertStageList(string cell, string subject)
    {
        foreach (var stage in cell.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Assert.Contains(stage, Stages);
        }

        Assert.False(string.IsNullOrWhiteSpace(cell), subject + " has no stage");
    }

    private static IEnumerable<string> CitedPaths(string cell)
    {
        foreach (Match match in Regex.Matches(cell, "`(?<path>[^`]*/[^`]*)`"))
        {
            var path = match.Groups["path"].Value;
            if (path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".md", StringComparison.Ordinal))
            {
                yield return path;
            }
        }
    }

    private static HashSet<string> Expected(IEnumerable<string> values) =>
        new(values.OrderBy(value => value, StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>返回该工程从 <c>src/AEAssist.ACR.Shared/</c> 编入的源码集合（目录通配记作 <c>dir/**</c>）。</summary>
    private static HashSet<string> SharedSources(string projectPath)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(File.ReadAllText(projectPath), "<Compile\\s+Include=\"(?<path>[^\"]+)\""))
        {
            var include = match.Groups["path"].Value.Replace('\\', '/');
            var marker = include.IndexOf(SharedMarker, StringComparison.Ordinal);
            if (marker < 0)
            {
                continue;
            }

            var tail = include[(marker + SharedMarker.Length)..];
            var wildcard = tail.IndexOf("**", StringComparison.Ordinal);
            result.Add(wildcard < 0 ? tail : tail[..wildcard].TrimEnd('/') + "/**");
        }

        return result;
    }

    private static IEnumerable<string> EnumerateProjects(string root)
    {
        foreach (var directory in new[] { "src", "tools", "test" })
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var project in Directory.EnumerateFiles(path, "*.csproj", SearchOption.AllDirectories))
            {
                if (!project.Contains("artifacts", StringComparison.OrdinalIgnoreCase))
                {
                    yield return project;
                }
            }
        }
    }

    private static HashSet<string> DeclaredTypes(string root)
    {
        var declarations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains("artifacts", StringComparison.OrdinalIgnoreCase)
                || file.Contains("\\obj\\", StringComparison.Ordinal)
                || file.Contains("\\bin\\", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(
                         text,
                         "\\b(?:class|struct|enum|interface|record)\\s+(?:(?:struct|class)\\s+)?(?<name>[A-Za-z_][A-Za-z0-9_]*)"))
            {
                declarations.Add(match.Groups["name"].Value);
            }
        }

        return declarations;
    }

    private static string Unquote(string text) => text.Trim().Trim('`').Trim();

    private static IReadOnlyList<IReadOnlyList<string>> Table(string root, string heading)
    {
        var lines = File.ReadAllLines(Path.Combine(root, ContractPath));
        var start = Array.FindIndex(lines, line => line.TrimEnd() == heading);
        Assert.True(start >= 0, "heading missing from the contract: " + heading);

        var rows = new List<IReadOnlyList<string>>();
        var seenHeader = false;
        for (var index = start + 1; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                break;
            }

            if (!line.StartsWith('|'))
            {
                continue;
            }

            var pieces = line.Split('|');
            var cells = pieces.Skip(1).Take(pieces.Length - 2).Select(cell => cell.Trim()).ToArray();
            if (cells.All(cell => cell.Length > 0 && cell.All(character => character is '-' or ':')))
            {
                continue;
            }

            if (!seenHeader)
            {
                seenHeader = true;
                continue;
            }

            rows.Add(cells);
        }

        return rows;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("AEAssist4.sln not found above " + AppContext.BaseDirectory);
    }
}
