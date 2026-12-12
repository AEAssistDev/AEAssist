using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Scholar;

/// <summary>学者内容包及动作事实指纹。</summary>
public sealed class ScholarJobDefinition : IJobDefinition
{
    public string Id => "scholar";
    public JobId Job => JobId.Scholar;
    public JobGaugeKind GaugeKind => JobGaugeKind.Scholar;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="ScholarJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => ScholarJobFacts.FactsHash;

    public IJobWorld World { get; } = new ScholarJobWorld();
    public IJobClient Client { get; } = new ScholarJobClient();
}
