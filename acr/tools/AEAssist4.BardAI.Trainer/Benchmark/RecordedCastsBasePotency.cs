using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 记录口径的参考数：把 FFLogs 记录里的施法按模拟器技能表（等价于游戏 Action 表）的基础威力逐发加起来。
/// `Base` 是重点——带档位 / 多段的动作按基础值计而不是跳过：Pitch Perfect 220、Apex Arrow 140（20 灵魂之声底线）、
/// Radiant Encore 700（1 尾声）、Shadowbite 200 / Wide Volley 140（纷乱箭 128 下的 300 / 220 不计）、
/// Straight Shot 200 / Refulgent Arrow 280（单段，纷乱箭的 3 段不计）。不含 DoT 跳伤，不乘任何增伤倍率。
/// 它不经过重放（记录里打不出来的发也照计），所以只作参考：比值与门一律用 sim-priced（`FflogsReplay.TotalPotency`）。
/// </summary>
public static class RecordedCastsBasePotency
{
    /// <summary>
    /// 给人看的口径一句话（ASCII）。列出的就是这一列实际用的基础值——不要写成"不含档位"，
    /// 那会让人以为档位那一发没计价；它计了，只是按基础档计。
    /// </summary>
    public const string BasisDescription =
        "recorded casts x BASE action table (Pitch Perfect 220 = 2-stack tier; Apex 140 = 20-soul-voice floor; "
        + "Radiant Encore 700 = 1-coda floor; Shadowbite 200 / Wide Volley 140 = no Barrage tier; "
        + "Straight Shot 200 / Refulgent 280 = one hit, no Barrage 3-hit; no DoT ticks, no damage multipliers; reference only)";

    // 记录里的 guid 是技能表的 ActionId（升级形态自己那一行的 id，不是 canonicalId），所以按 ActionId 查。
    private static readonly Dictionary<uint, float> PotencyByActionId = BuildTable();

    /// <summary>一条 parse 的记录口径参考数（只数 gcd/ogcd 且表内可定价的行）。</summary>
    public static double Total(FflogsReferenceSequence parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        var total = 0d;
        foreach (var row in parse.Actions)
        {
            // `item` / `unknown`（爆发药、冲刺）没有可定价的语义：与重放的 `skipped` 同一口径，不猜。
            if (!row.Mapped || (row.Kind != "gcd" && row.Kind != "ogcd"))
                continue;
            if (row.Id <= 0 || row.Id > uint.MaxValue)
                continue;
            if (PotencyByActionId.TryGetValue((uint)row.Id, out var potency))
                total += potency;
        }

        return total;
    }

    private static Dictionary<uint, float> BuildTable()
    {
        var map = new Dictionary<uint, float>(BardActionTable.BardDefaults.Count);
        foreach (var spec in BardActionTable.BardDefaults)
            map.TryAdd(spec.ActionId, spec.Potency);
        return map;
    }
}
