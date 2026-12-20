namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 队伍内位置标记：主坦/副坦（MT/ST）、治疗（H1/H2）与输出（D1-D4）。
/// 是玩家与宿主约定的站位身份，不由游戏数据自动推断；<see cref="None"/> 表示未设置。
/// </summary>
public enum PartyPosition : byte
{
    /// <summary>未设置或未知。</summary>
    None = 0,
    /// <summary>主坦（Main Tank）。</summary>
    MT = 1,
    /// <summary>副坦（Off Tank）。</summary>
    ST = 2,
    /// <summary>一号治疗（纯治疗位）。</summary>
    H1 = 3,
    /// <summary>二号治疗（盾治疗位）。</summary>
    H2 = 4,
    /// <summary>一号输出。</summary>
    D1 = 5,
    /// <summary>二号输出。</summary>
    D2 = 6,
    /// <summary>三号输出。</summary>
    D3 = 7,
    /// <summary>四号输出。</summary>
    D4 = 8
}
