using AEAssist4.Framework;
using AEAssist4.Loader.Updater;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Loader;

// Loader 与 Core 的运行目录解析必须逐项一致；Loader 不能引用 Core，只能靠这组测试锁定规则。
public sealed class RuntimeLayoutParityTests
{
    [Fact]
    public void FreshRootLayoutMatchesCore()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        Directory.CreateDirectory(Path.Combine(root, "Core"));
        Directory.CreateDirectory(Path.Combine(root, "Resources"));
        Directory.CreateDirectory(Path.Combine(root, "ACR"));
        Directory.CreateDirectory(Path.Combine(root, "TimelineSkills"));

        AssertMatchesCore(root);
    }

    [Fact]
    public void LegacyCoreResourcesLayoutMatchesCore()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        Directory.CreateDirectory(Path.Combine(root, "Core", "Resources"));

        AssertMatchesCore(root);
    }

    [Fact]
    public void LegacyCoreDirectoryLayoutMatchesCore()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        Directory.CreateDirectory(Path.Combine(root, "AEAssist4"));

        AssertMatchesCore(root);
    }

    [Fact]
    public void BuildConfigurationSiblingLayoutMatchesCore()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "Release", "AEAssist4");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(temp.Path, "Release", "ACR"));
        Directory.CreateDirectory(Path.Combine(temp.Path, "Release", "TimelineSkills"));

        AssertMatchesCore(root);
    }

    [Fact]
    public void EmptyRootUsesCanonicalCoreDirectoryLikeCore()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        Directory.CreateDirectory(root);

        AssertMatchesCore(root);

        var layout = RuntimeLayout.ResolveForRoot(root);
        Assert.Equal(
            Normalize(Path.Combine(root, "Core")),
            Normalize(layout.CoreDirectory));
        Assert.False(RuntimeLayout.HasInstalledCore(root));
    }

    [Fact]
    public void FlatLegacyLayoutMatchesCore()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "AEAssist4.dll"), "core");

        AssertMatchesCore(root);

        var layout = RuntimeLayout.ResolveForRoot(root);
        Assert.Equal(Normalize(Path.Combine(root, "Core")), Normalize(layout.CoreDirectory));
        Assert.True(RuntimeLayout.HasInstalledCore(root));
    }

    [Fact]
    public void InstalledCoreLayoutIsRecognized()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "AEAssist4");
        Directory.CreateDirectory(Path.Combine(root, "Core"));
        File.WriteAllText(Path.Combine(root, "Core", "AEAssist4.dll"), "core");

        Assert.True(RuntimeLayout.HasInstalledCore(root));
        Assert.Equal(
            Normalize(Path.Combine(root, "Core")),
            Normalize(RuntimeLayout.ResolveForRoot(root).CoreDirectory));
    }

    [Fact]
    public void LoaderPrefersConfiguredManagedRuntimeRootWhenLoaderHasNoCore()
    {
        using var temp = new TemporaryDirectory();
        var loaderDir = Path.Combine(temp.Path, "plugins", "AEAssist4");
        var configDir = Path.Combine(temp.Path, "config");
        Directory.CreateDirectory(loaderDir);
        Directory.CreateDirectory(Path.Combine(configDir, "Runtime", "Core"));
        File.WriteAllText(Path.Combine(configDir, "Runtime", "Core", "AEAssist4.dll"), "core");

        var layout = RuntimeLayout.Resolve(loaderDir, configDir);

        Assert.Equal(Path.GetFullPath(Path.Combine(configDir, "Runtime")), layout.RuntimeRoot);
    }

    private static void AssertMatchesCore(string runtimeRoot)
    {
        var core = RuntimePathLayout.Resolve(runtimeRoot, runtimeRoot, null);
        var loader = RuntimeLayout.Resolve(runtimeRoot, null, runtimeRoot);

        Assert.Equal(Normalize(core.RuntimeRoot), loader.RuntimeRoot);
        Assert.Equal(Normalize(core.CoreDirectory), loader.CoreDirectory);
        Assert.Equal(Normalize(core.ResourcesDirectory), loader.ResourcesDirectory);
        Assert.Equal(Normalize(core.AcrRootDirectory), loader.AcrRootDirectory);
        Assert.Equal(Normalize(core.TimelineSkillsDirectory), loader.TimelineSkillsDirectory);
        Assert.Equal(Normalize(core.TimelinesDirectory), loader.TimelinesDirectory);
        Assert.Equal(Normalize(core.DutiesDirectory), loader.DutiesDirectory);
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
