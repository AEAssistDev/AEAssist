using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `Framework/` 对 `Modules/` 的依赖只允许出现在点名清单里。
//
// 这条网换掉的是 `2026-10-17-runbook.md` §5 里那句"`Framework/` 不依赖 `Modules/`（grep 0）"——
// 那条判据不可能红：本仓约定"`Modules/` 段不进命名空间"，所以 `grep 'using AEAssist4.Modules'`
// 全仓恒为 0。真实的依赖是模块命名空间 `AEAssist4.CombatRoutine*`，它分两层：
//   * `AEAssist4.CombatRoutine.Contracts…` —— 另一个程序集（工程 `AEAssist4.CombatRoutine.Contracts`），
//     框架依赖它是允许的方向（帧纯值、契约）。
//   * `AEAssist4.CombatRoutine` / `AEAssist4.CombatRoutine.Ui` … —— Core 的模块命名空间，
//     这才是"框架依赖业务"。点名清单里每一条都写清了理由；多一个就红。
//
// 为什么是文本扫描而不是编译期：`Framework/` 与 `Modules/` 在同一个程序集里，CLR 层面没有
// "命名空间引用"这种东西可查；这条边界本来就是命名空间约定，能机械化的只有源码文本。
// 扫描面同时认两种写法：`using ……;` 与内联限定名（`AEAssist4.CombatRoutine.X.Y`）。
public sealed class FrameworkModuleBoundaryTests
{
    private const string FrameworkRoot = "src/AEAssist4/Framework";

    /// <summary>扫描面自检：低于这个数就是目录搬了或遍历坏了，不是"全都不依赖"。</summary>
    private const int MinimumFrameworkFiles = 60;

    // 点名清单：只有这几个文件可以有"框架 → 模块"的依赖，每条写清为什么。
    // 依赖没了要同时删这一行（`EveryAllowlistEntryStillHasItsDependency` 盯着）；
    // 加一条等于改架构决定，写理由之前别加。
    private static readonly (string Path, string Reason)[] Allowlist =
    [
        (
            "src/AEAssist4/Framework/Di/ServiceRegistrar.cs",
            "组合根：模块的接口映射就写在这一个文件里，不认识模块类型就没法注册"),
        (
            "src/AEAssist4/Framework/MemApi/MemApiCombatFrameSnapshotSource.cs",
            "帧来源适配器：它实现的 ICombatFrameSnapshotSource 定义在模块侧（Modules/CombatRoutine/Targeting/CombatFramePublisher.cs）"),

        (
            "src/AEAssist4/Framework/Windows/RotationOverlayRenderer.cs",
            "浮层渲染器：会话身份 PackageSessionKey（AEAssist4.CombatRoutine）与作者面接口 IRotationUiService/IRotationUiSession（.Ui）都在模块侧"),
        (
            "src/AEAssist4/Framework/JobPack/JobPackCatalog.cs",
            "职业包目录扫描器：把宿主按字节流装载的包程序集登记进入口 ALC 的共享表（PackageAssemblyLoadContext.AddHostAssembly），入口包才会复用它、包目录 dll 才不锁；共享表定义在模块侧"),
    ];

