namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 搜索读数层的三态：可行 / 已证明不可行 / 不知道。
/// 不得合并成"有没有方案"这一个布尔——"预算耗尽但没找到"说明换更贵的搜索还有机会，"已证明不可行"说明搜索域里没有解，
/// 一个布尔会让上层在"该重试"与"该放弃"之间无法选择。取值与求解结果三态一一对应、顺序一致，便于对照阅读。
/// </summary>
public enum PlanFeasibility : byte
{
    /// <summary>找到了一条走到视界的轨迹，而且域是收全的。</summary>
    Feasible = 0,

    /// <summary>
    /// 域收全了，但一条走到视界的轨迹都没有——这才叫"已证明不可行"。
    /// 在砍掉分支的搜索上说"不存在"正是本仓反复禁止的越权。
    /// </summary>
    ProvenInfeasible = 1,

    /// <summary>不知道：域没收全（无论找没找到方案）；找到的方案只是"更好的那条"，不是最好的。</summary>
    Unknown = 2,
}
