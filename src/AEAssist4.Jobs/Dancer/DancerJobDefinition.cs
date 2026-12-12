using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Dancer;

/// <summary>舞者内容包及动作事实指纹。</summary>
public sealed class DancerJobDefinition : IJobDefinition
{
    public string Id => "dancer";
    public JobId Job => JobId.Dancer;
    public JobGaugeKind GaugeKind => JobGaugeKind.Dancer;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="DancerJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => DancerJobFacts.FactsHash;

    public IJobWorld World { get; } = new DancerJobWorld();
    public IJobClient Client { get; } = new DancerJobClient();
}
