using System.IO;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework;
using AEAssist4.HostTestKit;
using AEAssist4.JobPack;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热重载会重新扫一遍 ACR 目录（`RotationManager.ReloadAll` → `JobPackCatalog.Refresh`）。这里钉住两件事：
// 重扫不会把已注册的包弄丢，也不会因为"同一个程序集身份装第二遍"而抛异常；文件字节换了但 ALC 仍给回
// 旧实例时，必须留一条"重启才生效"的告警，不能静默按旧契约跑。
//
// 归 `JobPackRegistryCollection`：这里铺的是 HostTestKit 整个程序集，扫到的 `IJobPack` 会全部
// 进进程级注册表（含占着 Bard 的 `GaugeBoundsJobPack`），与 `JobGaugeMappingTests` 并行时会赛跑。
// 扫完必须**复位**（`Dispose` 里 `Clear`）：注册表是进程级的，留着的包会让本进程里后面创建的
// `SimulatedCombatWorld` 拿到"别人的"量谱模型，绿灯就取决于执行顺序了。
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

        var firstWarnings = new List<string>();
        var first = JobPackCatalog.RegisterFromDirectory(root.Path, firstWarnings.Add);
        var secondWarnings = new List<string>();
        var second = JobPackCatalog.Refresh(root.Path, secondWarnings.Add);

        Assert.True(first > 0);
        Assert.Equal(first, second);
        Assert.Empty(firstWarnings);
        Assert.Empty(secondWarnings);
    }

    [Fact]
    public void RescanningARewrittenPackFileReportsThatTheNewBytesNeedARestart()
    {
        using var root = new TemporaryDirectory();
        var directory = Directory.CreateDirectory(Path.Combine(root.Path, "Probe"));
        var packPath = Path.Combine(directory.FullName, "Probe.jobpack.dll");
        File.Copy(typeof(TestJobPack).Assembly.Location, packPath, overwrite: true);

        var warnings = new List<string>();
        Assert.True(JobPackCatalog.RegisterFromDirectory(root.Path, warnings.Add) > 0);
        Assert.Empty(warnings);

        // 同一个程序集身份重装一遍拿到的是已加载的实例（运行期缓存），所以这里只要让文件戳变。
        File.WriteAllBytes(packPath, File.ReadAllBytes(packPath));
        File.SetLastWriteTimeUtc(packPath, DateTime.UtcNow.AddMinutes(1));

        var refreshed = JobPackCatalog.Refresh(root.Path, warnings.Add);

        Assert.True(refreshed > 0);
        var warning = Assert.Single(warnings);
        Assert.Contains("changed on disk", warning);
        Assert.Contains("restart to pick up the new bytes", warning);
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
