using System.Security.Cryptography;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Pictomancer;

/// <summary>注册绘灵法师的模拟事实、客户端量谱与日志探针。</summary>
public sealed class PictomancerJobPack : IJobPack
{
    public string Id => "pictomancer";
    public JobId Job => JobId.Pictomancer;
    public JobGaugeKind GaugeKind => JobGaugeKind.Pictomancer;
    public string FactsHash { get; } = Convert.ToHexStringLower(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(PictomancerActionTable.ForLevel(100))));
    public IJobWorld World { get; } = new PictomancerJobWorld();
    public IJobClient Client { get; } = new PictomancerJobClient();
}
