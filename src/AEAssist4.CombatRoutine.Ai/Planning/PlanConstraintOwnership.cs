namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束的**归属**（谁提的）。三档决定了冲突时谁能压谁，也决定了运行时能不能撤销。
///
/// <para>
/// <see cref="Automatic"/>：规划器自己推出来的（例如"这个窗口内 GCD 不能空转"）。
/// <see cref="PlayerHeld"/>：玩家自己按住的意图（例如"我要打这一发"），可在 **声明过的紧急策略** 下被覆盖。
/// <see cref="ExternalHeld"/>：外部系统/时间轴给的（例如"这个阶段必须停手"），
/// 规划器**不得**单方面覆盖。这条区分是"绝不静默放宽"能落地的前提：
/// 没有归属，"放宽了谁的约束"就无从判断。
/// </para>
/// </summary>
public enum PlanConstraintOwnership : byte
{
    /// <summary>规划器自动推出来的约束。</summary>
    Automatic = 0,
    /// <summary>玩家按住的意图。</summary>
    PlayerHeld = 1,
    /// <summary>外部系统/时间轴给的约束。</summary>
    ExternalHeld = 2
}