    // `using AEAssist4.CombatRoutine…;`。`.Contracts` 必须排除（独立的契约程序集）。
    private static readonly Regex ModuleUsingPattern = new(
        @"^\s*using\s+(?<target>AEAssist4\.CombatRoutine(?!\.Contracts)[A-Za-z0-9_.]*)\s*;",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // 内联限定名（没写 `using`，直接写全名）：`AEAssist4.CombatRoutine.Ui.OverlayPane`。
    private static readonly Regex ModuleQualifiedNamePattern = new(
        @"AEAssist4\.CombatRoutine(?!\.Contracts)(?:\.[A-Za-z_][A-Za-z0-9_]*)+",
        RegexOptions.Compiled);

    [Fact]
    public void FrameworkOnlyDependsOnTheNamedModules()
    {
        var root = RepositoryRoot();
        var files = FrameworkFiles(root).ToList();
        var allowed = Allowlist.Select(entry => entry.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var violations = new List<string>();
        var dependents = 0;
        foreach (var file in files)
        {
            var dependencies = ModuleDependenciesOf(File.ReadAllLines(file));
            if (dependencies.Count == 0) continue;
            dependents++;
            var relative = RepositoryRelative(root, file);
            if (allowed.Contains(relative)) continue;
            violations.Add($"{relative} → {string.Join("、", dependencies)}");
        }

        var report = new StringBuilder();
        report.AppendLine(
            $"扫了 {files.Count} 个 `Framework/` 下的 .cs，其中 {dependents} 个文件依赖模块命名空间；"
            + $"点名清单 {Allowlist.Length} 条，越界 {violations.Count} 个：");
        foreach (var violation in violations)
            report.AppendLine("  " + violation);

        // 扫描面自检：目录改名或正则坏掉时，这条网会安静地"全绿"。
        Assert.True(files.Count >= MinimumFrameworkFiles,
            $"只扫到 {files.Count} 个文件 —— Framework/ 的位置或遍历方式变了，这条网等于没装");
        Assert.True(dependents > 0, "一处「框架 → 模块」依赖都没扫到 —— 判据与源码的写法对不上");
        Assert.True(violations.Count == 0, report.ToString());
    }

    [Fact]
    public void EveryAllowlistEntryStillHasItsDependency()
    {
        var root = RepositoryRoot();
        var stale = new List<string>();
        foreach (var (path, reason) in Allowlist)
        {
            var full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                stale.Add($"{path} —— 文件不存在（改名之后要同步清单；原理由：{reason}）");
                continue;
            }

            if (ModuleDependenciesOf(File.ReadAllLines(full)).Count == 0)
                stale.Add($"{path} —— 已经没有模块依赖了，删掉这一条（原理由：{reason}）");
        }

        // 清单是账，不是豁免：依赖没了还留着条目，下一个真正的越界会顺着这条假账溜过去。
        Assert.True(stale.Count == 0, "点名清单有过期条目：\n  " + string.Join("\n  ", stale));
    }

    [Fact]
    public void ContractsIsNotCountedAsAModuleDependency()
    {
        // 反例取自活树：它只 `using …Contracts`，必须被判成"没有模块依赖"。
        // 这一条是那个"18 处"错数的根因——把契约程序集算进了模块。
        var root = RepositoryRoot();
        var contractsOnly = Path.Combine(root, "src", "AEAssist4", "Framework", "MemApi", "JobGaugeMapping.cs");
        Assert.True(File.Exists(contractsOnly), $"反例文件不存在：{contractsOnly}");
        Assert.Empty(ModuleDependenciesOf(File.ReadAllLines(contractsOnly)));

        // 判据本身要能判出依赖：同一形状、但指向模块命名空间时必须命中（否则上面那条"空"没有意义）。
        Assert.NotEmpty(ModuleDependenciesOf(["using AEAssist4.CombatRoutine.Ui;"]));
        Assert.NotEmpty(ModuleDependenciesOf(["var pane = new AEAssist4.CombatRoutine.Ui.OverlayPane();"]));
    }

    // 一段源码里出现的模块依赖：`using` 写法的目标命名空间，以及内联限定名。去重后按序返回。
    private static List<string> ModuleDependenciesOf(IEnumerable<string> lines)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var usingMatch = ModuleUsingPattern.Match(line);
            if (usingMatch.Success)
            {
                found.Add(usingMatch.Groups["target"].Value);
                continue;   // `using` 行的限定名就是那个命名空间，别记两遍
            }

            foreach (Match match in ModuleQualifiedNamePattern.Matches(line))
                found.Add(match.Value);
        }

        return [.. found];
    }

    private static IEnumerable<string> FrameworkFiles(string root) =>
        Directory.EnumerateFiles(
            Path.Combine(root, FrameworkRoot.Replace('/', Path.DirectorySeparatorChar)),
            "*.cs",
            SearchOption.AllDirectories);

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
            $"找不到仓库根（含 AEAssist4.sln 的目录）。BaseDirectory={AppContext.BaseDirectory}，cwd={Directory.GetCurrentDirectory()}");
    }

    private static string RepositoryRelative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
}
