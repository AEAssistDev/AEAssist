using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework;
using AEAssist4.HostTestKit;
using AEAssist4.JobPack;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 职业包目录装载器与可回收 ALC 生命周期测试：
// 验证扫描注册、重写文件热重载新字节、旧代次 JobPackAssemblyLoadContext 卸载回收，
// 以及异常包/空包/量谱不自洽包的降级与告警行为。
//
// 归 `JobPackRegistryCollection`：这里铺的是 HostTestKit 整个程序集，扫到的 `IJobPack` 会全部
// 进进程级注册表（含占着 Bard 的 `GaugeBoundsJobPack`），与 `JobGaugeMappingTests` 并行时会赛跑。
[Collection(JobPackRegistryCollection.Name)]
public sealed class JobPackCatalogTests : IDisposable
{
    public void Dispose() => JobPackRegistry.Clear();

    [Fact]
    public void RescanningAnUnchangedDirectoryRegistersThePackAgainWithoutWarnings()
    {
        using var root = new TemporaryDirectory();
        var directory = Directory.CreateDirectory(Path.Combine(root.Path, "Probe"));
        var packPath = Path.Combine(directory.FullName, "Probe.jobpack.dll");
        File.Copy(typeof(TestJobPack).Assembly.Location, packPath, overwrite: true);
        try
        {
            var firstWarnings = new List<string>();
            var first = JobPackCatalog.RegisterFromDirectory(root.Path, firstWarnings.Add);
            var secondWarnings = new List<string>();
            var second = JobPackCatalog.Refresh(root.Path, secondWarnings.Add);

            Assert.True(first > 0);
            Assert.Equal(first, second);
            Assert.Empty(firstWarnings);
            Assert.Empty(secondWarnings);
        }
        finally
        {
            JobPackCatalog.UnloadDirectory(root.Path);
        }
    }

