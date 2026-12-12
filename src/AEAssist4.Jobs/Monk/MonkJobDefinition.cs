using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Monk;

/// <summary>注册武僧的模拟事实、客户端量谱与日志探针。</summary>
public sealed class MonkJobDefinition : IJobDefinition
{
    public string Id => "monk";
    public JobId Job => JobId.Monk;
    public JobGaugeKind GaugeKind => JobGaugeKind.Monk;
    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="MonkJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => MonkJobFacts.FactsHash;
    public IJobWorld World { get; } = new MonkJobWorld();
    public IJobClient Client { get; } = new MonkJobClient();
}
