using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Bard;

// 诗人职业包的最小面：身份、量谱种类、事实哈希，以及世界侧与真机侧的两个读取口。
// 宿主只经 `IJobPack` 认包，不认识 `BardJobFacts` / `BardGaugeModel` 这些具体类型。
public sealed class BardJobPack : IJobPack
{
    /// <summary>包 id：稳定、可持久化，与程序集名不必相同。</summary>
    public string Id => "bard";

    /// <summary>这个包负责的职业。</summary>
    public JobId Job => JobId.Bard;

    /// <summary>这个包的量谱种类。</summary>
    public JobGaugeKind GaugeKind => JobGaugeKind.Bard;

    /// <summary>职业事实哈希；取本包生成产物里的那一份，宿主据此判断表与事实是否同源。</summary>
    public string FactsHash => GeneratedFacts.FactsHash;

    /// <summary>同 <see cref="FactsHash"/> 的编译期常量形态：给需要在常量上下文里比较的调用方用。</summary>
    public const string FactsHashValue = GeneratedFacts.FactsHash;

    /// <summary>模拟世界的数据面。</summary>
    public IJobWorld World { get; } = new BardJobWorld();

    /// <summary>真机侧的读数面；P2 之前是过渡桩。</summary>
    public IJobClient Client { get; } = new BardJobClient();
}
