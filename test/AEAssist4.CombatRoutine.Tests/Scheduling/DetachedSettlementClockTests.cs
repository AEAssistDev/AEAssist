using AEAssist4.CombatRoutine.Contracts;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 分离结算（detach）的时间戳回归网。
//
// stop / reload / 换 scope 这三条路径在帧的边界上结算在途 attempt：那一刻没有"当前帧"，
// 但它们仍然落在帧时间轴上，用的是**最后一次已知的帧时间**。以前这三条路径把结算上下文设成
// `default(CombatFrame)`，于是 OccurredAtMs 写成 0——不是"没有时间"，而是"插件启动那一刻"。
// 后果落在执行历史上：那些 0 时刻的条目会长期留在窗口里（每次被挤掉的都是常规提交），
// 而 CutoffMs 是"已被挤掉的最旧时刻"，于是它被拖到真实时间之前。实测（见下面那条 cutoff 用例）
// 缺陷版本是 117_000 / 队头 118_000 / 当帧 149_100——**不是**"永远停在 0"：
// 那要求整段历史里一条带真实时刻的记录都没被挤掉。而 CutoffMs 正是作者用来区分
// "这段时间查不到 ≠ 这段时间没发生"的那个值（见 ExecutionHistory.CutoffMs 的注释）。
//
// 观测点是 `scheduler.LastFrame`，不是帧回调收到的那一份：回调收到的是本帧**结算之前**的视图
// （`PackageView` 在 `ExecuteFrame` 的 `Settle` 之后才组装），所以那份历史里看不到本次结算。
// 注意 `LastFrame` 里那份历史**会过期而不是被改写**，但"怎么过期"在 2026-10-30 变了，读它的人必须知道：
// `BoundedHistory.Snapshot()` 过去在版本变化时**新分配一个数组**，旧帧那个 `ReadOnlyMemory` 从此冻结在
// 旧内容上；现在它**原地覆写同一块预分配缓冲**（理由见 `BoundedHistory.Snapshot()` 的注释——按条目
// 长度新分配把 `Submitted weave reservation` 一档抬到 9.31 B/frame，越基线 193.8%）。
// 于是跨帧留着那个 `ReadOnlyMemory` 会读到**新内容**而不是旧内容。两种行为都不是可依赖的保证：
// 契约本来就要求作者只在当前回调内读帧（`FrameView` 的类注释）。本条纪律因此收得更紧，
// 也正是下面 `HistoryReading` 的做法——**要留下的证据在帧内就取成标量**（它把时刻抄进 `Times`、
// 把结束态抄进 `_terminal`，一个切片都不留）。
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

        // 中间再走一帧、但不在这一帧上停：`Stop()` 读的是"最后一次已知的帧时间"，所以那一帧才是
        // 结算时刻的来源。没有它，这一条断言区分不出"读到了最后一次已知时间"和"刚好把提交那一帧
        // 的时间记在别处又碰上"。
        harness.Run(scheduler, rotation, 12_500);
        scheduler.Stop();
        // 这一帧的作用是**观测**：`Stop()` 在调用当时就把取消写进 ledger 了，但那份历史只有
        // `ExecuteFrame` 里重新组装 `LastFrame` 时才看得到，所以要再走一帧才读得出来。
        // （时间当然也往前走了，只是那与这条断言无关。）
        //
        // 顺带把口径说清楚，免得留下一个错的印象：**停止之后 `_lastFrameMs` 照样跟着帧往前走**——
        // 它赋值在 `CombatScheduler.cs:327`，在执行门（`:333`）**之前**，paused/stopped/disabled 都拦不住它。
        // 所以这条断言钉的是"结算时刻来自写入的那一刻"，不是"停止后字段冻住了"：真正的保证在
        // `Stop()` 的写序上（先 `_settleAtMs = _lastFrameMs` 再 `CancelSubmitted`），与这一帧无关。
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
        // 换 scope 定义的是"**上一帧**最后一次已知的时间"，不是发现变更的那一帧：`ObserveScope` 是
        // `ExecuteFrame` 的第一步，而 `_lastFrameMs`（连同 `LastFrame`）在它之后才更新——这两行是
        // 同一个站点，故意如此。这条断言把那个口径钉住：谁把更新时间挪到 `ObserveScope` 之前，它就会红。
        // 口径本身也是对的：那一发的提交发生在旧 scope 的那一帧上，写新一帧的时间等于宣称它活到了新 scope。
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
        // CutoffMs 只在历史条目被挤出窗口时才推进，所以要跑过容量（64 条）才看得见。
        // 这里的 rotation **每帧都提交一发**（每帧一条 Submitted），每轮另外产生一条分离结算的
        // Cancelled；50 轮足够把窗口推过好几圈。缺陷形态是分离结算写 0：那些 0 时刻的条目会一直留在
        // 窗口里（每次被挤掉的都是常规提交），窗口里于是混着一片"插件启动那一刻"的记录，
        // cutoff 也被拖到真实时间之前——"查不到 ≠ 没发生"这句话就再也说不出来了。
        var harness = new Harness();
        var scheduler = new CombatScheduler(false);
        var rotation = AlwaysSubmittingRotation();
        var cycleMs = 100_000L;

        for (var cycle = 0; cycle < 50; cycle++)
        {
            harness.Run(scheduler, rotation, cycleMs);
            harness.Run(scheduler, rotation, cycleMs + 100);
            scheduler.Stop();
            // 同样是**观测**用的一帧：`Stop()` 已经把取消写在中间那一帧的时刻（+100）上了，
            // 但 ledger 的历史要等这一帧的 `ExecuteFrame` 重新组装 `LastFrame` 才读得到。
            // 停止之后 `_lastFrameMs` 自己会跟着这一帧（+200）往前走——它赋值在执行门之前——
            // 所以这一帧不改变已写入的取消时刻，只是让我们能看到它。
            harness.Run(scheduler, rotation, cycleMs + 200, active: false);
            scheduler.Resume();
            cycleMs += 1_000;
        }

        var observation = harness.Observe(scheduler);
        // 断言顺序是有意的：**"窗口里不许有 0 时刻的条目"放在最前**，因为它是这个缺陷的直接证据。
        // 反过来的话（先断 `LastCancelledAtMs`）分离结算一写 0，前面那条就先抛，
        // `DoesNotContain` 根本不会被执行——失败信息会变成"某个时刻不对"，而不是"0 时刻的条目还在窗口里"，
        // 而且"这条用例真的覆盖了 0 时刻"这件事就没被验证过。
        // 一、窗口里**任何**条目都不许是 0 时刻。分离结算写 0 的话，窗口里会积一片 0 时刻的条目；
        //     本用例第一帧就已经是 100_000（帧时间戳是"插件启动以来"，不是 0 起点），所以这里出现 0
        //     只可能是缺陷。**实测**（把源码改动 stash 掉重跑）：50 轮之后窗口里有 32 条 0 时刻的条目。
        Assert.DoesNotContain(0L, observation.Times);
        // 最后一轮是 `cycleMs = 149_000`（循环末尾才加 1_000），那次 Stop 的取消带着 149_100。
        Assert.Equal(149_100, observation.LastCancelledAtMs);
        // 历史已经真的被裁剪过（满容量），所以后面几条不是空转。
        Assert.Equal(64, observation.Count);
        // 二、cutoff 本身也要跟着帧时间轴走。**它不等于队头**：窗口里的时刻不保证单调
        //     （分离结算与常规提交交错写），所以 cutoff 可以落后于队头。**实测**：缺陷版本 117_000、
        //     修复后 117_100（队头 118_000 / 当帧 149_100）。所以这个缺陷真实的形状不是"永远停在 0"——
        //     只有整段历史里一条带真实时刻的记录都没被挤掉时才会那样；这里被挤掉的多数是常规提交，
        //     于是 cutoff 只是被那几个 0 拖着、落在真实时间之前，而"查不到 ≠ 没发生"那个语义照样是错的。
        Assert.Equal(117_100, observation.CutoffMs);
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
