namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 把动作 id 映射到动作种类的查询器（由调用方提供，内核自己**不**持有这张表）。
///
/// <para>
/// 它存在的唯一理由是让 <see cref="PlanConstraintSet.DetectConflicts"/> 能比较
/// "类别禁令"与"动作义务/动作禁令"的重叠：两者主体数值永不相等（一个是
/// <see cref="PlanActionKind"/>，一个是动作 id），只比数值必然漏检。
/// </para>
/// <para>
/// <b>为什么是外部提供而不是内核内置</b>：内核不持有职业动作表（它只见 <see cref="PlanAction"/>），
/// 猜一个映射会把不相干的两条约束报成冲突——假冲突会把可行方案说成不可行，比漏检更糟。
/// 返回 <c>null</c> 表示"查不到"，此时该动作不参与类别重叠比较。
/// </para>
/// </summary>
/// <param name="actionId">动作 id。</param>
/// <returns>动作种类；查不到时 <c>null</c>。</returns>
public delegate PlanActionKind? PlanActionKindResolver(int actionId);
