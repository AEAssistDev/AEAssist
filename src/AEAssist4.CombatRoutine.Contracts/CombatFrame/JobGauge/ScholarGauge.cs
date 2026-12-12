namespace AEAssist4.CombatRoutine.Contracts;

// 学者量谱相关纯值枚举与快照。

/// <summary>学者被遣散的妖精。</summary>
/// <remarks>
/// 游戏侧的来源枚举只有两个成员（哪个妖精被遣散了），没有"没被遣散"这一取值。
/// 这里补一个值为 0 的哨兵，使"妖精在场"有合法表示、`default` 也是合法值。
/// </remarks>
public enum ScholarDismissedFairy : byte
{
    /// <summary>没有被遣散的妖精（补的来源哨兵；游戏来源枚举没有这个成员）。</summary>
    None = 0,
    /// <summary>朝日小仙女（Eos）已被遣散。</summary>
    Eos = 6,
    /// <summary>夕月小仙女（Selene）已被遣散。</summary>
    Selene = 7
}

/// <summary>学者量谱内容。</summary>
public readonly record struct ScholarGauge(
    // 以太流层数（0-3）。
    byte Aetherflow,
    // 仙量（Fairy Gauge，0-100）。
    byte FairyGauge,
    // 炽天使（Seraph）剩余毫秒。
    long SeraphRemainingMs,
    // 被遣散的妖精。
    ScholarDismissedFairy DismissedFairy)
{
    /// <summary>是否有一只妖精（朝日/夕月小仙女、炽天使）真正在场。</summary>
    /// <remarks>
    /// 量谱的 <see cref="DismissedFairy"/> 记的是"上一次被遣散的妖精"，不能证明妖精此刻在场；
    /// 真机由宿主读取宠物列表，模拟世界由召唤、转化及回归结算。
    /// </remarks>
    public bool HasPet { get; init; }
}
