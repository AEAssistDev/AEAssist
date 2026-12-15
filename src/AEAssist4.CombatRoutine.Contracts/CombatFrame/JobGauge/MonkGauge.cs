namespace AEAssist4.CombatRoutine.Contracts;

// 武僧量谱相关纯值枚举与快照。

/// <summary>武僧兽形查克拉的种类。</summary>
public enum MonkBeastChakra : byte
{
    /// <summary>无。</summary>
    None = 0,
    /// <summary>猩猩（Opo-Opo）。</summary>
    OpoOpo = 1,
    /// <summary>迅猛龙（Raptor）。</summary>
    Raptor = 2,
    /// <summary>豹（Coeurl）。</summary>
    Coeurl = 3
}

/// <summary>武僧命轮。</summary>
/// <remarks>
/// 游戏侧的来源枚举只有"阳"与"月"两个取值，没有"无"。
/// 这里补一个值为 0 的哨兵，使"没有命轮"有合法表示、`default` 也是合法值——
/// 少了它，未获得命轮时会读出一个 <c>Enum.IsDefined</c> 不认的 0。
/// </remarks>
[System.Flags]
public enum MonkNadi : byte
{
    /// <summary>无（补的来源哨兵；游戏来源枚举没有这个成员）。</summary>
    None = 0,
    /// <summary>月之命轮。</summary>
    Lunar = 1,
    /// <summary>阳之命轮。</summary>
    Solar = 2,
    /// <summary>日月双命轮。</summary>
    Both = Lunar | Solar
}

/// <summary>武僧量谱内容。</summary>
public readonly record struct MonkGauge(
    // 查克拉层数（0-5）。
    byte Chakra,
    // 第 1 个兽形查克拉槽；无则 None。
    MonkBeastChakra BeastChakra1,
    // 第 2 个兽形查克拉槽；无则 None。
    MonkBeastChakra BeastChakra2,
    // 第 3 个兽形查克拉槽；无则 None。
    MonkBeastChakra BeastChakra3,
    // 命轮状态。
    MonkNadi Nadi,
    // 猩猩（Opo-Opo）系斗气计数。
    int OpoOpoFury,
    // 迅猛龙（Raptor）系斗气计数。
    int RaptorFury,
    // 豹（Coeurl）系斗气计数。
    int CoeurlFury,
    // 必杀技剩余可用毫秒。
    long BlitzRemainingMs);
