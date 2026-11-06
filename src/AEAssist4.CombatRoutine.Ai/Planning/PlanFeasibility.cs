namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// **结果三态**（<c>docs/contracts/planner-v1.md</c> "结果三态"）：可行 / 已证明不可行 / 不知道。
///
/// <para>
/// 三态**不得合并成"有没有方案"这一个布尔**。契约原话是"预算耗尽但没找到"不等于"不可行"：
/// 前者说明换更贵的搜索或扩容量还有机会，后者说明搜索域里根本没有解。一个布尔会让上层
/// 在"该重试"和"该放弃"之间无法选择。
/// </para>
/// <para>
/// 与 <see cref="PlanResultStatus"/> 的关系：那是 <see cref="PlanResult"/> 的三态（含应急政策与证据），
/// 这里是**搜索读数层**的三态，可以由"有没有方案 + 域是否完整"两件事直接判定，
/// 因此可用于任何一次 <see cref="PlanDeadlineSearch"/> 的结果而不需要附带证据。
/// 取值刻意与 <see cref="PlanResultStatus"/> 一一对应、顺序一致，便于对照阅读。
/// </para>
/// </summary>
public enum PlanFeasibility : byte
{
    /// <summary>找到了一条走到视界的轨迹，<b>而且</b>域是收全的。</summary>
    Feasible = 0,

    /// <summary>
    /// **域收全了，但一条走到视界的轨迹都没有**——这才叫"已证明不可行"。
    ///
    /// <para>
    /// 判据必须同时含"域收全"：在砍掉分支的搜索上说"不存在"正是本仓反复禁止的那个越权。
    /// </para>
    /// </summary>
    ProvenInfeasible = 1,

    /// <summary>不知道：没找到方案且域没收全，或者找到了方案但域没收全（那条轨迹只是更好的一条，不是最好的）。</summary>
    Unknown = 2,
}
