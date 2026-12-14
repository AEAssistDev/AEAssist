using AEAssist4.CombatRoutine.Contracts;
using ContractExecutionResult = AEAssist4.CombatRoutine.Contracts.ActionExecutionResult;

namespace AEAssist4.CombatRoutine;

// 调度服务对外的不可变状态快照。
//
// Version 是"这份记录的字段集变过"的记号，由构造点显式写死（见 CombatRoutineService.Snapshot）：
// 加字段时连着一起改，读的人就能靠它判断自己拿到的是哪一版。它不进 ABI，只服务宿主 UI 与 Simulator。
// 当前 7，与 `CombatRoutineService.SnapshotSchemaVersion` 一致。
public sealed record CombatRoutineSnapshot(int Version, bool IsEnabled, bool IsPaused, bool IsStopped, long Epoch,
    string? CurrentRotationKey, ExecutionWindow Window, IReadOnlyList<ActionAttempt> Attempts, PlanState PlanState,
    ContractExecutionResult LastResult, IReadOnlyList<string> Diagnostics,
    // 帧发布计数（跳帧原因分项）。面板用它回答"这一帧到底发出去没有"。
    FramePublishDiagnostics PublishDiagnostics,
    // 激活中 plan 的完整快照（含全部状态变化历史）；没有 plan 时为 null。这里会分配，只给 UI/心跳那种非热路径用。
    PlanActivationSnapshot? Plan,
    // 最近一帧的包侧视图。**帧里的集合是借用内存、只在发布它的 callback 内有效**——所以这里只当
    // "非热路径读标量"的入口用（时间戳、窗口、自身/目标快照），别拿它持有任何 ReadOnlyMemory。
    CombatFrame LastFrame,
    // 最近一帧的宿主状态（GCD 剩余与总时长、动画锁、周期号、weave 上限）。
    ExecutionHostState HostState,
    // 「最近一次裁决」寄存器组的快照。`DiagnosticsEnabled` 在里面：关着时这一组是空的，而那个布尔
    // 让"空"能自解释。
    DebugVerdictSnapshot Verdicts,
    // 目标准入的只读计数（按结论分桶的拒绝数 + 列表不可用帧数）。只增不减。
    TargetSelectionDiagnostics TargetSelection = default)
{
    // 导致当前帧临时停手的玩家状态。
    public uint? NoCastingStatusId { get; init; }
    // 本帧通过 AEAssist4 IPC 对外广播的期望近战身位（0=无, 1=背, 2=侧, 3=正）。
    public byte DesiredPositional { get; init; }
}
