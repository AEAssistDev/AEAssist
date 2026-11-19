namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一条义务的完成状态。
///
/// <para>
/// 四档而不是一个布尔，因为"没做完"有三种成因，而它们的处置完全不同：
/// </para>
/// <list type="bullet">
/// <item><description><see cref="Pending"/>：还没到该做的时候，或者做了但条件还没成立。**正常状态**，
/// 求解器应该继续找路径。</description></item>
/// <item><description><see cref="Triggered"/>：触发条件已经成立（只对
/// <see cref="PlanConstraintKind.TriggerRequirement"/>），但效果还没落实。
/// 与 <see cref="Pending"/> 分开的理由是"**不重复触发**"：一旦进入这一档，同一个窗口里
/// 条件再次成立也不该再触发一次。</description></item>
/// <item><description><see cref="Satisfied"/>：已完成。这是唯一算"做完"的档。</description></item>
/// <item><description><see cref="Missed"/>：窗口已经过去还没完成。**这是不可行证据**，
/// 与 <see cref="Pending"/>（还有时间）必须分开——压成一个"未完成"布尔，
/// 求解器会把"已经赶不上了"当成"还有机会"，继续搜一个不存在的解。</description></item>
/// </list>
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
