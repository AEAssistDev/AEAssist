namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 约束的种类。契约（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）列出至少这九种，
/// 每一格的语义都必须在代码里钉死——尤其是 <see cref="WindowBan"/> 与 <see cref="ActionLock"/>，
/// 它们是"不许动作"和"连等待都不许"两件不同的事，混用会把"这段时间只能不打"误判成不可行。
/// </summary>
public enum PlanConstraintKind : byte
{
    /// <summary>指定动作（按 <see cref="PlanConstraint.Subject"/> 匹配动作 id）在窗口内不许**发起**。</summary>
    ActionBan = 0,
    /// <summary>指定动作类别（按 <see cref="PlanActionKind"/>）在窗口内不许发起。</summary>
    CategoryBan = 1,
    /// <summary>
    /// 窗口禁令：这个窗口里不许发起**任何动作**（GCD / oGCD / 道具 / 药水）。
    ///
    /// <para>
    /// **它不禁等待。** 等待不是"动作选择"，而是"这段时间不选动作"；禁掉等待会让状态在本窗口里
    /// 变成"零合法动作"，于是求解器会把"这段时间只能不打"误判成不可行——那是一个错误结论，
    /// 而不是一个更严格的约束。需要"连等待都不许"时用 <see cref="ActionLock"/>。
    /// </para>
    /// </summary>
    WindowBan = 2,
    /// <summary>指定目标（按生命周期序号）在窗口内不许被选中。</summary>
    TargetBan = 3,
    /// <summary>指定目标上的指定动作须在窗口内生效。</summary>
    ActionObligation = 4,
    /// <summary>某事件时效果必须有效（防击退、减伤覆盖、护盾或血线）。</summary>
    EffectObligation = 5,
    /// <summary>HP 等条件触发指定动作。</summary>
    TriggerRequirement = 6,
    /// <summary>已知伤害后的存活余量与声明的不确定性包络。</summary>
    RiskBudget = 7,
    /// <summary>
    /// 行动锁：窗口内**连等待都不许**（演出/点名锁行动）。
    ///
    /// <para>
    /// 与 <see cref="WindowBan"/> 分开是契约的硬要求：两者禁的东西不同，合成一格就再也表达不出
    /// "只能不打"与"连不打都不行"的差别。它仍然必须**保证存在推进时间的路径**——
    /// 行动锁的窗口是有限且已知的，窗口结束本身就是一条推进路径，所以合法域不会在这里变成空集。
    /// </para>
    /// </summary>
    ActionLock = 8
}
