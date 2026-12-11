using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
// 逐类型别名，避免把 MemApi 的 ActionKind 引进来源自 Contracts 的同名枚举歧义。
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;

namespace AEAssist4.CombatRoutine;

// 外部插队请求：Forced 赢过一切并可选打断 Plan（如 hotkey 应急、时间轴传入的强制动作），
// High 在 Plan 之后、Resolver 之前。请求有界（容量满结构化拒绝）、带 TTL/deadline/替换键，
// 生命周期历史有界保留。队列只管存储与选择；会话/目录校验与目标锁定由编排层完成后入队。
internal sealed record PendingPriorityRequest(
    RequestId Id,
    PackageSessionKey OwnerSession,
    long Epoch,
    long CreationSequence,
    PriorityRequestTemplate Template,
    ActionIntent Intent,
    uint ActualId,
    ResolvedActionTarget Frozen,
    long CreatedAtMs,
    long ExpiresAtMs)
{
    public bool RequiresBurst { get; init; }
    public bool IsOffensiveAoe { get; init; }
}

// 优先级请求队列：有界存储、选择与过期，历史有界保留。
internal sealed class PriorityRequestQueue
{
    private readonly List<PendingPriorityRequest> _requests = [];
    private readonly BoundedHistory<PriorityRequestHistoryEntry> _history;
    private readonly Dictionary<AttemptId, RequestId> _attemptBindings = [];
    private long _requestSequence;
    private long _creationSequence;
    private long _historySequence;

    public PriorityRequestQueue(int historyCapacity) => _history = new(historyCapacity);

    public bool IsFull => _requests.Count >= Capacity;
    public PriorityRequestHistory Snapshot() => new(_history.Snapshot());
    public long NextRequestSequence() => ++_requestSequence;
    public long NextCreationSequence() => ++_creationSequence;

    // 请求容量（与宿主 profile 一致的有界值）。
    public const int Capacity = 64;

    public void Enqueue(PendingPriorityRequest request)
    {
        _requests.Add(request);
        Record(request, PriorityRequestHistoryState.Pending, ContractErrorCode.None, request.CreatedAtMs);
    }

    // 替换语义：同 owner + replacementKey 的存活请求被新请求原子顶替。
    public int FindReplacement(PackageSessionKey ownerSession, string replacementKey)
    {
        for (var index = 0; index < _requests.Count; index++)
        {
            var request = _requests[index];
            if (request.OwnerSession == ownerSession && request.Template.ReplacementKey == replacementKey)
                return index;
        }
        return -1;
    }

    // 选择：lane 升序 → 类别内 priority 降序 → 创建序（FIFO）→ id；仅放行当前窗口允许的请求。
    public PendingPriorityRequest? Select(PriorityClass priorityClass, ExecutionWindow window, ICombatFrame? frame = null,
        CastSubmissionGate castGate = default)
    {
        PendingPriorityRequest? selected = null;
        for (var index = 0; index < _requests.Count; index++)
        {
            var candidate = _requests[index];
            if (candidate.Template.PriorityClass != priorityClass || !ExecutionWindowGates.Allows(candidate.Intent, window)
                || frame is not null && castGate.Blocks(frame, candidate.Intent))
                continue;
            if (selected is null || Compare(candidate, selected) < 0)
                selected = candidate;
        }
        return selected;
    }

    public void Expire(long nowMs)
    {
        for (var index = _requests.Count - 1; index >= 0; index--)
            if (_requests[index].ExpiresAtMs <= nowMs || _requests[index].Template.DeadlineMs is { } deadline && deadline <= nowMs)
                TerminalAt(index, PriorityRequestHistoryState.Expired, ContractErrorCode.DeadlineExpired, nowMs);
    }

