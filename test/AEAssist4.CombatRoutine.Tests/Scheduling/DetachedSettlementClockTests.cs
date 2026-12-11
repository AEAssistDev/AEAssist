using AEAssist4.CombatRoutine.Contracts;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 分离结算（detach）时间戳回归测试：stop / reload / 换 scope 在帧边界结算在途 attempt 时使用最后已知帧时间。
// 观测点为 scheduler.LastFrame（PackageView 在 ExecuteFrame 结算后组装），切片原地覆写故需在帧内取为标量。
public sealed class DetachedSettlementClockTests
{
    [Fact]
    public void StopSettlesInFlightAttemptAtTheLastKnownFrameTimestamp()
    {
        var harness = new Harness();
        var scheduler = new CombatScheduler(false);
        var rotation = SubmittingRotation();

        var submitted = harness.Run(scheduler, rotation, 12_345);
        Assert.NotNull(submitted);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        // 中间推进一帧但不停止：`Stop()` 读取最后已知帧时间，使该帧成为取消结算时刻的来源。
        harness.Run(scheduler, rotation, 12_500);
        scheduler.Stop();
        // 再推一帧以重新组装 `LastFrame` 观测 ledger；`_lastFrameMs` 在 `CombatScheduler.ExecuteFrame` 的执行门前更新，
        // 而不影响 `Stop()` 已先写入的取消结算时刻。
        harness.Run(scheduler, rotation, 20_000, active: false);

        // 帧时间轴上最后一次已知的时间就是停止前那一帧。写 0 等于宣称"这次取消发生在插件启动那一刻"。
        var observation = harness.Observe(scheduler);
        var terminal = observation.TerminalOf(submitted.Value);
        Assert.NotNull(terminal);
        Assert.Equal(ExecutionHistoryState.Cancelled, terminal.Value.State);
        Assert.Equal(12_500, terminal.Value.OccurredAtMs);
    }

    [Fact]
    public void ReloadSettlesInFlightAttemptAtTheLastKnownFrameTimestamp()
    {
        var harness = new Harness();
        var scheduler = new CombatScheduler(false);
        var rotation = SubmittingRotation();

        var submitted = harness.Run(scheduler, rotation, 20_000);
        Assert.NotNull(submitted);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        scheduler.UnloadPublication();
        scheduler.InstallPublication(NoDecisionRotation());
        harness.Run(scheduler, rotation, 30_000, active: false);

        var terminal = harness.Observe(scheduler).TerminalOf(submitted.Value);
        Assert.NotNull(terminal);
        Assert.Equal(ExecutionHistoryState.Cancelled, terminal.Value.State);
        Assert.Equal(20_000, terminal.Value.OccurredAtMs);
    }

    [Fact]
    public void ScopeChangeSettlesInFlightAttemptAtTheLastKnownFrameTimestamp()
    {
        // 换 scope 取上一帧最后已知时间：`ObserveScope` 在 `CombatScheduler.ExecuteFrame` 中先于 `_lastFrameMs` 更新。
        var harness = new Harness();
        var scheduler = new CombatScheduler(false);
        var rotation = SubmittingRotation();

        var submitted = harness.Run(scheduler, rotation, 12_345);
        Assert.NotNull(submitted);
        Assert.Equal(ActionAttemptState.Submitted, Assert.Single(scheduler.Attempts).State);

        // 运行时会话号变了 = 换号/宿主重启：调度器在帧头判定为 scope 变更并取消在途 attempt。
        harness.RuntimeSessionId = 2;
        harness.Run(scheduler, rotation, 13_000);
        Assert.Equal((ulong)2, scheduler.LastFrame.Header.RuntimeSessionId);

        var terminal = harness.Observe(scheduler).TerminalOf(submitted.Value);
        Assert.NotNull(terminal);
        Assert.Equal(ExecutionHistoryState.Cancelled, terminal.Value.State);
        Assert.Equal(12_345, terminal.Value.OccurredAtMs);
    }

    [Fact]
    public void ExecutionHistoryCutoffFollowsTheFrameClockAcrossDetachedSettlements()
    {
        // 跑满 64 条容量观察 CutoffMs 推进：分离结算若误写 0，0 时刻条目会滞留窗口内并拖偏 CutoffMs。
        var harness = new Harness();
        var scheduler = new CombatScheduler(false);
        var rotation = AlwaysSubmittingRotation();
        var cycleMs = 100_000L;

        for (var cycle = 0; cycle < 50; cycle++)
        {
            harness.Run(scheduler, rotation, cycleMs);
            harness.Run(scheduler, rotation, cycleMs + 100);
            scheduler.Stop();
            // 推一帧以重新组装 `LastFrame` 观测 ledger，不改写 `Stop()` 已记录的 +100 取消时刻。
            harness.Run(scheduler, rotation, cycleMs + 200, active: false);
            scheduler.Resume();
            cycleMs += 1_000;
        }

        var observation = harness.Observe(scheduler);
        // 先断言不含 0 时刻（首帧即 100_000），再核对末次取消时刻与满容量计数。
        Assert.DoesNotContain(0L, observation.Times);
        // 最后一轮 cycleMs=149_000，Stop 取消时刻为 149_100；CutoffMs 应落在当前时间轴范围内。
        Assert.Equal(149_100, observation.LastCancelledAtMs);
        Assert.Equal(64, observation.Count);
        Assert.InRange(observation.CutoffMs, 100_000, 149_100);
    }

