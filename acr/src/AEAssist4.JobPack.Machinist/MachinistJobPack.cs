using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Machinist;

// 机工职业包的最小面：身份、量谱种类、事实哈希，以及世界侧与真机侧的两个读取口。
// 宿主只经 `IJobPack` 认包，不认识 `MachinistJobFacts` / `MachinistGaugeModel` 这些具体类型。
public sealed class MachinistJobPack : IJobPack
{
    /// <summary>包 id：稳定、可持久化，与程序集名不必相同。</summary>
    public string Id => "machinist";

    /// <summary>这个包负责的职业。</summary>
    public JobId Job => JobId.Machinist;

    /// <summary>这个包的量谱种类。</summary>
    public JobGaugeKind GaugeKind => JobGaugeKind.Machinist;

    /// <summary>职业事实哈希；机工事实是手写的，hash 由 <see cref="MachinistJobFacts.ComputeFactsHash"/> 对字面量算出。</summary>
    public string FactsHash => MachinistJobFacts.FactsHash;

    /// <summary>模拟世界的数据面。</summary>
    public IJobWorld World { get; } = new MachinistJobWorld();

    /// <summary>真机侧的读数面；P2 之前是过渡桩。</summary>
    public IJobClient Client { get; } = new MachinistJobClient();
}
