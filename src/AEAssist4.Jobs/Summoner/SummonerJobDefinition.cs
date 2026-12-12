using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Summoner;

/// <summary>注册召唤师的模拟事实、客户端量谱与日志探针。</summary>
public sealed class SummonerJobDefinition : IJobDefinition
{
    public string Id => "summoner";
    public JobId Job => JobId.Summoner;
    public JobGaugeKind GaugeKind => JobGaugeKind.Summoner;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="SummonerJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => SummonerJobFacts.FactsHash;

    public IJobWorld World { get; } = new SummonerJobWorld();
    public IJobClient Client { get; } = new SummonerJobClient();
}
