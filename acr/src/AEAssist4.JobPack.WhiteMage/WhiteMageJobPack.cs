using System.Security.Cryptography;
using System.Text.Json;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.JobPack.WhiteMage;

/// <summary>白魔法师内容包及动作事实指纹。</summary>
public sealed class WhiteMageJobPack : IJobPack
{
    private static readonly string Hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        Actions = WhiteMageActions.Catalog.Entries,
        Rows = Enumerable.Range(1, 100).Select(level => WhiteMageActionTable.ForLevel((byte)level)),
        WhiteMageJobFacts.LilyIntervalMs,
        WhiteMageJobFacts.LilyCap,
        WhiteMageJobFacts.LilyLevel,
        Timing = WhiteMageJobWorld.SpellTiming
    })));

    public string Id => "white-mage";
    public JobId Job => JobId.WhiteMage;
    public JobGaugeKind GaugeKind => JobGaugeKind.WhiteMage;
    public string FactsHash => Hash;
    public IJobWorld World { get; } = new WhiteMageJobWorld();
    public IJobClient Client { get; } = new WhiteMageJobClient();
}
