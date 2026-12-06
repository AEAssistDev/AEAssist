namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束的种类。契约（<c>docs/contracts/planner-v1.md</c> "约束/许可/义务"）列出这九种，每一格的语义都在代码里钉死。
/// </summary>
public enum PlanConstraintKind : byte
{
    /// <summary>指定动作（<see cref="PlanConstraint.Subject"/> 是动作 id）在窗口内不许发起。</summary>
    ActionBan = 0,
    /// <summary>指定动作类别（<see cref="PlanActionKind"/>）在窗口内不许发起。</summary>
    CategoryBan = 1,
    /// <summary>窗口内不许发起任何动作，但**不禁等待**；要连等待一起禁就用 <see cref="ActionLock"/>。</summary>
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
    /// <summary>行动锁：窗口内连等待都不许（演出 / 点名锁行动）。窗口有限且结束已知，不会让合法域变成空集。</summary>
    ActionLock = 8,
    /// <summary>
    /// 敌对目标面义务：窗口内至少 N 次效果落在某个敌人身上，<see cref="PlanConstraint.Subject"/> 是 N 而不是动作 id。
    /// 判据是目标身份而不是动作身份，自我 / 队友 buff 与地面 AoE 都不满足；与 <see cref="ActionObligation"/> 分开按次数累加求值。
    /// </summary>
    TargetObligation = 9
}
