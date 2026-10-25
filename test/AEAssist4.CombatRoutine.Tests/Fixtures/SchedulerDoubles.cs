using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器测试的帧来源与执行宿主替身（S16，从 `CombatSchedulerTests` 提出）。
//
// 四个类型各管一件事：`Host` 是可编程的执行宿主（接受/拒绝、校验错误码、目标、请求计数）；
// `Source` 是"空分区 + 一张诗人量谱"的默认帧来源；`ItemSource` 让每个采样条目都报
// "持有 + 指定复唱剩余"（道具确认通道要这一个事实）；`CountdownSource` 只多一个
// `Encounter.CountdownRemainingMs`，其余分区保持与 `Source` 同形——免得测试结论被别的分区差异带偏。

internal sealed class Host : IActionExecutionHost
{
    public bool Accept { get; set; } = true;
    public ContractErrorCode Validation { get; set; }
    public ResolvedActionTarget Target { get; set; } = ResolvedActionTarget.ForObjectId(7);
    public ResolvedActionTarget RequestTarget { get; private set; }
    public int Requests { get; private set; }
    public Action? OnRequest { get; set; }
    public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => new(ContractErrorCode.None, uint.Parse(intent.ActionKey.Value.AsSpan(7)), Target);
    public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target) => Validation;
    public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target) { Requests++; RequestTarget = target; OnRequest?.Invoke(); return Accept; }
}

internal sealed class Source(IReadOnlyList<CombatEvent> events, long nowMs) : ICombatFrameSnapshotSource
{
    public long MonotonicTimeMs => nowMs;
    public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
    public PlayerSnapshot? ReadPlayer() => new(7, null, null, default, 0, 100, 100, null, null);
    public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return true; }
    public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
    public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
    public int CopyEvents(long start, long end, Span<CombatEvent> destination, out EventLoss loss) { loss = new(EventLossKind.Complete, null); for (var i = 0; i < events.Count; i++) destination[i] = events[i]; return events.Count; }
    public bool TryReadGauge(out JobGaugePayload gauge) { gauge = new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None)); return true; }
    public bool TryReadActionState(out ActionStateSnapshot state) { state = default; return true; }
}

// 道具确认通道测试用：把配置进来的每个条目都变成"持有 + 指定复唱剩余"的快照。
internal sealed class ItemSource(long nowMs, long itemCooldownMs) : ICombatFrameSnapshotSource
{
    public long MonotonicTimeMs => nowMs;
    public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
    public PlayerSnapshot? ReadPlayer() => new(7, null, null, default, 0, 100, 100, null, null);
    public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return true; }
    public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
    public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
    public int CopyEvents(long start, long end, Span<CombatEvent> destination, out EventLoss loss) { loss = new(EventLossKind.Complete, null); return 0; }
    public bool TryReadGauge(out JobGaugePayload gauge) { gauge = new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None)); return true; }
    public bool TryCopyActionStates(ReadOnlySpan<ActionSamplerEntry> entries, Span<ActionStateSnapshot> destination, out int count)
    {
        count = 0;
        foreach (var entry in entries)
            destination[count++] = ItemState(entry.Key, itemCooldownMs);
        return true;
    }
}

// 倒计时场景用：只有 `Encounter` 分区与 `Source` 不同——报出调用方指定的倒计时剩余。
// 其余分区保持与 `Source` 同形，免得测试结论被别的分区差异带偏。
internal sealed class CountdownSource(long nowMs, long? countdownMs) : ICombatFrameSnapshotSource
{
    public long MonotonicTimeMs => nowMs;
    public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
    public PlayerSnapshot? ReadPlayer() => new(7, null, null, default, 0, 100, 100, null, null);
    public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return true; }
    public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
    public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
    public int CopyEvents(long start, long end, Span<CombatEvent> destination, out EventLoss loss) { loss = new(EventLossKind.Complete, null); return 0; }
    public bool TryReadGauge(out JobGaugePayload gauge) { gauge = new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None)); return true; }
    public bool TryReadEncounter(out EncounterSnapshot encounter)
    {
        // 不在战斗中、只有倒计时——正是"倒计时开怪前"那个窗口。区域与副本状态给固定值，
        // 因为 `TryActivateOpener` 要求 territory/runtime 非零才会激活。
        encounter = new EncounterSnapshot(false, null, countdownMs, 1, null, DutyState.None, 0, false, false, null, null)
        {
            IsBetweenAreas = false
        };
        return true;
    }
}
