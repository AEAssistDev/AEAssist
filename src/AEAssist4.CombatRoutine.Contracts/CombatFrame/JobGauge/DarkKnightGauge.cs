namespace AEAssist4.CombatRoutine.Contracts;

// 暗黑骑士量谱相关纯值枚举与快照。

/// <summary>暗黑骑士血乱（Delirium）连击所处的一段。</summary>
/// <remarks>
/// 取值照抄游戏侧：游戏里 <c>0</c> 既是"血乱连击的第一步"，也是"没在血乱连击里"的默认读数，
/// 两者它自己没有区分。契约只做值镜像，不替它解释——照这个值判断之前先看缓动状态。
/// </remarks>
public enum DarkKnightDeliriumStep : byte
{
    /// <summary>血乱连击的第一段（同时是"未进入连击"的默认读数）。</summary>
    ScarletDelirium = 0,
    /// <summary>血乱连击的第二段。</summary>
    Comeuppance = 1,
    /// <summary>血乱连击的第三段。</summary>
    Torcleaver = 2
}

/// <summary>暗黑骑士量谱内容。</summary>
public readonly record struct DarkKnightGauge(
    // 暗血 Blood（0-100）。
    byte Blood,
    // 是否持有暗黑行（Dark Arts）强化。
    bool HasDarkArts,
    // 暗行（Darkside）剩余毫秒。
    long DarksideRemainingMs,
    // 暗影（Shadow）剩余毫秒。
    long ShadowRemainingMs,
    // 血乱连击段（见 <see cref="DarkKnightDeliriumStep"/> 的说明）。
    DarkKnightDeliriumStep DeliriumStep);
