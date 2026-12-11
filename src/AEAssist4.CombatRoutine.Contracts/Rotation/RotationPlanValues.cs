using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;

// ─────────────────────────── Plan 声明与执行 ───────────────────────────

/// <summary>Plan 的种类。</summary>
public enum PlanKind : byte
{
    /// <summary>起手（一次性执行）。</summary>
    Opener,
    /// <summary>顺序流程（多步）。</summary>
    Sequence
}

/// <summary>Plan 的激活策略。</summary>
public enum PlanActivationPolicy : byte
{
    /// <summary>仅显式请求激活。</summary>
    Explicit,
    /// <summary>开怪倒计时开始时自动激活。</summary>
    Countdown,
    /// <summary>进入战斗时自动激活。</summary>
    CombatStart
}

/// <summary>步骤失败时的处理策略。</summary>
public enum PlanFailurePolicy : byte
{
    /// <summary>重试本步骤。</summary>
    Retry,
    /// <summary>跳过本步骤。</summary>
    Skip,
    /// <summary>中止整个 plan。</summary>
    Abort
}

/// <summary>Plan 内单个步骤的声明。</summary>
public readonly record struct PlanStepDeclaration(
    // 步骤键（plan 内唯一）。
    string Key,
    // 最大重试次数。
    int MaxRetries = 0,
    // 失败策略。对道具/药水步骤不生效：那类失败由宿主兜底（跳过本步、不中止 plan）。
    PlanFailurePolicy FailurePolicy = PlanFailurePolicy.Abort,
    // 起手倒计时偏移毫秒（仅 opener 步骤用）。
    long? CountdownOffsetMs = null);

/// <summary>Plan 步骤回调的决策结果。</summary>
public enum PlanStepOutcome : byte
{
    /// <summary>等待（本步未完成，稍后再试）。</summary>
    Wait,
    /// <summary>提交一个动作意图。</summary>
    Execute,
    /// <summary>本步完成。</summary>
    Complete,
    /// <summary>跳过本步。</summary>
    Skip,
    /// <summary>中止 plan。</summary>
    Abort
}

/// <summary>Plan 中止原因。</summary>
public enum PlanAbortReason : byte
{
    /// <summary>无。</summary>
    None,
    /// <summary>目标解析失败。</summary>
    TargetResolution,
    /// <summary>动作实时校验失败。</summary>
    LiveValidation,
    /// <summary>请求被拒绝。</summary>
    RequestRejected,
    /// <summary>尝试被拒绝。</summary>
    AttemptRejected,
    /// <summary>尝试超时。</summary>
    AttemptTimedOut,
    /// <summary>尝试被取消。</summary>
    AttemptCancelled,
    /// <summary>回调故障。</summary>
    CallbackFault,
    /// <summary>截止过期。</summary>
    DeadlineExpired,
    /// <summary>步骤超时。</summary>
    StepTimedOut,
    /// <summary>倒计时不可用。</summary>
    CountdownUnavailable
}

/// <summary>步骤回调被调用时的上一状态。</summary>
public enum PlanPreviousOutcome : byte
{
    /// <summary>首次进入。</summary>
    None,
    /// <summary>上一步返回 Wait。</summary>
    Waited,
    /// <summary>被外部打断。</summary>
    Interrupted,
    /// <summary>上一步已确认。</summary>
    Confirmed,
    /// <summary>上一步失败重试中。</summary>
    Retrying,
    /// <summary>上一步被跳过。</summary>
    Skipped
}

