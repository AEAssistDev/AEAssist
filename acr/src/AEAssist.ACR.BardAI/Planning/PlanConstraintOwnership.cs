namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 约束的归属（谁提的）。三档决定冲突时谁能压谁，也决定运行时能不能撤销。
/// <see cref="ExternalHeld"/> 不得被规划器单方面覆盖——没有归属，"放宽了谁的约束"就无从判断。
/// </summary>
public enum PlanConstraintOwnership : byte
{
    /// <summary>规划器自动推出来的约束。</summary>
    Automatic = 0,
    /// <summary>玩家按住的意图，可在声明过的紧急策略下被覆盖。</summary>
    PlayerHeld = 1,
    /// <summary>外部系统 / 时间轴给的约束。</summary>
    ExternalHeld = 2
}
