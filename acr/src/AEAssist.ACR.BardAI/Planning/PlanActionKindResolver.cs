namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 动作 id → 动作种类的查询器，由调用方提供。存在的理由是让 <see cref="PlanConstraintSet.DetectConflicts"/>
/// 能比较"类别禁令"与"动作义务 / 动作禁令"的重叠：两者主体数值永不相等，只比数值必然漏检。
/// 内核不持有职业动作表，猜一个映射会把不相干的两条约束报成假冲突；查不到返回 <c>null</c>，该动作不参与类别重叠比较。
/// </summary>
/// <param name="actionId">动作 id。</param>
/// <returns>动作种类；查不到时 <c>null</c>。</returns>
public delegate PlanActionKind? PlanActionKindResolver(int actionId);
