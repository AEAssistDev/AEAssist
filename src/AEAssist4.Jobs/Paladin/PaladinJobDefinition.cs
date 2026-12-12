using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Paladin;

/// <summary>骑士职业定义注册与按等级模拟事实的指纹。</summary>
public sealed class PaladinJobDefinition : IJobDefinition
{
    public string Id => "paladin";
    public JobId Job => JobId.Paladin;
    public JobGaugeKind GaugeKind => JobGaugeKind.Paladin;
    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="PaladinJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => PaladinJobFacts.FactsHash;
    public IJobWorld World { get; } = new PaladinJobWorld();
    public IJobClient Client { get; } = new PaladinJobClient();
}
