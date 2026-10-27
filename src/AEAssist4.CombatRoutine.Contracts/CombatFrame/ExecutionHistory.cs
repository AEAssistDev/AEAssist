using System.Numerics;

namespace AEAssist4.CombatRoutine.Contracts;
// ─────────────────────────── 执行历史 ───────────────────────────

/// <summary>执行历史条目的状态机状态。</summary>
public enum ExecutionHistoryState : byte
{
    /// <summary>已提交等待确认。</summary>
    Submitted,
    /// <summary>已确认发生。</summary>
    Confirmed,
    /// <summary>被拒绝。</summary>
    Rejected,
    /// <summary>超时（无法确认发生）。</summary>
    TimedOut,
    /// <summary>被宿主取消。</summary>
    Cancelled
}

/// <summary>历史条目的确认证据来源。</summary>
public enum ExecutionEvidenceKind : byte
{
    /// <summary>宿主接受了请求。</summary>
    RequestAccepted,
    /// <summary>观察到动作战果。</summary>
    ActionEffect,
    /// <summary>观察到咏唱开始。</summary>
    Cast,
    /// <summary>观察到状态变化。</summary>
    Status,
    /// <summary>宿主超时判定。</summary>
    HostTimeout,
    /// <summary>宿主取消。</summary>
    HostCancellation
}

/// <summary>单次执行历史条目。</summary>
public readonly record struct ExecutionHistoryEntry(
    // 全局递增序号（用于取最新）。
    long Sequence,
    // 提交尝试 id。
    AttemptId AttemptId,
    // 关联的优先级请求 id；普通提交为 null。
    RequestId? RequestId,
    // 动作声明键。
    ActionCatalogKey ActionKey,
    // 实际使用的动作 id。
    uint ActualId,
    // 执行者 ObjectId。
    ulong ActorObjectId,
    // 目标 ObjectId。
    ulong? TargetObjectId,
    // 目标位置（地面/指定位置的动作用；ObjectId 目标为 null）。
    Vector3? TargetLocationYalms,
    // 条目生成时刻毫秒。
    long OccurredAtMs,
    // 状态机状态。
    ExecutionHistoryState State,
    // 确认证据。
    ExecutionEvidenceKind Evidence)
{
    /// <summary>
    /// **生效时刻**（战斗毫秒）；未知为 <see cref="UnknownEffectiveAtMs"/>。
    ///
    /// <para>
    /// 三时刻链（提交 / 生效 / 确认）在宿主 → 包 → 规划状态这条路上，此前**中段是缺的**：
    /// <see cref="OccurredAtMs"/> 是"这条记录生成的时刻"，它随记录种类变（提交那条是提交时刻、
    /// 确认那条是确认时刻），所以**不能**当生效时刻用。缺了它，规划侧只能把生效时刻
    /// 猜成提交时刻或者留未知，而两者都不是事实。
    /// </para>
    /// <para>
    /// <b>具名 init 属性、不占位置参数</b>：位置参数一改，按旧形状编译的调用方
    /// （含反序列化与解构）会在运行期对不上。这也是本仓对公开值类型的既定做法
    /// （见 `PlanOracleStatistics` 的具名 init 系列、`JobGaugePayload` 的 20 个具名 init）。
    /// </para>
    /// </summary>
    public long EffectiveAtMs { get; init; } = UnknownEffectiveAtMs;

    /// <summary>生效时刻未知时的哨兵值（与规划侧 `PlannerClock.UnknownMs` 同一个值）。</summary>
    public const long UnknownEffectiveAtMs = long.MinValue;
}

/// <summary>执行历史（有界保留，空即没有近期记录）。</summary>
public readonly record struct ExecutionHistory(
    // 历史条目；仅当前 callback 内有效。
    ReadOnlyMemory<ExecutionHistoryEntry> Entries,
    // 最早保留条目的时刻（截断窗口）；0 表示不裁剪。
    long CutoffMs = 0);

/// <summary>仅从指定证据状态查询近期动作；Submitted 不会被当作 Confirmed。</summary>
public readonly record struct RecentActionUse(
    // 最近一条 Submitted 记录；无则为 null。
    ExecutionHistoryEntry? Submitted,
    // 最近一条 Confirmed 记录；无则为 null。
    ExecutionHistoryEntry? Confirmed)
{
    /// <summary>在历史中查找某动作 sinceMs 之后最新的提交/确认记录。</summary>
    public static RecentActionUse Find(ExecutionHistory history, ActionCatalogKey actionKey, long sinceMs)
    {
        ExecutionHistoryEntry? submitted = null, confirmed = null;
        foreach (var entry in history.Entries.Span)
        {
            if (entry.ActionKey != actionKey || entry.OccurredAtMs < sinceMs) continue;
            if (entry.State == ExecutionHistoryState.Submitted && (submitted is null || entry.Sequence > submitted.Value.Sequence)) submitted = entry;
            if (entry.State == ExecutionHistoryState.Confirmed && (confirmed is null || entry.Sequence > confirmed.Value.Sequence)) confirmed = entry;
        }
        return new(submitted, confirmed);
    }
}
