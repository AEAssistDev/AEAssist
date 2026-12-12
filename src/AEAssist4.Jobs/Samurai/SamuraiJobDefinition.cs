using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Samurai;

/// <summary>注册国服 7.58 武士的模拟事实、客户端量谱与日志探针。</summary>
public sealed class SamuraiJobDefinition : IJobDefinition
{
    public string Id => "samurai";
    public JobId Job => JobId.Samurai;
    public JobGaugeKind GaugeKind => JobGaugeKind.Samurai;
    public string FactsHash => SamuraiJobFacts.FactsHash;
    public IJobWorld World { get; } = new SamuraiJobWorld();
    public IJobClient Client { get; } = new SamuraiJobClient();
}
