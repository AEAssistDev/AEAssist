namespace AEAssist4.CombatRoutine.Contracts;

// 占星术士量谱相关纯值枚举与快照。

/// <summary>占星术士的奥秘卡。</summary>
public enum AstrologianCard : byte
{
    /// <summary>无。</summary>
    None = 0,
    /// <summary>平衡（Balance）。</summary>
    Balance = 1,
    /// <summary>树木（Bole）。</summary>
    Bole = 2,
    /// <summary>箭矢（Arrow）。</summary>
    Arrow = 3,
    /// <summary>长枪（Spear）。</summary>
    Spear = 4,
    /// <summary>水瓶（Ewer）。</summary>
    Ewer = 5,
    /// <summary>尖塔（Spire）。</summary>
    Spire = 6,
    /// <summary>领主（Lord）。</summary>
    Lord = 7,
    /// <summary>贵妇（Lady）。</summary>
    Lady = 8
}

/// <summary>占星术士当前抽取的牌组类型。</summary>
public enum AstrologianDraw : byte
{
    /// <summary>太阳（Astral）。</summary>
    Astral = 0,
    /// <summary>月亮（Umbral）。</summary>
    Umbral = 1
}

/// <summary>占星术士量谱内容。</summary>
/// <remarks>
/// 来源给出的是一个可变长序列，这里按既有 `Coda1/2/3` 的先例摊平成三个定长槽；
/// 不足的位置是 <see cref="AstrologianCard.None"/>。
/// </remarks>
public readonly record struct AstrologianGauge(
    // 已抽出的第 1 张卡；无则 None。
    AstrologianCard Card1,
    // 已抽出的第 2 张卡；无则 None。
    AstrologianCard Card2,
    // 已抽出的第 3 张卡；无则 None。
    AstrologianCard Card3,
    // 已持有的王冠卡；无则 None。
    AstrologianCard CrownCard,
    // 当前抽取的牌组类型。
    AstrologianDraw ActiveDraw);
