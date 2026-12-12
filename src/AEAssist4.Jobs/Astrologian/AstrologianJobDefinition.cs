using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.Astrologian;

/// <summary>占星术士内容包及动作事实指纹。</summary>
public sealed class AstrologianJobDefinition : IJobDefinition
{
    public string Id => "astrologian";
    public JobId Job => JobId.Astrologian;
    public JobGaugeKind GaugeKind => JobGaugeKind.Astrologian;

    /// <summary>职业事实哈希；以编译期常量提交，由 <see cref="AstrologianJobFacts.ComputeFactsHash"/> 离线对账。</summary>
    public string FactsHash => AstrologianJobFacts.FactsHash;

    public IJobWorld World { get; } = new AstrologianJobWorld();
    public IJobClient Client { get; } = new AstrologianJobClient();
}