/// <summary>Plan 步骤回调的返回值。</summary>
public readonly record struct PlanStepResult(
    // 决策结果。
    PlanStepOutcome Outcome,
    // Execute 时提交的意图。
    ActionIntent Intent,
    // Abort 时的原因。
    PlanAbortReason AbortReason)
{
    /// <summary>等待。</summary>
    public static PlanStepResult Wait => new(PlanStepOutcome.Wait, default, PlanAbortReason.None);
    /// <summary>本步完成。</summary>
    public static PlanStepResult Complete => new(PlanStepOutcome.Complete, default, PlanAbortReason.None);
    /// <summary>跳过。</summary>
    public static PlanStepResult Skip => new(PlanStepOutcome.Skip, default, PlanAbortReason.None);
    /// <summary>提交动作。</summary>
    public static PlanStepResult Execute(ActionIntent value) => new(PlanStepOutcome.Execute, value, PlanAbortReason.None);
    /// <summary>中止 plan。</summary>
    public static PlanStepResult Abort(PlanAbortReason value) => new(PlanStepOutcome.Abort, default, value);
}

/// <summary>激活 plan 的请求。</summary>
public readonly record struct PlanRequest(
    // plan 键。
    string PlanKey,
    // 请求来源（如命令名 / hotkey）。
    string Source);

/// <summary>宿主调用 plan 步骤回调时传入的调用信息。</summary>
public readonly record struct PlanInvocation(
    // plan 键。
    string PlanKey,
    // 步骤键。
    string StepKey,
    // 本次激活的 id。
    ActivationId ActivationId,
    // 上一状态。
    PlanPreviousOutcome PreviousOutcome,
    // 当前重试计数。
    int RetryCount);

/// <summary>plan 请求的接受结果。</summary>
public enum PlanRequestResult : byte
{
    /// <summary>已接受并激活。</summary>
    Accepted,
    /// <summary>plan 键不存在。</summary>
    UnknownPlan,
    /// <summary>已有 plan 在运行。</summary>
    Busy,
    /// <summary>会话关闭中。</summary>
    Closing
}

/// <summary>plan 的宿主状态。</summary>
public enum PlanState : byte
{
    /// <summary>空闲。</summary>
    Idle,
    /// <summary>运行中。</summary>
    Active,
    /// <summary>已完成。</summary>
    Completed,
    /// <summary>已中止。</summary>
    Aborted,
    /// <summary>已取消。</summary>
    Cancelled
}

/// <summary>plan 取消原因。</summary>
public enum PlanCancellationReason : byte
{
    /// <summary>无。</summary>
    None,
    /// <summary>停止指令。</summary>
    Stop,
    /// <summary>死亡/停止条件触发。</summary>
    DeathOrStopCondition,
    /// <summary>包重载。</summary>
    Reload,
    /// <summary>切换 rotation。</summary>
    RotationSwitch,
    /// <summary>切换区域。</summary>
    TerritoryChanged,
    /// <summary>运行时会话变更。</summary>
    RuntimeSessionChanged,
    /// <summary>所有者会话关闭。</summary>
    OwnerClosed,
    /// <summary>倒计时被取消（不是打完）：等倒计时的 opener 步骤**不许**当成"到点"开打。</summary>
    CountdownCancelled
}

/// <summary>plan 状态变化种类。</summary>
public enum PlanTransitionKind : byte
{
    /// <summary>激活。</summary>
    Activated,
    /// <summary>等待。</summary>
    Waited,
    /// <summary>选定执行。</summary>
    ExecuteSelected,
    /// <summary>绑定尝试。</summary>
    AttemptBound,
    /// <summary>确认。</summary>
    Confirmed,
    /// <summary>重试。</summary>
    Retry,
    /// <summary>跳过。</summary>
    Skipped,
    /// <summary>打断。</summary>
    Interrupted,
    /// <summary>完成。</summary>
    Completed,
    /// <summary>中止。</summary>
    Aborted,
    /// <summary>取消。</summary>
    Cancelled
}

/// <summary>一次 plan 状态变化记录。</summary>
public readonly record struct PlanTransition(
    // 全局递增序号。
    long Sequence,
    // 变化时刻毫秒。
    long OccurredAtMs,
    // 激活 id。
    ActivationId ActivationId,
    // plan 键。
    string PlanKey,
    // 步骤键。
    string StepKey,
    // 变化种类。
    PlanTransitionKind Kind,
    // 重试计数。
    int RetryCount,
    // 绑定的尝试 id。
    AttemptId? AttemptId,
    // 中止原因。
    PlanAbortReason AbortReason,
    // 取消原因。
    PlanCancellationReason CancellationReason);

