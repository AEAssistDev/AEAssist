using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Sage;

/// <summary>贤者内容包入口：提供 1–100 级动作表、蛇胆/蛇刺/均衡模拟钩子与真机量谱读数。</summary>
public sealed class SageJobDefinition : IJobDefinition
{
    public string Id => "sage";
    public JobId Job => JobId.Sage;
    public JobGaugeKind GaugeKind => JobGaugeKind.Sage;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="SageJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => SageJobFacts.FactsHash;

    public IJobWorld World { get; } = new SageJobWorld();
    public IJobClient Client { get; } = new SageJobClient();
}
