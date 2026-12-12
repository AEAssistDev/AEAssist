using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.WhiteMage;

/// <summary>白魔法师内容包及动作事实指纹。</summary>
public sealed class WhiteMageJobDefinition : IJobDefinition
{
    public string Id => "white-mage";
    public JobId Job => JobId.WhiteMage;
    public JobGaugeKind GaugeKind => JobGaugeKind.WhiteMage;
    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="WhiteMageJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => WhiteMageJobFacts.FactsHash;
    public IJobWorld World { get; } = new WhiteMageJobWorld();
    public IJobClient Client { get; } = new WhiteMageJobClient();
}
