using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Gunbreaker;

/// <summary>绝枪战士职业定义注册与按等级模拟事实的指纹。</summary>
public sealed class GunbreakerJobDefinition : IJobDefinition
{
    public string Id => "gunbreaker";
    public JobId Job => JobId.Gunbreaker;
    public JobGaugeKind GaugeKind => JobGaugeKind.Gunbreaker;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="GunbreakerJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => GunbreakerJobFacts.FactsHash;

    public IJobWorld World { get; } = new GunbreakerJobWorld();
    public IJobClient Client { get; } = new GunbreakerJobClient();
}
