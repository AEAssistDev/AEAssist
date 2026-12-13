using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Tests.Analyzers;
using AEAssist4.Framework.Lifecycle;
using Dalamud.Plugin;
using Microsoft.CodeAnalysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// Loader/Core 契约对齐测试：锁定 CoreBridge.EntrySignature 与 CoreEntry.Initialize、
// 以及 CoreBridge.SharedAssemblyPrefixes 与 CollectiblePluginLoadContextBase.HostRuntimeSharedPrefixes 的逐项一致性。
public sealed class LoaderCoreBridgeParityTests
{
    [Fact]
    public void CoreBridgeEntrySignaturesAndSharedPrefixesMatchCoreExactly()
    {
        var repoRoot = FindRepositoryRoot();
        var coreBridgePath = Path.Combine(repoRoot, "src", "AEAssist4.Loader", "CoreBridge.cs");
        var source = File.ReadAllText(coreBridgePath);

        var compilation = AnalyzerTestHarness.CreateCompilation(
            source,
            MetadataReference.CreateFromFile(typeof(IDalamudPluginInterface).Assembly.Location));

        using var peStream = new MemoryStream();
        var emitResult = compilation.Emit(peStream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));

        peStream.Position = 0;
        var alc = new AssemblyLoadContext("CoreBridgeParityTest", isCollectible: true);
        try
        {
            var assembly = alc.LoadFromStream(peStream);
            var bridgeType = assembly.GetType("AEAssist4.Loader.CoreBridge", throwOnError: true)!;

            var entrySignature = (Type[])bridgeType.GetField("EntrySignature", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!;
            var entrySignatureWithRoot = (Type[])bridgeType.GetField("EntrySignatureWithRuntimeRoot", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!;
            var entrySignatureWithVersion = (Type[])bridgeType.GetField("EntrySignatureWithReleaseVersion", BindingFlags.NonPublic | BindingFlags.Static)!
                .GetValue(null)!;
            var loaderSharedPrefixes = (string[])bridgeType.GetField("SharedAssemblyPrefixes", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!;

            var initNoRoot = typeof(CoreEntry).GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static, null, entrySignature, null);
            var initWithRoot = typeof(CoreEntry).GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static, null, entrySignatureWithRoot, null);

            var initWithVersion = typeof(CoreEntry).GetMethod("Initialize", entrySignatureWithVersion);
            Assert.NotNull(initWithVersion);
            Assert.Equal(typeof(IDisposable), initWithVersion.ReturnType);
            Assert.NotNull(initNoRoot);
            Assert.NotNull(initWithRoot);
            Assert.Equal(typeof(IDisposable), initNoRoot.ReturnType);
            Assert.Equal(typeof(IDisposable), initWithRoot.ReturnType);

            Assert.Equal(CollectiblePluginLoadContextBase.HostRuntimeSharedPrefixes, loaderSharedPrefixes);
        }
        finally
        {
            alc.Unload();
        }
    }

    [Fact]
    public void SharedAssemblyClassificationSharesSerilogExcludesCommonAndDropsPlaceholder()
    {
        Assert.True(CollectiblePluginLoadContextBase.IsSharedAssemblyName("Serilog"));
        Assert.True(CollectiblePluginLoadContextBase.IsSharedAssemblyName("Serilog.Sinks.File"));
        Assert.True(CollectiblePluginLoadContextBase.IsSharedAssemblyName("TerraFX.Interop.Windows"));
        Assert.False(CollectiblePluginLoadContextBase.IsSharedAssemblyName("Terrafx.Placeholder"));
        Assert.False(PackageAssemblyLoadContext.IsSharedAssemblyName("AEAssist4.ACR.Common"));
        Assert.True(PackageAssemblyLoadContext.IsSharedAssemblyName("AEAssist4.Jobs"));
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AEAssist4.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing AEAssist4.sln.");
    }
}
