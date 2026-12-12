using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.RedMage;

/// <summary>注册赤魔法师的模拟事实、客户端量谱与日志探针。</summary>
public sealed class RedMageJobDefinition : IJobDefinition
{
    public string Id => "redmage";
    public JobId Job => JobId.RedMage;
    public JobGaugeKind GaugeKind => JobGaugeKind.RedMage;
    public string FactsHash => RedMageJobFacts.FactsHash;
    public IJobWorld World { get; } = new RedMageJobWorld();
    public IJobClient Client { get; } = new RedMageJobClient();
}
