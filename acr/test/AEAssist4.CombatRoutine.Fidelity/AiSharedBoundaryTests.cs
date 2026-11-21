using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 钉住 ACR 侧的引用边界：单仓开发形态下这一半用 <c>ProjectReference</c> 引用宿主工程，
/// 包里只保留自己与规划内核的程序集拷贝；职业事实归职业包（<c>acr/src/AEAssist4.JobPack.*</c>），
/// 规划内核（<c>Ai</c>）随包发布。宿主那半边的对应断言在宿主的 <c>JobFactsBoundaryTests</c> 里。
/// </summary>
public sealed class AiSharedBoundaryTests
{
    [Fact]
    public void TheOldSharedSourceTreeIsGone()
    {
        Assert.False(Directory.Exists(Path.Combine(RepositoryRoot(), "src", "AEAssist.ACR.Shared")));
    }

    [Fact]
    public void TheFactsCodegenLivesHereAndWritesTheBardJobPackSource()
    {
        var root = RepositoryRoot();
        // 事实是 ACR 的内容：导出事实的 Trainer 与生成 `Facts.g.cs` 的 Codegen 都在这半边，
        // 宿主树里不留任何一份（否则就是"宿主替 ACR 生成源码"的老形态）。
        Assert.False(Directory.Exists(Path.Combine(Path.GetDirectoryName(root)!, "tools", "AEAssist4.JobFacts.Codegen")));
        Assert.True(File.Exists(Path.Combine(root, "tools", "AEAssist4.JobFacts.Codegen", "FactsCodegen.cs")));

        // 默认路径相对 ACR 根解析，不写死 `acr/` 前缀：独立成仓后同一个默认值仍然成立。
        var codegen = File.ReadAllText(Path.Combine(root, "tools", "AEAssist4.JobFacts.Codegen", "FactsCodegen.cs"));
        Assert.Contains("RootMarker = \"AEAssist.ACR.sln\"", codegen, StringComparison.Ordinal);
        Assert.Contains("\"src\", \"AEAssist4.JobPack.Bard\", \"Generated\", \"Facts.g.cs\"", codegen, StringComparison.Ordinal);
        Assert.DoesNotContain("acr/src", codegen, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.CombatRoutine.JobFacts", codegen, StringComparison.Ordinal);

        var solution = File.ReadAllText(Path.Combine(root, "AEAssist.ACR.sln"));
        Assert.Contains("AEAssist4.JobFacts.Codegen.csproj", solution, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAiPlannerProjectIsPlannerOnly()
    {
        var directory = Path.Combine(RepositoryRoot(), "src", "AEAssist4.CombatRoutine.Ai");
        Assert.False(File.Exists(Path.Combine(directory, "BardJobFacts.cs")));
        Assert.False(File.Exists(Path.Combine(directory, "MachinistJobFacts.cs")));
        Assert.False(File.Exists(Path.Combine(directory, "Generated", "Facts.g.cs")));

        var project = File.ReadAllText(Path.Combine(directory, "AEAssist4.CombatRoutine.Ai.csproj"));
        Assert.DoesNotContain("<Compile Include", project, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR", project, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.CombatRoutine.JobFacts", project, StringComparison.Ordinal);
        // 规划内核随包发布，但程序集名不能用短名 `Ai`：包目录里的入口是 `<文件夹>.dll`，
        // 名为 `Ai` 的文件夹会在大小写不敏感的文件系统上与 `Ai.dll` 撞成同一个文件。
        Assert.Contains("<AssemblyName>AEAssist4.CombatRoutine.Ai</AssemblyName>", project, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePackageIsNamedAfterItsAcrFolderAndTakesTheHostAssembliesUncopied()
    {
        var root = RepositoryRoot();
        var bard = File.ReadAllText(Path.Combine(root, "src", "AEAssist.ACR.BardAI", "AEAssist.ACR.BardAI.csproj"));
        // 宿主按 `<文件夹名>/<文件夹名>.dll` 加载入口程序集：产物必须是 Output/<配置>/ACR/BardAI/BardAI.dll。
        Assert.Contains("<AssemblyName>BardAI</AssemblyName>", bard, StringComparison.Ordinal);
        Assert.Contains("$(AcrOutputDir)BardAI", bard, StringComparison.Ordinal);
        Assert.DoesNotContain("<Compile Include", bard, StringComparison.Ordinal);
        // 宿主对象走 ProjectReference（单仓形态），且不复制——运行期由宿主默认 ALC 提供同一份类型身份。
        Assert.Contains(@"..\..\..\src\AEAssist4.CombatRoutine.Contracts\AEAssist4.CombatRoutine.Contracts.csproj", bard, StringComparison.Ordinal);
        // 职业事实归职业包：事实与包并列发布在同一个 ACR 目录，不复制、也不再引宿主的事实工程。
        Assert.Contains(@"..\AEAssist4.JobPack.Bard\AEAssist4.JobPack.Bard.csproj", bard, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.CombatRoutine.JobFacts", bard, StringComparison.Ordinal);
        Assert.Contains("Private=\"false\"", bard, StringComparison.Ordinal);

        var machinist = File.ReadAllText(Path.Combine(root, "src", "AEAssist.ACR.MachinistAI", "AEAssist.ACR.MachinistAI.csproj"));
        Assert.Contains("<AssemblyName>MachinistAI</AssemblyName>", machinist, StringComparison.Ordinal);
        Assert.Contains("$(AcrOutputDir)MachinistAI", machinist, StringComparison.Ordinal);
        Assert.DoesNotContain("<Compile Include", machinist, StringComparison.Ordinal);
        Assert.Contains(@"..\..\..\src\AEAssist4.CombatRoutine.Contracts\AEAssist4.CombatRoutine.Contracts.csproj", machinist, StringComparison.Ordinal);
        Assert.Contains(@"..\AEAssist4.JobPack.Machinist\AEAssist4.JobPack.Machinist.csproj", machinist, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.CombatRoutine.JobFacts", machinist, StringComparison.Ordinal);
        Assert.Contains("Private=\"false\"", machinist, StringComparison.Ordinal);
    }

    [Fact]
    public void NoAcrProjectTakesHostAssembliesAsHintPathDlls()
    {
        // 单仓形态统一走 ProjectReference：宿主工程一旦重新变成"引用 dll"（`<Reference>` + `HintPath`）
        // 或跨目录 `<Compile Include>` 拿宿主源码，ACR 就不再是只依赖宿主工程/产物的半边。
        foreach (var project in AcrProjects())
        {
            var lines = File.ReadAllLines(project);
            Assert.DoesNotContain(lines, line => line.Contains("<Reference", StringComparison.Ordinal)
                && line.Contains("AEAssist4", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, line => line.Contains("<Compile Include", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void NoHostProjectReferencesAnAcrProject()
    {
        // 方向反了就是宿主反向依赖 ACR：宿主先行构建、ACR 可整体抽出的前提会当场失效。
        // 只看 `<ProjectReference>` 的 include 路径——宿主工程注释里提到 `acr/src/` 是说明文字，不是依赖。
        //
        // 例外只有职业包数据面（`acr/src/AEAssist4.JobPack.*`）：它们是 ABI 驱动的纯数据程序集，
        // 宿主世界的模拟器/测试要用它们组装职业世界；`AEAssist.ACR.*`（生产者包）仍然一个都不许引用。
        var hostRoot = Path.GetDirectoryName(RepositoryRoot())!;
        var hostProjects = Directory.GetFiles(Path.Combine(hostRoot, "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(hostRoot, "test"), "*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(hostRoot, "tools"), "*.csproj", SearchOption.AllDirectories));

        foreach (var project in hostProjects)
        {
            var references = Regex.Matches(File.ReadAllText(project), @"<ProjectReference\s+Include=""([^""]*)""");
            Assert.DoesNotContain(references.Select(match => match.Groups[1].Value),
                path => (path.Contains("acr\\", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("acr/", StringComparison.OrdinalIgnoreCase))
                    && !path.Contains("AEAssist4.JobPack", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static string[] AcrProjects() =>
    [
        .. Directory.GetFiles(Path.Combine(RepositoryRoot(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(RepositoryRoot(), "tools"), "*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(RepositoryRoot(), "test"), "*.csproj", SearchOption.AllDirectories))
    ];

    private static string RepositoryRoot()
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
}
