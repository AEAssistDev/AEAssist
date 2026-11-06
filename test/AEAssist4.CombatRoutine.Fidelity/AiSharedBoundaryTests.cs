using System;
using System.IO;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 钉住 AI 公共 dll 的部署边界：规划内核是一个独立工程，由宿主发布并共享给 ACR 包；
/// 包仍然只有一个 DLL，不通过 <c>Compile Include</c> 链接外部源码。
/// </summary>
public sealed class AiSharedBoundaryTests
{
    [Fact]
    public void TheOldSharedSourceTreeIsGone()
    {
        var root = RepositoryRoot();
        Assert.False(Directory.Exists(Path.Combine(root, "src", "AEAssist.ACR.Shared")));
    }

    [Fact]
    public void TheAiPlannerProjectOwnsItsSources()
    {
        var root = RepositoryRoot();
        var project = File.ReadAllText(Path.Combine(root, "src", "AEAssist4.CombatRoutine.Ai", "AEAssist4.CombatRoutine.Ai.csproj"));
        Assert.DoesNotContain("<Compile Include", project, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR.BardAI", project, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePackageStaysASingleDllAndTakesTheHostSharedAi()
    {
        var root = RepositoryRoot();
        var project = File.ReadAllText(Path.Combine(root, "src", "AEAssist.ACR.BardAI", "AEAssist.ACR.BardAI.csproj"));
        Assert.DoesNotContain("<Compile Include", project, StringComparison.Ordinal);
        Assert.Contains("AEAssist4.CombatRoutine.Ai.csproj\" Private=\"false\"", project, StringComparison.Ordinal);
        Assert.Contains("AEAssist4.CombatRoutine.Contracts.csproj\" Private=\"false\"", project, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHostPublishesAndSharesTheAiPlanner()
    {
        var root = RepositoryRoot();
        var core = File.ReadAllText(Path.Combine(root, "src", "AEAssist4", "AEAssist4.csproj"));
        Assert.Contains("AEAssist4.CombatRoutine.Ai.csproj", core, StringComparison.Ordinal);
        Assert.DoesNotContain("AEAssist.ACR", core, StringComparison.Ordinal);

        var loadContext = File.ReadAllText(Path.Combine(root, "src", "AEAssist4", "Modules", "CombatRoutine", "Rotation", "PackageAssemblyLoadContext.cs"));
        Assert.Contains("typeof(PlannerState).Assembly", loadContext, StringComparison.Ordinal);

        var simulation = File.ReadAllText(Path.Combine(root, "test", "AEAssist4.Simulation", "AEAssist4.Simulation.csproj"));
        Assert.Contains("AEAssist4.CombatRoutine.Ai.csproj", simulation, StringComparison.Ordinal);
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
