using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.DarkKnight;

/// <summary>暗黑骑士职业定义注册与按等级模拟事实的指纹。</summary>
public sealed class DarkKnightJobDefinition : IJobDefinition
{
    public string Id => "darkknight";
    public JobId Job => JobId.DarkKnight;
    public JobGaugeKind GaugeKind => JobGaugeKind.DarkKnight;
    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="DarkKnightJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => DarkKnightJobFacts.FactsHash;
    public IJobWorld World { get; } = new DarkKnightJobWorld();
    public IJobClient Client { get; } = new DarkKnightJobClient();
}
