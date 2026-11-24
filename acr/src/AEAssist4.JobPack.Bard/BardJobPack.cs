using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Bard;

// 诗人职业包：身份、量谱种类、事实哈希与世界侧/真机侧两个读取面。宿主只经 IJobPack 认包。
public sealed class BardJobPack : IJobPack
{
    /// <summary>包 id：稳定、可持久化，与程序集名不必相同。</summary>
    public string Id => "bard";

    public JobId Job => JobId.Bard;

    public JobGaugeKind GaugeKind => JobGaugeKind.Bard;

    /// <summary>职业事实哈希，取自本包生成产物；宿主据此判断动作表与事实是否同源。</summary>
    public string FactsHash => GeneratedFacts.FactsHash;

    /// <summary>同 <see cref="FactsHash"/> 的编译期常量形态，供常量上下文比较。</summary>
    public const string FactsHashValue = GeneratedFacts.FactsHash;

    /// <summary>模拟世界的数据面。</summary>
    public IJobWorld World { get; } = new BardJobWorld();

    /// <summary>真机侧的读数面。</summary>
    public IJobClient Client { get; } = new BardJobClient();
}
