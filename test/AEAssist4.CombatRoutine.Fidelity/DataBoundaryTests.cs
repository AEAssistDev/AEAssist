using System.Text.RegularExpressions;
using AEAssist4.CombatRoutine.DataPipeline;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 硬边界：数据管道只能引用 BCL。它一旦引用世界或包，facts / 轴的推导就会拿"我们自己的模型"
/// 当证据（循环论证，见 `docs/ai-acr/target-architecture.md` 的两条边界）。
/// 两条断言互补：程序集引用表 ⊆ BCL 白名单；csproj 源码里没有 ProjectReference、没有指向自己目录外的
/// `Compile Include`（未使用引用与链接源码都绕不过第二道）。
/// </summary>
public sealed class DataBoundaryTests
{
    /// <summary>BCL 白名单：`System.*` / `System.Private.CoreLib` / `netstandard` / `mscorlib` / `Microsoft.Win32.*`。</summary>
    private static bool IsBcl(string name) =>
        string.Equals(name, "System.Private.CoreLib", StringComparison.Ordinal)
        || string.Equals(name, "netstandard", StringComparison.Ordinal)
        || string.Equals(name, "mscorlib", StringComparison.Ordinal)
        || name.StartsWith("System.", StringComparison.Ordinal)
        || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal);

    /// <summary>Data 的引用程序集必须全部落在 BCL 白名单里（黑名单之外的新程序集也会红）。</summary>
    [Fact]
    public void TheDataAssemblyReferencesOnlyTheBcl()
    {
        var references = typeof(Program).Assembly.GetReferencedAssemblies();
        for (var index = 0; index < references.Length; index++)
        {
            var name = references[index].Name ?? string.Empty;
            Assert.True(IsBcl(name), $"AEAssist4.CombatRoutine.DataPipeline references non-BCL assembly '{name}'.");
        }
    }

    /// <summary>这只 `Program` 是公开入口：边界测试能反射它，而不是靠反射字符串找类型。</summary>
    [Fact]
    public void TheDataEntryPointIsPublic()
    {
        Assert.True(typeof(Program).IsPublic);
        Assert.Equal("AEAssist4.CombatRoutine.DataPipeline", typeof(Program).Assembly.GetName().Name);
    }

    /// <summary>csproj 源码层：没有 ProjectReference；`Compile Include` 只能指向自己目录内。</summary>
    [Fact]
    public void TheDataProjectHasNoProjectReferencesOrExternalCompileIncludes()
    {
        var projectDirectory = Path.Combine(RepositoryRoot(), "tools", "AEAssist4.CombatRoutine.DataPipeline");
        var projectPath = Path.Combine(projectDirectory, "AEAssist4.CombatRoutine.DataPipeline.csproj");
        Assert.True(File.Exists(projectPath), $"project file not found: {projectPath}");

        var text = File.ReadAllText(projectPath);
        Assert.DoesNotContain("ProjectReference", text, StringComparison.Ordinal);

        var includes = Regex.Matches(text, "<Compile\\s+Include=\"(?<path>[^\"]+)\"", RegexOptions.CultureInvariant);
        for (var index = 0; index < includes.Count; index++)
        {
            var include = includes[index].Groups["path"].Value;
            var resolved = Path.GetFullPath(Path.Combine(projectDirectory, include));
            var prefix = projectDirectory + Path.DirectorySeparatorChar;
            Assert.True(
                resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase),
                $"Data links source from outside its own directory: {include}");
        }
    }

    /// <summary>从测试输出目录向上找 `AEAssist4.sln`；找不到就让测试失败（别静默跳过边界检查）。</summary>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("AEAssist4.sln was not found above the test output directory.");
    }
}
