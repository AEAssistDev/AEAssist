namespace AEAssist4.CombatRoutine.Contracts;

// 绘灵法师量谱相关纯值枚举与快照。

/// <summary>绘灵法师画布（Canvas）上已完成的部分。</summary>
/// <remarks>
/// 来源给的是一组位标志，这里照镜像成标志枚举并补 `None = 0`
/// （来源没有"无"这个成员，"一画都没画"必须有合法表示）。
/// </remarks>
[Flags]
public enum PictomancerCanvasFlags : byte
{
    /// <summary>无（补的来源哨兵；游戏来源枚举没有这个成员）。</summary>
    None = 0,
    /// <summary>绒球（Pom）。</summary>
    Pom = 1,
    /// <summary>翅膀（Wing）。</summary>
    Wing = 2,
    /// <summary>爪（Claw）。</summary>
    Claw = 4,
    /// <summary>颚（Maw）。</summary>
    Maw = 8,
    /// <summary>武器（Weapon）。</summary>
    Weapon = 16,
    /// <summary>风景（Landscape）。</summary>
    Landscape = 32
}

/// <summary>绘灵法师生物画（Creature）上已完成的部分。</summary>
/// <remarks>
/// 来源给的是一组位标志，这里照镜像成标志枚举并补 `None = 0`
/// （来源没有"无"这个成员，"一画都没画"必须有合法表示）。
/// </remarks>
[Flags]
public enum PictomancerCreatureFlags : byte
{
    /// <summary>无（补的来源哨兵；游戏来源枚举没有这个成员）。</summary>
    None = 0,
    /// <summary>绒球（Pom）。</summary>
    Pom = 1,
    /// <summary>翅膀（Wings）。</summary>
    Wings = 2,
    /// <summary>爪（Claw）。</summary>
    Claw = 4,
    /// <summary>莫古力肖像已就绪（Moogle Portrait）。</summary>
    MooglePortrait = 16,
    /// <summary>玛甸肖像已就绪（Madeen Portrait）。</summary>
    MadeenPortrait = 32
}

/// <summary>绘灵法师量谱内容。</summary>
public readonly record struct PictomancerGauge(
    // 调色板能量（Palette Gauge，0-100）。
    byte Palette,
    // 颜料（Paint）层数。
    byte Paint,
    // 画布上已完成的部分。
    PictomancerCanvasFlags CanvasFlags,
    // 生物画上已完成的部分。
    PictomancerCreatureFlags CreatureFlags);
