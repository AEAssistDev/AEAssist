using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Reaper;

/// <summary>注册钐镰客的模拟事实、客户端量谱与日志探针。</summary>
public sealed class ReaperJobDefinition : IJobDefinition
{
    public string Id => "reaper";
    public JobId Job => JobId.Reaper;
    public JobGaugeKind GaugeKind => JobGaugeKind.Reaper;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="ReaperJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => ReaperJobFacts.FactsHash;

    public IJobWorld World { get; } = new ReaperJobWorld();
    public IJobClient Client { get; } = new ReaperJobClient();
}
