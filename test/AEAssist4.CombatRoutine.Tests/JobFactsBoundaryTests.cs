using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 钉住宿主侧的引用边界：职业事实（<c>JobFacts</c>）随宿主发布并被包共享，世界不再读它；
/// 规划内核（<c>Ai</c>）不在宿主树里；宿主工程不引用任何 ACR 源码。
/// ACR 那半边的对应断言在 <c>acr/test/AEAssist4.CombatRoutine.Fidelity/AiSharedBoundaryTests.cs</c>。
/// </summary>
public sealed class JobFactsBoundaryTests
{
    [Fact]
    public void TheHostJobFactsProjectOwnsTheJobFacts()
    {
        var root = RepositoryRoot();
        var directory = Path.Combine(root, "src", "AEAssist4.CombatRoutine.JobFacts");
        var project = File.ReadAllText(Path.Combine(directory, "AEAssist4.CombatRoutine.JobFacts.csproj"));
        Assert.DoesNotContain("<Compile Include", project, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR", project, StringComparison.Ordinal);

        Assert.True(File.Exists(Path.Combine(directory, "BardJobFacts.cs")));
        Assert.True(File.Exists(Path.Combine(directory, "MachinistJobFacts.cs")));
        Assert.True(File.Exists(Path.Combine(directory, "Generated", "Facts.g.cs")));

        var facts = File.ReadAllText(Path.Combine(directory, "BardJobFacts.cs"));
        Assert.Contains("namespace AEAssist4.CombatRoutine.JobFacts;", facts, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHostTakesJobFactsButNotThePlannerKernel()
    {
        var root = RepositoryRoot();
        var core = File.ReadAllText(Path.Combine(root, "src", "AEAssist4", "AEAssist4.csproj"));
        Assert.Contains("AEAssist4.CombatRoutine.JobFacts.csproj", core, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.CombatRoutine.Ai.csproj", core, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR", core, StringComparison.Ordinal);

        // 世界本身不认职业事实：职业内容由职业包经 `JobPack.Contracts` 注入。
        var simulation = File.ReadAllText(Path.Combine(root, "test", "AEAssist4.Simulation", "AEAssist4.Simulation.csproj"));
        Assert.DoesNotContain("AEAssist4.CombatRoutine.JobFacts.csproj", simulation, StringComparison.Ordinal);
        Assert.Contains("AEAssist4.JobPack.Contracts.csproj", simulation, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.CombatRoutine.Ai.csproj", simulation, StringComparison.Ordinal);

        var loadContext = File.ReadAllText(Path.Combine(root, "src", "AEAssist4", "Modules", "CombatRoutine", "Rotation", "PackageAssemblyLoadContext.cs"));
        Assert.DoesNotContain("typeof(PlannerState).Assembly", loadContext, StringComparison.Ordinal);
        Assert.Contains("\"AEAssist4\",", loadContext, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFactsCodegenWritesTheHostJobFactsSource()
    {
        var codegen = File.ReadAllText(Path.Combine(RepositoryRoot(), "tools", "AEAssist4.JobFacts.Codegen", "FactsCodegen.cs"));
        Assert.Contains("src/AEAssist4.CombatRoutine.JobFacts/Generated/Facts.g.cs", codegen, StringComparison.Ordinal);
    }

    // 宿主树（src/、test/、tools/）里任何一个 csproj 都不许把 `acr/` 的工程写成 ProjectReference：
    // 横跨两半的只有编译产物（对宿主 DLL 一律 Private=false），不是源码树。
    [Fact]
    public void NoHostProjectReferencesTheAcrTree()
    {
        var root = RepositoryRoot();
        var projects = new List<string>();
        foreach (var area in new[] { "src", "test", "tools" })
        {
            var directory = Path.Combine(root, area);
            if (Directory.Exists(directory))
                projects.AddRange(Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories));
        }

        Assert.NotEmpty(projects);
        foreach (var project in projects)
        {
            foreach (var line in File.ReadLines(project))
            {
                if (!line.Contains("<ProjectReference", StringComparison.Ordinal))
                    continue;
                Assert.DoesNotContain("acr\\", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("acr/", line, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // 模拟器曾经直接引用 ACR 的职业包源码；P2-a 之后它只能经 `JobPackCatalog` 从 ACR 目录装载
    // `<目录名>.jobpack.dll`——与生产宿主同一条路径，所以工程文件里不许再出现 `acr`。
    [Fact]
    public void TheSimulatorProjectDoesNotReferenceTheAcrTree()
    {
        var simulator = File.ReadAllText(
            Path.Combine(RepositoryRoot(), "test", "AEAssist4.Simulator", "AEAssist4.Simulator.csproj"));
        Assert.DoesNotContain("acr", simulator, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheHostSolutionHasNoAcrProjects()
    {
        var solution = File.ReadAllText(Path.Combine(RepositoryRoot(), "AEAssist4.sln"));
        Assert.DoesNotContain("AEAssist.ACR.BardAI", solution, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR.MachinistAI", solution, StringComparison.Ordinal);
        // 职业包 ABI 属于宿主，必须在宿主 sln 里；两个 jobpack 工程只属于 ACR 半边。
        Assert.Contains("AEAssist4.JobPack.Contracts.csproj", solution, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.JobPack.Bard", solution, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist4.JobPack.Machinist", solution, StringComparison.Ordinal);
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
