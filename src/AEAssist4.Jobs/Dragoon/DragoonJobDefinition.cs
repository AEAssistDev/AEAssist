using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Dragoon;

/// <summary>注册国服 7.58 龙骑士模拟事实、客户端量谱与日志探针。</summary>
public sealed class DragoonJobDefinition : IJobDefinition
{
    public string Id => "dragoon";
    public JobId Job => JobId.Dragoon;
    public JobGaugeKind GaugeKind => JobGaugeKind.Dragoon;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="DragoonJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => DragoonJobFacts.FactsHash;

    public IJobWorld World { get; } = new DragoonJobWorld();
    public IJobClient Client { get; } = new DragoonJobClient();
}
