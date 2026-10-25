using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **记录口径**的参考数：把 FFLogs 记录里的施法按模拟器技能表（等价于游戏 Action 表）的
/// **基础**威力逐发加起来。
///
/// 名字里的 `Base` 是重点：它只数"记录里打了哪一发 × 那一发的 `Potency` 基础值"。
/// 带档位 / 多段的动作**不是"不含"而是按基础值计**（这才是这张列实际用的数）：
///   * 完美音调 Pitch Perfect（7404）：**220**（`BardDefaults.Potency` 是两档 220；100/360 两档不计）；
///   * 绝峰箭 Apex Arrow（16496）：**140**（灵魂之声 20 的底线；线性档 20→140 … 100→700 不计）；
///   * 返场余音 Radiant Encore（36977）：**700**（1 种尾声的底线；800/1100 两档不计）；
///   * 影噬箭 Shadowbite（16494）：**200**（平时值；纷乱箭 128 下的 300 不计）；
///   * 百首龙牙箭 Wide Volley（36974）：**140**（平时值；纷乱箭 128 下的 220 不计）；
///   * 直线射击 Straight Shot（98）/ 辉煌箭 Refulgent Arrow（7409）：**200 / 280**（单段；
///     纷乱箭 128 下的 3 段不计）。
///
/// 另外**不含 DoT 跳伤**（国服 FFLogs v1 只有 `casts`，没有逐跳事件），也**不含任何增伤倍率**
///（猛者强击 125、光明神的最终乐章 2964、战歌 2217、药水 49 都不乘）：这一列是原始威力口径。
///
/// 它也不经过重放：记录里打不出来的那些发（proc 前提、oGCD 队头阻塞）在这里照样按记录计。
///
/// 因此它**只作参考**：任何"我们 vs top-20"的比值与门都用 sim-priced（`FflogsReplay` 的
/// `TotalPotency`），绝不读这一列。两个数分开报：`recordedBase / simPriced` 是**基差比**
/// （basis ratio，两把尺子的差），`policy / simPriced` 才是 `aiRatio`
/// （见 `PricingRatios` 与 `BenchmarkCommand.FflogsBenchmark` 的 `pricing` 两行）。
/// </summary>
public static class RecordedCastsBasePotency
{
    /// <summary>
    /// 给人看的口径一句话（ASCII）。列出的就是这一列实际用的基础值——不要写成"不含档位"，
    /// 那会让人以为档位那一发没计价；它计了，只是按最低/中间档计。
    /// </summary>
    public const string BasisDescription =
        "recorded casts x BASE skill table (Pitch Perfect 220 = 2-stack tier; Apex 140 = 20-soul-voice floor; "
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
        var map = new Dictionary<uint, float>(SimulatedActionSpecs.BardDefaults.Count);
        foreach (var spec in SimulatedActionSpecs.BardDefaults)
            map.TryAdd(spec.ActionId, spec.Potency);
        return map;
    }
}
