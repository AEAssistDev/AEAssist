namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// <see cref="PlanConstraintKind"/> 上的几个判定：哪些是义务、哪些是禁令、哪些既不是。
///
/// <para>
/// 为什么要有这一个类型，而不是继续在 <see cref="PlanConstraint"/> 上加属性：
/// <see cref="PlannerState.TryAddObligation"/> 收的是**种类**而不是一条完整约束（义务表里只存
/// 窗口与主体，不存硬度/归属/来源——那些属于约束集）。于是"这一格是不是义务"这个问题要在
/// **种类**上问得到，不能只有"这一条约束是不是义务"。
/// </para>
/// <para>
/// <b><see cref="PlanConstraintKind.RiskBudget"/> 两边都不是</b>（<see cref="IsObligationKind"/>
/// 与 <see cref="IsProhibitionKind"/> 都为假）。它是"余量与包络"：超预算要被记录下来并影响
/// 决策，但它既不是"必须做"也不是"不许做"。三分类（义务 / 禁令 / 其它）必须完整，
/// 把 RiskBudget 硬塞进前两类之一，会让"风险超预算"与"义务没完成"在状态上同形。
/// </para>
/// </summary>
public static class PlanConstraintKinds
{
    /// <summary>是否是义务（"必须做"）。</summary>
    public static bool IsObligationKind(this PlanConstraintKind kind) => kind is
        PlanConstraintKind.ActionObligation or
        PlanConstraintKind.EffectObligation or
        PlanConstraintKind.TriggerRequirement or
        PlanConstraintKind.TargetObligation;

    /// <summary>是否是禁令（"不许做"）。</summary>
    public static bool IsProhibitionKind(this PlanConstraintKind kind) => kind is
        PlanConstraintKind.ActionBan or
        PlanConstraintKind.CategoryBan or
        PlanConstraintKind.WindowBan or
        PlanConstraintKind.TargetBan or
        PlanConstraintKind.ActionLock;

    /// <summary>
    /// 是否两边都不是（只有 <see cref="PlanConstraintKind.RiskBudget"/>）。
    /// 写成"不是前两类"而不是硬编码那个枚举值：将来加第四类时这里自动跟上，
    /// 而不是悄悄把它算成义务。
    /// </summary>
    public static bool IsNeitherKind(this PlanConstraintKind kind) =>
        !kind.IsObligationKind() && !kind.IsProhibitionKind();
}
