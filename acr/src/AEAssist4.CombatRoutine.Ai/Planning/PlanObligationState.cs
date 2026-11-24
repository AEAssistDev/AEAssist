namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一条义务的完成状态。四档而不是一个布尔，因为"没做完"有三种成因、处置完全不同：
/// <see cref="Pending"/> 是正常状态（还有时间）；<see cref="Triggered"/> 表示触发条件已成立但效果未落实，
/// 与 Pending 分开是为了不重复触发；<see cref="Satisfied"/> 是唯一算做完的档；
/// <see cref="Missed"/> 是窗口已过仍未完成，即不可行证据——把它与 Pending 压成一个"未完成"，
/// 求解器会把"已经赶不上了"当成"还有机会"，继续搜一个不存在的解。
/// </summary>
public enum PlanObligationState : byte
{
    /// <summary>未完成，且窗口还在（或还没开始）。正常状态。</summary>
    Pending = 0,

    /// <summary>触发条件已成立，效果待落实。用于"不重复触发"。</summary>
    Triggered = 1,

    /// <summary>已完成（唯一算"做完"的档）。</summary>
    Satisfied = 2,

    /// <summary>窗口已过仍未完成 —— 不可行证据。</summary>
    Missed = 3
}
