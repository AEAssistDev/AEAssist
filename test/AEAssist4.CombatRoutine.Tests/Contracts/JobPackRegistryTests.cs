using System.IO;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework;
using AEAssist4.HostTestKit;
using AEAssist4.JobPack;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 职业包注册表的替换语义：热重载要重扫包，靠的就是"同 JobId 后注册的胜出"。
// 这里的包用 `HostTestKit` 的合成实现，只钉注册表与目录扫描这两层，不碰真实职业内容。
// 归 `JobPackRegistryCollection`：写的是进程级注册表，与 `JobGaugeMappingTests` 的按职业遍历并行会赛跑。
[Collection(JobPackRegistryCollection.Name)]
public sealed class JobPackRegistryTests : IDisposable
{
    // 注册表是进程级的：测完必须复位，否则后面创建的 `SimulatedCombatWorld` 会拿着这里的包回答量谱。
    public void Dispose() => JobPackRegistry.Clear();

    // 合成包：只换身份（Job / GaugeKind / Id），世界与读数面都取 HostTestKit 的最小实现。
    private sealed class SyntheticPack(JobId job, JobGaugeKind kind, string id) : IJobPack
    {
        public string Id => id;

        public JobId Job => job;

        public JobGaugeKind GaugeKind => kind;

        public string FactsHash => string.Empty;

        public IJobWorld World { get; } = new TestJobWorld();

        public IJobClient Client { get; } = new TestJobClient();
    }

    // 热重载换了入口 dll 却留下旧包时，两边的事实哈希与量谱字段名会对不上；这条钉住重扫之后
    // `For(job)` 与 `ForGauge(kind)` 都给新包——`JobPackRegistry.Register` 是 last-wins，重扫不需要先清表。
    [Fact]
    public void RegisteringASecondPackForTheSameJobReplacesTheFirst()
    {
        var first = new SyntheticPack(JobId.Viper, JobGaugeKind.Viper, "viper-old");
        var second = new SyntheticPack(JobId.Viper, JobGaugeKind.Viper, "viper-new");

        JobPackRegistry.Register(first);
        Assert.Same(first, JobPackRegistry.For(JobId.Viper));

        JobPackRegistry.Register(second);

        Assert.Same(second, JobPackRegistry.For(JobId.Viper));
        Assert.Same(second, JobPackRegistry.ForGauge(JobGaugeKind.Viper));
    }

    // `Refresh` 就是第二遍扫描：目录不存在时只报警告，不动已经注册的包（不能顺手清表）。
    [Fact]
    public void RefreshOfAMissingDirectoryKeepsRegisteredPacks()
    {
        var pack = new SyntheticPack(JobId.Viper, JobGaugeKind.Viper, "viper-kept");
        JobPackRegistry.Register(pack);
        var missing = Path.Combine(Path.GetTempPath(), "ae4-jobpack-missing-" + Guid.NewGuid().ToString("N"));
        var warnings = new List<string>();

        var registered = JobPackCatalog.Refresh(missing, warnings.Add);

        Assert.Equal(0, registered);
        Assert.Single(warnings);
        Assert.Contains("ACR directory not found", warnings[0], StringComparison.Ordinal);
        Assert.Same(pack, JobPackRegistry.For(JobId.Viper));
    }
}
