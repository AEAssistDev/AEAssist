using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;
// ─────────────────────────── 优先级请求 ───────────────────────────

/// <summary>请求优先级类别。</summary>
public enum PriorityClass : byte
{
    /// <summary>高优先级（进入常规提交池）。</summary>
    High,
    /// <summary>强制（宿主跳过常规窗口约束直接尝试）。</summary>
    Forced
}

/// <summary>请求是否允许打断进行中的 plan。</summary>
public enum PriorityInterruptionPolicy : byte
{
    /// <summary>保留当前 plan，请求排队等待。</summary>
    PreservePlan,
    /// <summary>打断当前 plan，请求立即执行。</summary>
    InterruptPlan
}

/// <summary>回调或命名流程提交的有界请求模板；宿主在接受时解析目标并签发 RequestId。</summary>
public readonly record struct PriorityRequestTemplate(
    // 请求来源标识（如 "hotkey.x" / "plan.x"）。
    string SourceKey,
    // 要执行的动作声明键。
    ActionCatalogKey ActionKey,
    // 提交到的动作槽位。
    ActionLane Lane,
    // 优先级类别。
    PriorityClass PriorityClass,
    // 同类别的具体优先级（数值越大越优先）。
    int Priority,
    // 目标（解析为锁定后的 ObjectId 或位置）。
    ActionTarget Target,
    // 插槽时机。
    WeaveTiming Weave,
    // 请求有效时长毫秒。
    long TtlMs,
    // 绝对截止时刻毫秒；null 表示无硬截止。
    long? DeadlineMs,
    // 若存在同 SourceKey 的存活请求，其键（替换语义）。
    string? ReplacementKey,
    // 打断策略。
    PriorityInterruptionPolicy InterruptionPolicy,
    // 确认策略（默认等待服务器回包）。
    ConfirmPolicy ConfirmPolicy = ConfirmPolicy.AwaitServer);

/// <summary>提交结果。</summary>
public enum PriorityRequestSubmitOutcome : byte
{
    /// <summary>接受并已入队。</summary>
    Accepted,
    /// <summary>拒绝（见 Reason）。</summary>
    Rejected,
    /// <summary>宿主暂不可用（卸载/关服）。</summary>
    Unavailable
}

/// <summary>拒绝原因。</summary>
public enum PriorityRequestReason : byte
{
    /// <summary>无（成功）。</summary>
    None,
    /// <summary>动作未声明。</summary>
    UnknownAction,
    /// <summary>目标非法/不可解析。</summary>
    InvalidTarget,
    /// <summary>模板非法。</summary>
    InvalidTemplate,
    /// <summary>请求池容量满。</summary>
    Capacity,
    /// <summary>会话正在关闭。</summary>
    Closing,
    /// <summary>会话已过期（重载后的过期请求）。</summary>
    StaleSession,
    /// <summary>来源不可用。</summary>
    SourceUnavailable,
    /// <summary>非请求所有者。</summary>
    NotOwner,
    /// <summary>请求已结束。</summary>
    AlreadyTerminal,
    /// <summary>框架当前禁止爆发。</summary>
    BurstDisabled,
    /// <summary>框架当前禁止AoE。</summary>
    AoeDisabled
}

/// <summary>提交结果值。</summary>
public readonly record struct PriorityRequestResult(
    // 提交结果。
    PriorityRequestSubmitOutcome Outcome,
    // 接受的请求 id；失败为 null。
    RequestId? RequestId,
    // 拒绝原因；成功为 None。
    PriorityRequestReason Reason);

/// <summary>请求历史状态。</summary>
public enum PriorityRequestHistoryState : byte
{
    /// <summary>排队中。</summary>
    Pending,
    /// <summary>被选择执行。</summary>
    Selected,
    /// <summary>TTL 耗尽。</summary>
    Expired,
    /// <summary>被取消。</summary>
    Cancelled,
    /// <summary>被同来源新请求替换。</summary>
    Replaced,
    /// <summary>校验未通过。</summary>
    ValidationBlocked,
    /// <summary>已提交动作。</summary>
    Submitted,
    /// <summary>关联的 attempt 结束。</summary>
    AttemptTerminal
}

/// <summary>请求状态的不可变历史值；目标仅以创建时锁定的 ObjectId 或位置表示。</summary>
public readonly record struct PriorityRequestHistoryEntry(
    // 全局递增序号。
    long Sequence,
    // 请求 id。
    RequestId RequestId,
    // 来源键。
    string SourceKey,
    // 动作声明键。
    ActionCatalogKey ActionKey,
    // 状态。
    PriorityRequestHistoryState State,
    // 状态变更时刻毫秒。
    long OccurredAtMs,
    // 错误码。
    ErrorCode ErrorCode,
    // 锁定后的目标 ObjectId。
    ulong? TargetObjectId = null,
    // 锁定后的目标位置。
    Vector3? TargetLocationYalms = null,
    // 关联 attempt 状态（AttemptTerminal 时有值）。
    ActionAttemptState? AttemptState = null);

/// <summary>优先级请求历史（有界保留，空即没有近期记录）。</summary>
public readonly record struct PriorityRequestHistory(
    // 历史条目；仅当前 callback 内有效。
    ReadOnlyMemory<PriorityRequestHistoryEntry> Entries);
