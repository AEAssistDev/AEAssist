namespace AEAssist4.CombatRoutine.Contracts;

// 武士量谱相关纯值枚举与快照。

/// <summary>武士已持有的雪月花印。</summary>
/// <remarks>
/// 三印可以同时持有，所以这里是标志位而不是"印数"或三个布尔——
/// 印是标志位，要数几个由调用方自己按位判——契约只发布原始读数。
/// </remarks>
[Flags]
public enum SamuraiSen : byte
{
    /// <summary>无印。</summary>
    None = 0,
    /// <summary>雪印（Setsu）。</summary>
    Setsu = 1,
    /// <summary>月印（Getsu）。</summary>
    Getsu = 2,
    /// <summary>花印（Ka）。</summary>
    Ka = 4
}

/// <summary>武士燕返（Kaeshi）可用的招式。</summary>
/// <remarks>
/// 游戏侧的来源枚举从 1 起，没有"无"。这里补一个值为 0 的哨兵，
/// 使"燕返不可用"有合法表示、`default` 也是合法值。
/// </remarks>
public enum SamuraiKaeshi : byte
{
    /// <summary>无（补的来源哨兵；游戏来源枚举没有这个成员）。</summary>
    None = 0,
    /// <summary>彼岸花（Higanbana）。</summary>
    Higanbana = 1,
    /// <summary>五剑（Goken）。</summary>
    Goken = 2,
    /// <summary>雪月花（Setsugekka）。</summary>
    Setsugekka = 3,
    /// <summary>浪切（Namikiri）。</summary>
    Namikiri = 4
}

/// <summary>武士量谱内容。</summary>
public readonly record struct SamuraiGauge(
    // 剑气 Kenki（0-100）。
    byte Kenki,
    // 冥想层数（0-3）。
    byte MeditationStacks,
    // 已持有的雪月花印。
    SamuraiSen Sen,
    // 燕返可用招式。
    SamuraiKaeshi Kaeshi);
