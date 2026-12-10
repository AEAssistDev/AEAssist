namespace AEAssist4.CombatRoutine;

/// <summary>
/// 时间轴可选 C# 脚本的当前运行时状态。
/// </summary>
public enum TimelineScriptRuntimeState : byte
{
    /// <summary>当前时间轴未携带脚本。</summary>
    None,
    /// <summary>脚本已加载且处于正常运行状态。</summary>
    Active,
    /// <summary>脚本因异常或单帧超时触发熔断停用。</summary>
    Tripped
}

/// <summary>
/// 宿主侧时间轴当前运行时状态快照（供 UI 直显、诊断树与实测复盘导出读取）。
/// </summary>
public sealed record TimelineRuntimeStatus(
    string? ActiveName,
    string? ActiveFilePath,
    EncounterTimelineLoadOutcome LoadOutcome,
    string? LastDiagnostic,
    string? CurrentPhaseId,
    long PhaseElapsedMs,
    TimelineScriptRuntimeState ScriptState,
    string? ScriptTripReason,
    string TimelinesRootDirectory,
    int RecapEventCount);
