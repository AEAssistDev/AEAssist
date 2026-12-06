namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>状态估值委托：按只读引用传入 <see cref="PlannerState"/>，消除搜索热路径上的 7 KB 按值拷贝。</summary>
public delegate float PlanValueEvaluator(in PlannerState state, long horizonMs);