    // 职业包进入独立可回收 ALC 后，磁盘字节更新并触发 Refresh 必须加载出全新程序集实例，
    // 不再报"需要重启"，且旧代次 JobPackAssemblyLoadContext 能被 GC 完整回收。
    [Fact]
    public void RescanningARewrittenPackFileLoadsFreshBytesAndCollectsPreviousContext()
    {
        using var root = new TemporaryDirectory();
        try
        {
            var previousContext = RegisterRewriteAndRefresh(root.Path);
            CollectUntilUnloaded(previousContext);

            Assert.False(previousContext.IsAlive, "旧代次 JobPackAssemblyLoadContext 在热重载后未被 GC 回收");
        }
        finally
        {
            JobPackCatalog.UnloadDirectory(root.Path);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RegisterRewriteAndRefresh(string rootPath)
    {
        var directory = Directory.CreateDirectory(Path.Combine(rootPath, "Probe"));
        var packPath = Path.Combine(directory.FullName, "Probe.jobpack.dll");
        File.Copy(typeof(TestJobPack).Assembly.Location, packPath, overwrite: true);

        var warnings = new List<string>();
        Assert.True(JobPackCatalog.RegisterFromDirectory(rootPath, warnings.Add) > 0);
        Assert.Empty(warnings);

        var firstPack = JobPackRegistry.For(JobId.Pugilist);
        Assert.NotNull(firstPack);
        var firstAssembly = firstPack.GetType().Assembly;
        var firstContext = Assert.IsType<JobPackAssemblyLoadContext>(AssemblyLoadContext.GetLoadContext(firstAssembly));
        Assert.True(firstContext.IsCollectible);
        var previousWeak = new WeakReference(firstContext);

        // 重写磁盘字节后热刷新：应得到新代次程序集实例且无告警。
        File.WriteAllBytes(packPath, File.ReadAllBytes(packPath));
        File.SetLastWriteTimeUtc(packPath, DateTime.UtcNow.AddMinutes(1));
        firstPack = null;
        firstContext = null;

        var refreshed = JobPackCatalog.Refresh(rootPath, warnings.Add);

        Assert.True(refreshed > 0);
        Assert.Empty(warnings);
        var secondPack = JobPackRegistry.For(JobId.Pugilist);
        Assert.NotNull(secondPack);
        Assert.False(ReferenceEquals(firstAssembly, secondPack.GetType().Assembly));
        return previousWeak;
    }

    [Fact]
    public void UnloadingFolderUnregistersPackAndCollectsContext()
    {
        using var root = new TemporaryDirectory();
        var unloadedContext = LoadAndUnloadFolder(root.Path);

        CollectUntilUnloaded(unloadedContext);

        Assert.Null(JobPackRegistry.For(JobId.Pugilist));
        Assert.False(unloadedContext.IsAlive, "已卸载职业包的 JobPackAssemblyLoadContext 未被 GC 回收");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadAndUnloadFolder(string rootPath)
    {
        var directory = Directory.CreateDirectory(Path.Combine(rootPath, "Probe"));
        var packPath = Path.Combine(directory.FullName, "Probe.jobpack.dll");
        File.Copy(typeof(TestJobPack).Assembly.Location, packPath, overwrite: true);

        var warnings = new List<string>();
        Assert.True(JobPackCatalog.RegisterFolder(directory.FullName, warnings.Add) > 0);
        Assert.Empty(warnings);
        Assert.NotNull(JobPackRegistry.For(JobId.Pugilist));

        var weak = Assert.IsType<WeakReference>(JobPackCatalog.CaptureLoadedContextWeakReference(directory.FullName));
        Assert.True(JobPackCatalog.UnloadFolder(directory.FullName));
        return weak;
    }

    // 包自称诗人、造出来的却是僧量谱：`JobPackRegistry` 会按两个键各写一把，其中一个被静默劫持。
    // 装载期就要拦下来并说清"自称什么、实际造出什么"。
    [Fact]
    public void APackWhoseGaugeKindContradictsItsModelIsSkipped()
    {
        var pack = new MismatchedGaugePack();
        var warnings = new List<string>();

        Assert.False(JobPackCatalog.TryRegister(pack, "Probe.jobpack.dll", warnings.Add));

        var warning = Assert.Single(warnings);
        Assert.Contains("declares gauge=Bard", warning, StringComparison.Ordinal);
        Assert.Contains("Monk", warning, StringComparison.Ordinal);
        Assert.Contains("skipped", warning, StringComparison.Ordinal);
        Assert.NotSame(pack, JobPackRegistry.ForGauge(JobGaugeKind.Bard));
    }

    // 坏包（不是托管程序集）只让这个包缺席，不抛到调用方。
    [Fact]
    public void ABrokenPackFileIsReportedAndDoesNotThrow()
    {
        using var root = new TemporaryDirectory();
        var directory = Directory.CreateDirectory(Path.Combine(root.Path, "Broken"));
        File.WriteAllBytes(Path.Combine(directory.FullName, "Broken.jobpack.dll"), [0x00, 0x01, 0x02, 0x03]);

        var warnings = new List<string>();

        var registered = JobPackCatalog.RegisterFromDirectory(root.Path, warnings.Add);

        Assert.Equal(0, registered);
        var warning = Assert.Single(warnings);
        Assert.Contains("Failed to load job pack", warning, StringComparison.Ordinal);
    }

    // 程序集能装、但里面没有 `IJobPack` 实现：最常见的成因是契约程序集跨 ALC 出现两份，
    // 必须留告警，否则表现为"目录里有包但职业永远缺席"。这里用契约程序集自己的副本当输入。
    [Fact]
    public void AnAssemblyWithoutAnyJobPackIsReported()
    {
        using var root = new TemporaryDirectory();
        var directory = Directory.CreateDirectory(Path.Combine(root.Path, "Empty"));
        File.Copy(typeof(IJobPack).Assembly.Location, Path.Combine(directory.FullName, "Empty.jobpack.dll"), overwrite: true);

        var warnings = new List<string>();

        var registered = JobPackCatalog.RegisterFromDirectory(root.Path, warnings.Add);

        Assert.Equal(0, registered);
        var warning = Assert.Single(warnings);
        Assert.Contains("declares no IJobPack implementation", warning, StringComparison.Ordinal);
    }

    private static void CollectUntilUnloaded(WeakReference weak)
    {
        var retries = int.TryParse(Environment.GetEnvironmentVariable("AEASSIST_UNLOAD_GC_RETRIES"), out var configured)
            ? configured
            : 10;
        for (var attempt = 0; weak.IsAlive && attempt < retries; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    // 合成的不自洽包：身份说诗人，世界却是 HostTestKit 的默认实现（造 Monk 模型）。
    private sealed class MismatchedGaugePack : IJobPack
    {
        public string Id => "mismatched";

        public JobId Job => JobId.Bard;

        public JobGaugeKind GaugeKind => JobGaugeKind.Bard;

        public string FactsHash => string.Empty;

        public IJobWorld World { get; } = new TestJobWorld();

        public IJobClient Client { get; } = new TestJobClient();
    }
}
