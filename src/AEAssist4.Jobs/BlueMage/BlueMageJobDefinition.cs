using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.BlueMage;

/// <summary>注册青魔法师（Lv 1–80 设限职业）模拟事实、客户端适配器与探针。</summary>
public sealed class BlueMageJobDefinition : IJobDefinition
{
    public string Id => "blue-mage";
    public JobId Job => JobId.BlueMage;
    public JobGaugeKind GaugeKind => JobGaugeKind.BlueMage;
    public string FactsHash { get; } = BlueMageJobFacts.ComputeFactsHash();
    public IJobWorld World { get; } = new BlueMageJobWorld();
    public IJobClient Client { get; } = new BlueMageJobClient();
}