    public void CancelDisabledActions(long nowMs, bool burstDisabled, bool aoeDisabled)
    {
        for (var index = _requests.Count - 1; index >= 0; index--)
        {
            var request = _requests[index];
            if (burstDisabled && request.RequiresBurst)
                TerminalAt(index, PriorityRequestHistoryState.Cancelled, ContractErrorCode.BurstDisabled, nowMs);
            else if (aoeDisabled && request.IsOffensiveAoe)
                TerminalAt(index, PriorityRequestHistoryState.Cancelled, ContractErrorCode.AoeDisabled, nowMs);
        }
    }

    public void Clear(PriorityRequestHistoryState state, ContractErrorCode error, long nowMs)
    {
        for (var index = _requests.Count - 1; index >= 0; index--)
            TerminalAt(index, state, error, nowMs);
        _attemptBindings.Clear();
    }

    public void BindAttempt(AttemptId attemptId, RequestId requestId) => _attemptBindings[attemptId] = requestId;

    // attempt 结束时取回它绑定的请求 id（取出即解绑；一个 attempt 恰好结束一次）。
    public RequestId? TakeBound(AttemptId attemptId) => _attemptBindings.Remove(attemptId, out var requestId) ? requestId : null;

    // attempt 结束写入请求历史（AttemptTerminal 一步）。
    public void RecordAttemptTerminal(RequestId requestId, ActionAttemptState state, long occurredAtMs)
    {
        var items = _history.Items;
        for (var index = items.Count - 1; index >= 0; index--)
        {
            var entry = items[index];
            if (entry.RequestId != requestId)
                continue;
            _history.Add(entry with { Sequence = ++_historySequence, State = PriorityRequestHistoryState.AttemptTerminal, OccurredAtMs = occurredAtMs, AttemptState = state });
            return;
        }
    }

    public void RecordSelected(PendingPriorityRequest request, long nowMs) => Record(request, PriorityRequestHistoryState.Selected, ContractErrorCode.None, nowMs);
    public void RecordSubmitted(PendingPriorityRequest request, long nowMs) => Record(request, PriorityRequestHistoryState.Submitted, ContractErrorCode.None, nowMs);

    public int IndexOf(RequestId id)
    {
        for (var index = 0; index < _requests.Count; index++)
            if (_requests[index].Id == id)
                return index;
        return -1;
    }

    public PackageSessionKey OwnerSessionAt(int index) => _requests[index].OwnerSession;

    public void Remove(RequestId id)
    {
        for (var index = 0; index < _requests.Count; index++)
            if (_requests[index].Id == id)
            {
                _requests.RemoveAt(index);
                return;
            }
    }

    public void Terminal(RequestId id, PriorityRequestHistoryState state, ContractErrorCode error, long nowMs)
    {
        for (var index = 0; index < _requests.Count; index++)
            if (_requests[index].Id == id)
            {
                TerminalAt(index, state, error, nowMs);
                return;
            }
    }

    // 结束指定位置的请求（含历史记录）；替换/取消/验证失败路径由编排层调用。
    public void TerminalAt(int index, PriorityRequestHistoryState state, ContractErrorCode error, long nowMs)
    {
        Record(_requests[index], state, error, nowMs);
        _requests.RemoveAt(index);
    }

    private void Record(PendingPriorityRequest request, PriorityRequestHistoryState state, ContractErrorCode error, long nowMs) =>
        _history.Add(new(++_historySequence, request.Id, request.Template.SourceKey, request.Template.ActionKey, state, nowMs, error, request.Frozen.Kind == ResolvedActionTargetKind.ObjectId ? request.Frozen.ObjectId : null, request.Frozen.Kind == ResolvedActionTargetKind.Location ? request.Frozen.Location : null));

    private static int Compare(PendingPriorityRequest left, PendingPriorityRequest right)
    {
        var lane = left.Template.Lane.CompareTo(right.Template.Lane);
        if (lane != 0)
            return lane;
        var priority = right.Template.Priority.CompareTo(left.Template.Priority);
        if (priority != 0)
            return priority;
        var creation = left.CreationSequence.CompareTo(right.CreationSequence);
        return creation != 0 ? creation : left.Id.Value.CompareTo(right.Id.Value);
    }
}
