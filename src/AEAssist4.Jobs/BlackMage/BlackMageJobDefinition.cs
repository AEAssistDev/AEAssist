using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.BlackMage;

/// <summary>注册黑魔法师的模拟事实、客户端量谱与日志探针。</summary>
public sealed class BlackMageJobDefinition : IJobDefinition
{
    public string Id => "blackmage";
    public JobId Job => JobId.BlackMage;
    public JobGaugeKind GaugeKind => JobGaugeKind.BlackMage;
    public string FactsHash => BlackMageJobFacts.FactsHash;
    public IJobWorld World { get; } = new BlackMageJobWorld();
    public IJobClient Client { get; } = new BlackMageJobClient();
}
