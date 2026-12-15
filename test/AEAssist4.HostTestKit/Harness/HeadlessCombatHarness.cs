using AEAssist4.CombatRoutine.Contracts;
using System.Runtime.InteropServices;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;

namespace AEAssist4.CombatRoutine.Tests;

// 无头战斗测试夹具：内存 Source + CombatFramePublisher，驱动 scheduler 逐帧执行。
public sealed class HeadlessCombatHarness
{
    // 夹具里"用户已经配好的爆发药"物品 id。真实宿主按玩家职业查用户设置得出，
    // 夹具没有配置系统，就用它模拟"配过药"的情形：药水条目的 CanonicalId 声明为 0，
    // 靠这里填进 ResolvedId 才可用——与 MemApiCombatFrameSnapshotSource 的解析语义一致。
    public const uint ResolvedPotionItemId = 49235;

    private readonly Source _source = new();
    private readonly CombatFramePublisher _publisher;

    public HeadlessCombatHarness(int eventCapacity = 128)
    {
        _publisher = new CombatFramePublisher(_source, new TargetMemory(), eventCapacity: eventCapacity);
    }

    public long NowMs { get => _source.NowMs; set => _source.NowMs = value; }
    // 运行时会话号（登录会话身份）。换号 / 宿主重启由它表达，可写是为了让"跨会话必须作废"这条能测。
    public ulong RuntimeSessionId { get => _source.RuntimeSessionId; set => _source.RuntimeSessionId = value; }
    public List<CombatEvent> Events => _source.Events;
    public List<EntitySnapshot> Entities => _source.Entities;
    public List<PartyMemberSnapshot> Party => _source.Party;
    public List<StatusSnapshot> Statuses => _source.Statuses;
    public PlayerSnapshot? Player { get => _source.Player; set => _source.Player = value; }
    public CurrentTargetSnapshot CurrentTarget { get => _source.CurrentTarget; set => _source.CurrentTarget = value; }
    public JobGaugePayload? Gauge { get => _source.Gauge; set => _source.Gauge = value; }
    public EncounterSnapshot Encounter { get => _source.Encounter; set => _source.Encounter = value; }
    public EventLoss EventLoss { get => _source.EventLoss; set => _source.EventLoss = value; }
    // 跳帧诊断：断言"采样不连贯 → 本帧未发布"时使用。
    public FramePublishDiagnostics Diagnostics => _publisher.Diagnostics;

    public long ConfigureActions(IReadOnlyList<ActionSamplerEntry> entries) => _publisher.ConfigureActions(entries);

    public bool Publish(Action<CombatFrame> callback) => _publisher.TryPublish(callback);

    public AEAssist4.CombatRoutine.Contracts.ActionExecutionResult Execute(
        CombatScheduler scheduler,
        HarnessExecutionHost host,
        IRotationCallbackHost? rotation = null,
        ExecutionHostState? state = null,
        bool enabled = true,
        bool paused = false)
    {
        Publish(frame => scheduler.ExecuteFrame(frame, state ?? OpenState(), host, rotation, enabled, paused));
        return scheduler.LastResult;
    }

    public ExecutionHostState OpenState() => new(NowMs, 7, 1000, 2500, 0, false);

    private sealed class Source : ICombatFrameSnapshotSource
    {
        public long NowMs = 100;
        public List<CombatEvent> Events { get; } = [];
        public List<EntitySnapshot> Entities { get; } = [new(7, 1, CombatEntityCategory.Hostile, default, 1, 0, null, null, null, null, true, null, false, null, null, null, null, null, null)];
        public List<PartyMemberSnapshot> Party { get; } = [new(1, 1, JobId.Bard, 100, 100, 100, 10_000, 10_000, false) { HitboxRadiusYalms = 0.5f }];
        public List<StatusSnapshot> Statuses { get; } = [];
        public PlayerSnapshot? Player = new(1, JobId.Bard, 100, default, 0, 100, 100, 10_000, 10_000, IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null, IsDead: false, InCombat: true, CurrentTargetObjectId: 7) { HitboxRadiusYalms = 0.5f };
        public CurrentTargetSnapshot CurrentTarget = new(7);
        public JobGaugePayload? Gauge = new(JobGaugeKind.Bard, 1, new BardGauge(BardSong.None, 0, 0, 0, BardCoda.None, BardCoda.None, BardCoda.None));
        public EncounterSnapshot Encounter = new(true, 10_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        public EventLoss EventLoss = new(EventLossKind.Complete, null);
        public ulong RuntimeSessionId = 1;
        public long MonotonicTimeMs => NowMs;
        public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, RuntimeSessionId);
        public PlayerSnapshot? ReadPlayer() => Player;
        public bool TryReadCurrentTarget(out CurrentTargetSnapshot target) { target = CurrentTarget; return true; }
        public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) => Copy(Entities, destination, out count);
        public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) => Copy(Party, destination, out count);
        public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) => Copy(Statuses, destination, out count);
        public int CopyEvents(long startExclusiveMs, long endInclusiveMs, Span<CombatEvent> destination, out EventLoss loss)
        {
            loss = EventLoss;
            CollectionsMarshal.AsSpan(Events).CopyTo(destination);
            return Events.Count;
        }
        public bool TryReadGauge(out JobGaugePayload gauge) { gauge = Gauge ?? default; return Gauge is not null; }
        public bool TryReadEncounter(out EncounterSnapshot encounter) { encounter = Encounter; return true; }
        public bool TryCopyActionStates(ReadOnlySpan<ActionSamplerEntry> entries, Span<ActionStateSnapshot> destination, out int count)
        {
            count = entries.Length;
            for (var index = 0; index < entries.Length; index++)
            {
                var entry = entries[index];
                var resolved = entry.Kind == (byte)ActionKind.Potion && entry.CanonicalId == 0
                    ? ResolvedPotionItemId
                    : entry.CanonicalId;
                destination[index] = new(entry.Key, Availability.Available, entry.CanonicalId, resolved, true, true, 120_000, 0, 1, 1, 0, 0, 600, 0, 25, (ActionTargetCompatibility)entry.TargetCompatibility);
            }
            return true;
        }
        private static bool Copy<T>(List<T> values, Span<T> destination, out int count)
        {
            count = values.Count;
            CollectionsMarshal.AsSpan(values).Slice(0, Math.Min(values.Count, destination.Length)).CopyTo(destination);
            return true;
        }
    }
}
