using AEAssist4.CombatRoutine.Contracts;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;
using ResolvedActionTargetKind = AEAssist4.Framework.MemApi.ResolvedActionTargetKind;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 调度器测试用的帧来源与执行宿主替身。
// `Host` 为可编程执行宿主；`Source` 为默认空分区 + 诗人量谱帧来源（可选覆写遭遇快照）；
// `ItemSource` 为道具确认提供"持有 + 指定复唱剩余"快照；`CountdownSource` 额外上报倒计时剩余。

public sealed class Host : IActionExecutionHost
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

// 默认帧来源：空分区 + 空手诗人量谱。
public sealed class Source(IReadOnlyList<CombatEvent> events, long nowMs, EncounterSnapshot? encounter = null) : ICombatFrameSnapshotSource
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
    public bool TryReadEncounter(out EncounterSnapshot snapshot)
    {
        // 未显式给出快照时保持"读不到"，让调用方看到 Unknown，而不是伪造一个进战/脱战状态。
        snapshot = encounter ?? default;
        return encounter is not null;
    }
}

// 道具确认通道测试用：把配置进来的每个条目都变成"持有 + 指定复唱剩余"的快照。
public sealed class ItemSource(long nowMs, long itemCooldownMs) : ICombatFrameSnapshotSource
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

// 倒计时场景帧来源：仅 Encounter 分区上报指定倒计时剩余，其余分区与 Source 一致。
public sealed class CountdownSource(long nowMs, long? countdownMs) : ICombatFrameSnapshotSource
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
        // 非战斗中且仅含倒计时：模拟开怪前倒计时窗口；区域与副本给非零固定值以满足 TryActivateOpener 前置条件。
        encounter = new EncounterSnapshot(false, null, countdownMs, 1, null, DutyState.None, 0, false, false, null, null)
        {
            IsBetweenAreas = false
        };
        return true;
    }
}
