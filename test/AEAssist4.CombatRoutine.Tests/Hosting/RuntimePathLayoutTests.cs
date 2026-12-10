using AEAssist4.Framework;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 运行时路径布局解析：验证开发布局、云端托管运行时布局、全新真机布局与旧布局兜底的路径分离。
public sealed class RuntimePathLayoutTests
{
    [Fact]
    public void DevLayoutResolvesCoreAndResourcesUnderPluginDirAndSiblingAcrAndLog()
    {
        using var root = new TemporaryDirectory();
        var pluginDir = Path.Combine(root.Path, "Release", "AEAssist4");
        var coreDir = Path.Combine(pluginDir, "Core");
        var coreResources = Path.Combine(coreDir, "Resources");
        Directory.CreateDirectory(coreResources);

        var configDir = Path.Combine(root.Path, "pluginConfigs", "AEAssist4");
        var layout = RuntimePathLayout.Resolve(explicitRuntimeRoot: null, pluginDir, configDir);

        Assert.Equal(pluginDir, layout.RuntimeRoot);
        Assert.Equal(coreDir, layout.CoreDirectory);
        Assert.Equal(coreResources, layout.ResourcesDirectory);
        Assert.Equal(Path.Combine(root.Path, "Release", "ACR"), layout.AcrRootDirectory);
        Assert.Equal(Path.Combine(root.Path, "Release", "Log", "AEAssist4"), layout.LogDirectory);
    }

    [Fact]
    public void OssManagedRuntimeLayoutKeepsReadOnlyAssetsTogetherAndLogsInConfigDirectory()
    {
        using var root = new TemporaryDirectory();
        var configDir = Path.Combine(root.Path, "pluginConfigs", "AEAssist4");
        var runtimeRoot = Path.Combine(configDir, "Runtime");
        var coreDir = Path.Combine(runtimeRoot, "Core");
        var resourcesDir = Path.Combine(runtimeRoot, "Resources");
        var acrDir = Path.Combine(runtimeRoot, "ACR");
        Directory.CreateDirectory(coreDir);
        Directory.CreateDirectory(resourcesDir);
        Directory.CreateDirectory(acrDir);

        var loaderDir = Path.Combine(root.Path, "installedPlugins", "AEAssist4", "0.0.0.1");
        var layout = RuntimePathLayout.Resolve(runtimeRoot, loaderDir, configDir);

        Assert.Equal(runtimeRoot, layout.RuntimeRoot);
        Assert.Equal(coreDir, layout.CoreDirectory);
        Assert.Equal(resourcesDir, layout.ResourcesDirectory);
        Assert.Equal(acrDir, layout.AcrRootDirectory);
        Assert.Equal(Path.Combine(configDir, "Log"), layout.LogDirectory);
    }

    [Fact]
    public void FreshProdLayoutDoesNotEscapeIntoInstalledPluginsParentWhenAcrDoesNotExist()
    {
        using var root = new TemporaryDirectory();
        var loaderDir = Path.Combine(root.Path, "installedPlugins", "AEAssist4", "0.0.0.1");
        var coreDir = Path.Combine(loaderDir, "Core");
        Directory.CreateDirectory(coreDir);
        var configDir = Path.Combine(root.Path, "pluginConfigs", "AEAssist4");

        var layout = RuntimePathLayout.Resolve(explicitRuntimeRoot: null, loaderDir, configDir);

        Assert.Equal(Path.Combine(loaderDir, "ACR"), layout.AcrRootDirectory);
        Assert.Equal(Path.Combine(configDir, "Log"), layout.LogDirectory);
    }

    [Fact]
    public void LegacyProdLayoutFallsBackToGrandParentAcrOnlyWhenItAlreadyExists()
    {
        using var root = new TemporaryDirectory();
        var loaderDir = Path.Combine(root.Path, "installedPlugins", "AEAssist4", "0.0.0.1");
        var legacyAcr = Path.Combine(root.Path, "installedPlugins", "ACR");
        Directory.CreateDirectory(loaderDir);
        Directory.CreateDirectory(legacyAcr);

        var resolved = RuntimePathLayout.ResolveAcrRootDirectory(loaderDir);

        Assert.Equal(legacyAcr, resolved);
    }

    [Fact]
    public void ResolveCoreAssemblyFilePathPrefersCoreSubdirOverLegacySubdir()
    {
        using var root = new TemporaryDirectory();
        var baseDir = Path.Combine(root.Path, "AEAssist4");
        var legacyCore = Path.Combine(baseDir, "AEAssist4", "AEAssist4.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(legacyCore)!);
        File.WriteAllBytes(legacyCore, []);

        Assert.Equal(legacyCore, RuntimePathLayout.ResolveCoreAssemblyFilePath(baseDir, loaderLocation: null));

        var newCore = Path.Combine(baseDir, "Core", "AEAssist4.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(newCore)!);
        File.WriteAllBytes(newCore, []);

        Assert.Equal(newCore, RuntimePathLayout.ResolveCoreAssemblyFilePath(baseDir, loaderLocation: null));
    }
}