    // 只在第一帧提交一发的 rotation：之后一直无决策，让那一发留在在途状态等分离结算来收。
    private static HarnessRotation SubmittingRotation()
    {
        var submitted = false;
        return new HarnessRotation(
            [new("resolver", ResolverLane.Ogcd)],
            _ =>
            {
                if (submitted) return ResolverResult.NoDecision;
                submitted = true;
                return IntentBuild.Ogcd(new ActionCatalogKey("action-10"), target: ActionTarget.Self);
            });
    }

    private static HarnessRotation NoDecisionRotation() => new([], _ => ResolverResult.NoDecision);

    // 每帧都提交一发的 rotation：用来把执行历史推过容量。
    private static HarnessRotation AlwaysSubmittingRotation() => new(
        [new("resolver", ResolverLane.Ogcd)],
        _ => IntentBuild.Ogcd(new ActionCatalogKey("action-10"), target: ActionTarget.Self));

    // 一帧之后的执行历史读数：就地从历史里取出的标量，不含任何跨帧存活的切片。
    private sealed class HistoryReading
    {
        private readonly Dictionary<AttemptId, ExecutionHistoryEntry> _terminal = [];

        public HistoryReading(ExecutionHistory history)
        {
            CutoffMs = history.CutoffMs;
            var entries = history.Entries.Span;
            Count = entries.Length;
            Times = new long[entries.Length];
            for (var index = 0; index < entries.Length; index++)
            {
                var entry = entries[index];
                Times[index] = entry.OccurredAtMs;
                if (entry.State == ExecutionHistoryState.Cancelled && entry.OccurredAtMs >= LastCancelledAtMs)
                    LastCancelledAtMs = entry.OccurredAtMs;
                if (entry.State != ExecutionHistoryState.Submitted)
                    _terminal[entry.AttemptId] = entry;
            }
        }

        public long CutoffMs { get; }
        public int Count { get; }
        public long LastCancelledAtMs { get; private set; } = long.MinValue;
        // 窗口里每条记录的时刻，供"有没有 0 时刻的条目"这类断言用。
        public long[] Times { get; }

        // 指定 attempt 的结束态记录；那一发还在途时返回 null。
        public ExecutionHistoryEntry? TerminalOf(AttemptId id) => _terminal.TryGetValue(id, out var entry) ? entry : null;
    }

    // 夹具：自带来源与发布器的帧生产点，帧头里的运行时会话号可改（换 scope 那一条要用）。
    private sealed class Harness
    {
        private readonly Source _source = new();
        private readonly CombatFramePublisher _publisher;

        public Harness() => _publisher = new CombatFramePublisher(_source, new TargetMemory(), eventCapacity: 16);

        public ulong RuntimeSessionId { get => _source.RuntimeSessionId; set => _source.RuntimeSessionId = value; }

        // 发一帧 → 执行一帧，返回本帧那次提交的 attempt id（没提交则为 null）。
        // 宿主事实与帧时间戳取同一个值：调度链上没有第二个时钟。
        public AttemptId? Run(CombatScheduler scheduler, IRotationCallbackHost? rotation, long nowMs, bool active = true)
        {
            _source.NowMs = nowMs;
            AttemptId? submitted = null;
            Assert.True(_publisher.TryPublish(frame =>
            {
                submitted = scheduler.ExecuteFrame(frame, State(nowMs), new HarnessExecutionHost(), rotation, active, false).AttemptId;
            }));
            return submitted;
        }

        public HistoryReading Observe(CombatScheduler scheduler) => new(scheduler.LastFrame.ExecutionHistory);

        private static ExecutionHostState State(long nowMs) => new(nowMs, 7, 1000, 2500, 0, false);

        private sealed class Source : ICombatFrameSnapshotSource
        {
            public long NowMs;
            public ulong RuntimeSessionId = 1;
            public long MonotonicTimeMs => NowMs;
            public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, RuntimeSessionId);
            public PlayerSnapshot? ReadPlayer() => new(7, JobId.Bard, 100, default, 0, 100, 100, 10_000, 10_000, InCombat: true, CurrentTargetObjectId: 7);
            public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count) { count = 0; return true; }
            public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
            public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
            public int CopyEvents(long windowStartMs, long windowEndMs, Span<CombatEvent> destination, out EventLoss loss)
            {
                loss = new(EventLossKind.Complete, null);
                return 0;
            }
        }
    }
}