/// <summary>plan 当前状态的完整快照。</summary>
public readonly record struct PlanActivationSnapshot(
    // plan 状态。
    PlanState State,
    // 激活 id。
    ActivationId ActivationId,
    // plan 键。
    string PlanKey,
    // 当前步骤键。
    string StepKey,
    // 当前步骤索引。
    int StepIndex,
    // 重试计数。
    int RetryCount,
    // 上一状态。
    PlanPreviousOutcome PreviousOutcome,
    // 绑定的尝试 id。
    AttemptId? AttemptId,
    // 倒计时绑定毫秒。
    long? CountdownBindingMs,
    // plan 截止毫秒。
    long? DeadlineMs,
    // 本步预算预计用尽的时刻毫秒；null 表示预算还没起算。
    // 预算只在"这一步能动"的帧里走，所以这是个随当前节奏变化的推算值，不是固定死线。
    long? StepDeadlineMs,
    // 中止原因。
    PlanAbortReason AbortReason,
    // 取消原因。
    PlanCancellationReason CancellationReason,
    // 状态变化记录（按发生顺序）。
    IReadOnlyList<PlanTransition> History);

// ─────────────────────────── 命名命令 ───────────────────────────

/// <summary>命名命令的返回结果。</summary>
public enum NamedCommandOutcome : byte
{
    /// <summary>命令已完成（可以什么都没做，如只打一行日志）。消费本次按键。</summary>
    Completed,
    /// <summary>命令被拒绝。不消费本次按键，宿主继续尝试同键的下一候选。</summary>
    Rejected,
    /// <summary>请求激活一个 plan。</summary>
    RequestPlan,
    /// <summary>提交一个动作意图。</summary>
    Execute,
    /// <summary>请求框架临时关闭自动爆发。</summary>
    SuppressBurst
}

/// <summary>命名命令声明。</summary>
public readonly record struct Command(
    // 命令名（如 "burst"）。
    string Name)
{
    /// <summary>可选命令元数据与参数规格；未声明时为 null。</summary>
    public CommandSpec? Spec { get; init; }
}

/// <summary>命名命令回调的返回值。只有 Execute 会提交动作，且由宿主包装成 forced 请求进入调度。</summary>
public readonly record struct NamedCommandResult(
    // 结果。
    NamedCommandOutcome Outcome,
    // RequestPlan 时请求的 plan。
    PlanRequest PlanRequest,
    // Execute 时要提交的动作意图。
    ActionIntent Intent = default)
{
    /// <summary>临时关闭自动爆发的毫秒数。</summary>
    public long BurstSuppressionMs { get; init; }

    /// <summary>命令完成：已处理，但故意不产生动作（打日志、发 IPC、写命名事实）。</summary>
    public static NamedCommandResult Completed => new(NamedCommandOutcome.Completed, default);
    /// <summary>命令被拒绝。</summary>
    public static NamedCommandResult Rejected => new(NamedCommandOutcome.Rejected, default);
    /// <summary>请求激活 plan。plan key 必须是本 ACR 自己声明的——外部数据与外部绑定名不得命名 plan。</summary>
    public static NamedCommandResult Request(PlanRequest value) => new(NamedCommandOutcome.RequestPlan, value);
    /// <summary>提交一个动作意图；目标可以由 handler 在按下这一刻从帧里算出来。</summary>
    public static NamedCommandResult Execute(ActionIntent value) => new(NamedCommandOutcome.Execute, default, value);
    /// <summary>请求框架在指定时长内关闭自动爆发。</summary>
    public static NamedCommandResult SuppressBurstFor(long durationMs) =>
        new(NamedCommandOutcome.SuppressBurst, default) { BurstSuppressionMs = durationMs };
}
