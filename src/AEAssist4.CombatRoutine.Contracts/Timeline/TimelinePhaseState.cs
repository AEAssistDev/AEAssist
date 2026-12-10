namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 当前战斗阶段状态机对外暴露的只读纯值快照：当前阶段 ID、阶段内已流逝毫秒数与累计阶段切换次数。
/// </summary>
public readonly record struct TimelinePhaseState(
    string? PhaseId,
    long PhaseElapsedMs,
    int TransitionCount);
