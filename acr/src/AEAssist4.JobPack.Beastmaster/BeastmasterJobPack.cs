using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Beastmaster;

/// <summary>注册驯兽师（BST）的模拟事实、客户端量谱与日志探针。</summary>
public sealed class BeastmasterJobPack : IJobPack
{
    public string Id => "beastmaster";
    public JobId Job => JobId.Beastmaster;
    public JobGaugeKind GaugeKind => JobGaugeKind.Beastmaster;
    public string FactsHash => BeastmasterJobFacts.FactsHash;
    public IJobWorld World { get; } = new BeastmasterJobWorld();
    public IJobClient Client { get; } = new BeastmasterJobClient();
}
