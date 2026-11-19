using System.IO;
using AEAssist4.Framework;
using AEAssist4.HostTestKit;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热重载会重新扫一遍 ACR 目录（`RotationManager.ReloadAll` → `JobPackCatalog.Refresh`）。这里钉住两件事：
// 重扫不会把已注册的包弄丢，也不会因为"同一个程序集身份装第二遍"而抛异常；文件字节换了但 ALC 仍给回
// 旧实例时，必须留一条"重启才生效"的告警，不能静默按旧契约跑。
//
// 归 `JobPackRegistryCollection`：这里铺的是 HostTestKit 整个程序集，扫到的 `IJobPack` 会全部
// 进进程级注册表（含占着 Bard 的 `GaugeBoundsJobPack`），与 `JobGaugeMappingTests` 并行时会赛跑。
[Collection(JobPackRegistryCollection.Name)]
public sealed class JobPackCatalogTests
{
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
}
