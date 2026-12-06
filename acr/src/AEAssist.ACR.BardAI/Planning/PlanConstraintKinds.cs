namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// <see cref="PlanConstraintKind"/> 上的几个判定：哪些是义务、哪些是禁令。
/// 之所以在种类上问而不是在约束上问：<see cref="PlannerState.TryAddObligation"/> 收到的就是种类。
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
}
