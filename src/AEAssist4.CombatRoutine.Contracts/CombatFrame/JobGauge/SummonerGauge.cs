namespace AEAssist4.CombatRoutine.Contracts;

// 召唤师量谱相关纯值枚举与快照。

/// <summary>召唤师当前召唤出的宝石兽。</summary>
public enum SummonerPet : byte
{
    /// <summary>无（或来源给出的值不在契约收录范围内）。</summary>
    None = 0,
    /// <summary>宝石兽（Carbuncle）。</summary>
    Carbuncle = 23
}

/// <summary>召唤师宝石兽的外观（以太棱镜）。</summary>
public enum SummonerPetGlam : byte
{
    /// <summary>无。</summary>
    None = 0,
    /// <summary>翠玉（Emerald）。</summary>
    Emerald = 1,
    /// <summary>黄玉（Topaz）。</summary>
    Topaz = 2,
    /// <summary>红玉（Ruby）。</summary>
    Ruby = 3,
    /// <summary>宝石兽本色（Carbuncle）。</summary>
    Carbuncle = 4,
    /// <summary>伊弗利特（Ifrit）。</summary>
    Ifrit = 5,
    /// <summary>泰坦（Titan）。</summary>
    Titan = 6,
    /// <summary>迦楼罗（Garuda）。</summary>
    Garuda = 7
}

/// <summary>召唤师当前已同调的蛮神属性。</summary>
public enum SummonerAttunement : byte
{
    /// <summary>无。</summary>
    None = 0,
    /// <summary>伊弗利特（Ifrit）。</summary>
    Ifrit = 1,
    /// <summary>泰坦（Titan）。</summary>
    Titan = 2,
    /// <summary>迦楼罗（Garuda）。</summary>
    Garuda = 3
}

/// <summary>召唤师量谱内容。</summary>
/// <remarks>
/// 这一份在老版本里要靠裸结构体指针才读得到（Dalamud 当时只暴露其中几个字段），
/// 现在的来源已经原生给出全部，所以这里全是普通读法，没有任何内存布局假设。
/// </remarks>
public readonly record struct SummonerGauge(
    // 以太之魂（Attunement）层数。
    byte Attunement,
    // 以太之魂剩余毫秒。
    long AttunementRemainingMs,
    // 召唤物剩余在场毫秒。
    long SummonRemainingMs,
    // 以太流（Aetherflow）层数（0-2）。
    int AetherflowStacks,
    // 是否持有以太流层数。
    bool HasAetherflowStacks,
    // 当前召唤出的宝石兽。
    SummonerPet ReturnSummon,
    // 宝石兽外观（以太棱镜）。
    SummonerPetGlam ReturnSummonGlam,
    // 已同调的蛮神属性。
    SummonerAttunement AttunementType,
    // 巴哈姆特是否就绪。
    bool IsBahamutReady,
    // 不死鸟是否就绪。
    bool IsPhoenixReady,
    // 伊弗利特是否就绪。
    bool IsIfritReady,
    // 泰坦是否就绪。
    bool IsTitanReady,
    // 迦楼罗是否就绪。
    bool IsGarudaReady,
    // 是否已与伊弗利特同调。
    bool IsIfritAttuned,
    // 是否已与泰坦同调。
    bool IsTitanAttuned,
    // 是否已与迦楼罗同调。
    bool IsGarudaAttuned);
