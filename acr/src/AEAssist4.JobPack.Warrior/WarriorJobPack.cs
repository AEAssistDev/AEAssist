using System.Security.Cryptography;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.Warrior;

/// <summary>战士职业包注册与按等级模拟事实的指纹。</summary>
public sealed class WarriorJobPack : IJobPack
{
    private static readonly string Hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        WarriorActions.Catalog.Entries,
        WarriorJobFacts.BeastCap,
        WarriorJobWorld.Damage,
        Rows = Enumerable.Range(1, 100).Select(level => WarriorActionTable.ForLevel((byte)level))
    })));

    public string Id => "warrior";
    public JobId Job => JobId.Warrior;
    public JobGaugeKind GaugeKind => JobGaugeKind.Warrior;
    public string FactsHash => Hash;
    public IJobWorld World { get; } = new WarriorJobWorld();
    public IJobClient Client { get; } = new WarriorJobClient();
}
