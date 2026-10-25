namespace AEAssist4.CombatRoutine.Contracts;

// 蝰蛇剑士量谱相关纯值枚举与快照。

/// <summary>蝰蛇剑士恐惧（Dread）连击状态。</summary>
/// <remarks>
/// 游戏侧的来源枚举从 1 起，没有"无"。这里补一个值为 0 的哨兵，
/// 使"未处于恐惧连击"有合法表示、`default` 也是合法值。
/// </remarks>
public enum ViperDreadCombo : byte
{
    /// <summary>无（补的来源哨兵；游戏来源枚举没有这个成员）。</summary>
    None = 0,
    /// <summary>恐惧卷缠（Dreadwinder）。</summary>
    Dreadwinder = 1,
    /// <summary>猎手盘绕（Hunter's Coil）。</summary>
    HuntersCoil = 2,
    /// <summary>疾迅盘绕（Swiftskin's Coil）。</summary>
    SwiftskinsCoil = 3,
    /// <summary>恐惧之坑（Pit of Dread）。</summary>
    PitOfDread = 4,
    /// <summary>猎手巢穴（Hunter's Den）。</summary>
    HuntersDen = 5,
    /// <summary>疾迅巢穴（Swiftskin's Den）。</summary>
    SwiftskinsDen = 6
}

/// <summary>蝰蛇剑士蛇（Serpent）连击状态。</summary>
/// <remarks>
/// 游戏侧的来源枚举从 1 起，没有"无"。这里补一个值为 0 的哨兵，
/// 使"未处于蛇连击"有合法表示、`default` 也是合法值。
/// </remarks>
public enum ViperSerpentCombo : byte
{
    /// <summary>无（补的来源哨兵；游戏来源枚举没有这个成员）。</summary>
    None = 0,
    /// <summary>死亡响尾（Death Rattle）。</summary>
    DeathRattle = 1,
    /// <summary>最后一鞭（Last Lash）。</summary>
    LastLash = 2,
    /// <summary>第一传承（First Legacy）。</summary>
    FirstLegacy = 3,
    /// <summary>第二传承（Second Legacy）。</summary>
    SecondLegacy = 4,
    /// <summary>第三传承（Third Legacy）。</summary>
    ThirdLegacy = 5,
    /// <summary>第四传承（Fourth Legacy）。</summary>
    FourthLegacy = 6
}

/// <summary>蝰蛇剑士量谱内容。</summary>
public readonly record struct ViperGauge(
    // 缠蛇（Rattling Coil）叠层。
    byte RattlingCoilStacks,
    // 蛇之献祭（Serpent Offering，0-100）。
    byte SerpentOffering,
    // 蛇之贡品（Anguine Tribute）层数。
    byte AnguineTribute,
    // 恐惧连击状态。
    ViperDreadCombo DreadCombo,
    // 蛇连击状态。
    ViperSerpentCombo SerpentCombo);
