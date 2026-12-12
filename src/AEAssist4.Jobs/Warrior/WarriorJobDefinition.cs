using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Warrior;

/// <summary>战士职业定义注册与按等级模拟事实的指纹。</summary>
public sealed class WarriorJobDefinition : IJobDefinition
{
    public string Id => "warrior";
    public JobId Job => JobId.Warrior;
    public JobGaugeKind GaugeKind => JobGaugeKind.Warrior;
    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="WarriorJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => WarriorJobFacts.FactsHash;
    public IJobWorld World { get; } = new WarriorJobWorld();
    public IJobClient Client { get; } = new WarriorJobClient();
}
