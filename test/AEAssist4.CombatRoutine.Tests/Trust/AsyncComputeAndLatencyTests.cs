using System.Diagnostics;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v2-Phase 1B 单元测试：150ms 紧致延迟预算模型、无锁三缓冲通道、专用单后台求解宿主与主线程实时护栏回归验证。
/// </summary>
public sealed class AsyncComputeAndLatencyTests
{
    [Fact]
    public void LatencyBudgetModel_Enforces150MsNetworkCapAndExactFiveTimingBoundaries()
    {
        // 1. 实测 RTT 超过 150ms（如 500ms）时严格封顶 150ms 不放大，空间硬裕度恒为 0.20y。
        var capped = LatencyBudgetModel.FromMeasuredRttP95(500f);
        Assert.Equal(150f, capped.EffectiveRttMs, precision: 4);
        Assert.Equal(0.20f, capped.SpatialMarginYalms, precision: 4);
        Assert.Equal(0.200f, capped.ComputeExitMarginSec(willStopAtGoal: true), precision: 4);
        Assert.Equal(0.267f, capped.ComputeExitMarginSec(willStopAtGoal: false), precision: 4);
        Assert.Equal(0.000f, capped.ComputeTrailingReentryMarginSec(confirmedByActionEffect: true), precision: 4);
        Assert.Equal(0.120f, capped.ComputeTrailingReentryMarginSec(confirmedByActionEffect: false), precision: 4);
        Assert.Equal(0.367f, capped.ComputeStillnessPreCutSec(), precision: 4);
        Assert.True(capped.ComputeStillnessPreCutSec() <= 0.400f);
        Assert.Equal(0.300f, capped.ComputeFacingPreLockSec(isReturnStun: false), precision: 4);
        Assert.Equal(0.350f, capped.ComputeFacingPreLockSec(isReturnStun: true), precision: 4);

        // 2. 无采样默认按 150ms 计算。
        var fallback = LatencyBudgetModel.Default;
        Assert.False(fallback.HasRttSample);
        Assert.Equal(150f, fallback.EffectiveRttMs, precision: 4);
        Assert.Equal(0.200f, fallback.ComputeExitMarginSec(willStopAtGoal: true), precision: 4);
        Assert.Equal(0.267f, fallback.ComputeExitMarginSec(willStopAtGoal: false), precision: 4);

        // 3. 低延迟网络（40ms）精准缩紧各时序窗而不扩大空间硬裕度。
        var lowLatency = LatencyBudgetModel.FromMeasuredRttP95(40f);
        Assert.Equal(40f, lowLatency.EffectiveRttMs, precision: 4);
        Assert.Equal(0.20f, lowLatency.SpatialMarginYalms, precision: 4);
        Assert.Equal(0.090f, lowLatency.ComputeExitMarginSec(willStopAtGoal: true), precision: 4);
        Assert.Equal(0.157f, lowLatency.ComputeExitMarginSec(willStopAtGoal: false), precision: 4);
        Assert.Equal(0.257f, lowLatency.ComputeStillnessPreCutSec(), precision: 4);
        Assert.Equal(0.190f, lowLatency.ComputeFacingPreLockSec(isReturnStun: false), precision: 4);
        Assert.Equal(0.240f, lowLatency.ComputeFacingPreLockSec(isReturnStun: true), precision: 4);

        // 4. 静止 / 热病解禁红线：须观测移除/结算或达到 scheduledEnd + 0.15s。
        Assert.False(capped.ShouldReleaseStillness(statusRemovedOrResolved: false, nowSec: 10.10f, scheduledEndSec: 10.00f));
        Assert.False(capped.ShouldReleaseStillness(statusRemovedOrResolved: false, nowSec: 10.149f, scheduledEndSec: 10.00f));
        Assert.True(capped.ShouldReleaseStillness(statusRemovedOrResolved: false, nowSec: 10.15f, scheduledEndSec: 10.00f));
        Assert.True(capped.ShouldReleaseStillness(statusRemovedOrResolved: true, nowSec: 9.80f, scheduledEndSec: 10.00f));

        // 5. 冷启动反应时长仅一次性按 solveMs 计算，非法/负值安全归零。
        Assert.Equal(0.018f, capped.ComputeColdStartReactionSec(18f), precision: 4);
        Assert.Equal(0f, capped.ComputeColdStartReactionSec(0f), precision: 4);
        Assert.Equal(0f, capped.ComputeColdStartReactionSec(-5f), precision: 4);
        Assert.Equal(0f, capped.ComputeColdStartReactionSec(float.NaN), precision: 4);
    }

    [Fact]
    public void TripleBufferChannel_OverwritesUnreadAndAllocatesZeroBytesInSteadyState()
    {
        var channel = new TripleBufferChannel<TestPayload>(static () => new TestPayload());

        Assert.False(channel.HasPendingUpdate);
        Assert.False(channel.TryConsumeLatest(out _));

        // 连续发布 3 次未消费：第 2、3 次自然覆盖旧未读帧，消费者一次取得最新第 3 帧。
        var w1 = channel.AcquireWriteSlot();
        w1.Set(1);
        Assert.False(channel.PublishWriteSlot());

        var w2 = channel.AcquireWriteSlot();
        w2.Set(2);
        Assert.True(channel.PublishWriteSlot());

        var w3 = channel.AcquireWriteSlot();
        w3.Set(3);
        Assert.True(channel.PublishWriteSlot());

        Assert.True(channel.HasPendingUpdate);
        Assert.True(channel.TryConsumeLatest(out var consumed));
        Assert.Equal(3L, consumed.Sequence);
        Assert.Equal(3L, channel.PublishCount);
        Assert.Equal(2L, channel.OverwriteCount);
        Assert.Equal(1L, channel.ConsumeCount);
        Assert.False(channel.TryConsumeLatest(out _));

        // 稳态 0 B 堆分配验证（预热后 10,000 次发布/消费严格 0 字节分配）。
        for (var i = 0; i < 64; i++)
        {
            channel.AcquireWriteSlot().Set(i + 10);
            channel.PublishWriteSlot();
            channel.TryConsumeLatest(out _);
        }

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var allMatched = true;
        for (var i = 0; i < 10_000; i++)
        {
            var slot = channel.AcquireWriteSlot();
            slot.Set(i + 100);
            channel.PublishWriteSlot();
            if (!channel.TryConsumeLatest(out var read) || read.Sequence != i + 100)
                allMatched = false;
        }

        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.True(allMatched);
        Assert.Equal(0L, allocAfter - allocBefore);
    }

    [Fact]
    public void TripleBufferChannel_ConcurrentProducerConsumerHasZeroTearingAndMonotonicReads()
    {
        var channel = new TripleBufferChannel<TestPayload>(static () => new TestPayload());
        const int TotalWrites = 40_000;
        var producerDone = 0;

        var producer = new Thread(() =>
        {
            for (var i = 1; i <= TotalWrites; i++)
            {
                var slot = channel.AcquireWriteSlot();
                slot.Set(i);
                channel.PublishWriteSlot();
            }

            Volatile.Write(ref producerDone, 1);
        })
        {
            IsBackground = true
        };

        producer.Start();

        var lastSeen = 0L;
        var reads = 0L;
        while (Volatile.Read(ref producerDone) == 0 || channel.HasPendingUpdate)
        {
            if (channel.TryConsumeLatest(out var slot))
            {
                // 验证写入与校验和完全一致（无读写槽撞车/撕裂）且序号单调递增。
                Assert.True(slot.IsConsistent, $"Torn payload detected: seq={slot.Sequence}, check={slot.Checksum}");
                Assert.True(slot.Sequence > lastSeen, $"Non-monotonic read: prev={lastSeen}, cur={slot.Sequence}");
                lastSeen = slot.Sequence;
                reads++;
            }
        }

        producer.Join(TimeSpan.FromSeconds(5));
        Assert.Equal(TotalWrites, lastSeen);
        Assert.True(reads > 0);
    }

    [Fact]
    public void AsyncTacticalComputeHost_SolvesOnDedicatedWorkerAndUpdatesEwmaForwardPrediction()
    {
        var mainThreadId = Environment.CurrentManagedThreadId;
        var clock = new SteppingComputeClock(stepPerSolveUs: 16_000); // 每次求解 16ms
        var kernel = new RecordingSimpleKernel(clock);
        var options = new AsyncTacticalHostOptions
        {
            InitialEstimateMs = 10f,
            MinEstimateMs = 8f,
            MaxEstimateMs = 25f,
            EwmaAlpha = 0.5f,
            WorkerWakePollMs = 10
        };

        using var host = new AsyncTacticalComputeHost(kernel, clock, options);

        long lastGen = 0;
        CommittedTrajectoryPlan? lastPlan = null;
        for (var i = 0; i < 4; i++)
        {
            var input = host.BeginSubmit();
            input.SelfPositionXZ = new Vector2(i, 0f);
            input.SelfVelocityXZ = new Vector2(6f, 0f);
            input.ArenaSummary = new TacticalArenaSummary { Arena = ArenaBounds.CreateCircle(Vector2.Zero, 20f) };
            lastGen = host.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: 1000 + (i * 20), nowSec: 1.0f + (i * 0.02f));

            Assert.True(WaitUntil(() => host.TryConsumeLatestPlan(out lastPlan) && lastPlan.Generation == lastGen, timeoutMs: 2000));
        }

        Assert.NotNull(lastPlan);
        Assert.True(lastPlan!.IsValid);
        Assert.Equal(lastGen, lastPlan.Generation);
        Assert.Equal(16_000L, lastPlan.SolveDurationMicroseconds);
        Assert.NotEqual(mainThreadId, kernel.LastWorkerThreadId);
        Assert.Equal("AE4.Trust.TacticalSolver", kernel.LastWorkerThreadName);

        // 连续 4 次 16ms 样本后，EWMA+P95 估算应收敛至 >= 15.5ms 且 <= 25ms，并体现在 CommitAtSec = nowSec + T_hat。
        Assert.InRange(host.EstimatedSolveLatencyMs, 15.5f, 25.0f);
        var expectedOriginSec = 1.0f + (3 * 0.02f) + host.EstimatedSolveLatencySec;
        Assert.True(MathF.Abs(lastPlan.CommitAtSec - expectedOriginSec) < 0.005f);
    }

    [Fact]
    public void AsyncTacticalComputeHost_PreemptsInFlightSolveOnP0AndInvalidateEpoch()
    {
        var clock = new SteppingComputeClock(stepPerSolveUs: 10_000);
        var enteredFirst = new ManualResetEventSlim(false);
        var kernel = new PreemptibleKernel(enteredFirst);

        using var host = new AsyncTacticalComputeHost(kernel, clock);

        // 1. 提交慢求解 gen=1，待后台线程进入内核后立即通过 P0Critical 抢占取消。
        var input1 = host.BeginSubmit();
        input1.SelfPositionXZ = new Vector2(1f, 0f);
        host.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: 100, nowSec: 0.1f);
        Assert.True(enteredFirst.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken), "Worker did not enter first solve in time.");

        var input2 = host.BeginSubmit();
        input2.SelfPositionXZ = new Vector2(2f, 0f);
        var gen2 = host.CommitSubmit(ComputeTriggerPriority.P0Critical, sampledAtMs: 116, nowSec: 0.116f);

        CommittedTrajectoryPlan? plan = null;
        Assert.True(WaitUntil(() => host.TryConsumeLatestPlan(out plan) && plan.Generation == gen2, timeoutMs: 2000));
        Assert.True(host.PreemptedSolveCount >= 1);
        Assert.Equal(gen2, plan!.Generation);
        Assert.Equal(new Vector2(2f, 0f), plan.Segments[0].EndXZ);

        // 2. 验证 InvalidateEpoch() 递增纪元并拦截/废弃在途旧纪元求解。
        enteredFirst.Reset();
        kernel.BlockNextSolve = true;
        var epochBefore = host.CurrentEpoch;

        var input3 = host.BeginSubmit();
        input3.SelfPositionXZ = new Vector2(3f, 0f);
        host.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: 200, nowSec: 0.2f);
        Assert.True(enteredFirst.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        host.InvalidateEpoch();
        Assert.Equal(epochBefore + 1, host.CurrentEpoch);
        Assert.True(WaitUntil(() => host.PreemptedSolveCount >= 2, timeoutMs: 2000));
        Assert.False(host.TryConsumeLatestPlan(out _));
        Assert.False(host.TryGetActivePlan(out _));
    }

    [Fact]
    public void AsyncTacticalComputeHost_SurvivesKernelExceptionAndDisposeIsNonBlocking()
    {
        var clock = new SteppingComputeClock(stepPerSolveUs: 5_000);
        var kernel = new FaultThenBlockKernel();

        using var host = new AsyncTacticalComputeHost(kernel, clock);

        // 1. 第一次求解抛出异常，后台线程必须兜底捕获且保持存活继续服务下一次提交。
        var failInput = host.BeginSubmit();
        failInput.SelfPositionXZ = new Vector2(1f, 1f);
        host.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: 100, nowSec: 1.0f);
        Assert.True(WaitUntil(() => host.FailedSolveCount == 1, timeoutMs: 2000));

        var okInput = host.BeginSubmit();
        okInput.SelfPositionXZ = new Vector2(4f, 5f);
        var okGen = host.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: 120, nowSec: 1.02f);
        CommittedTrajectoryPlan? okPlan = null;
        Assert.True(WaitUntil(() => host.TryConsumeLatestPlan(out okPlan) && okPlan.Generation == okGen, timeoutMs: 2000));
        Assert.Equal(new Vector2(4f, 5f), okPlan!.Segments[0].EndXZ);

        // 2. 模拟后台内核阻塞时调用 Dispose()：主线程绝不可 Thread.Join，必须在极短时间内非阻塞返回。
        kernel.BlockOnNextCall = true;
        var blockInput = host.BeginSubmit();
        blockInput.SelfPositionXZ = new Vector2(9f, 9f);
        host.CommitSubmit(ComputeTriggerPriority.P2Periodic, sampledAtMs: 140, nowSec: 1.04f);
        Assert.True(kernel.EnteredBlock.Wait(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        var sw = Stopwatch.StartNew();
        host.Dispose();
        sw.Stop();
        Assert.True(host.IsDisposed);
        Assert.True(sw.ElapsedMilliseconds < 100, $"Dispose blocked main thread for {sw.ElapsedMilliseconds}ms.");

        // 释放阻塞门以便后台线程优雅退出。
        kernel.ReleaseBlock.Set();
    }

    [Fact]
    public void SyncRealtimeGuard_EnforcesPyreticStillnessEmergencyStopAndReleaseRedline()
    {
        var guard = new SyncRealtimeGuard();
        var budget = LatencyBudgetModel.FromMeasuredRttP95(150f); // preCut = 0.367s
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var plan = BuildLinearPlan(epoch: 1, gen: 1, sampledAtMs: 5_000, commitAtSec: 4.0f, startXZ: Vector2.Zero, endXZ: new Vector2(12f, 0f), arriveAtSec: 6.0f);
        guard.StageCandidatePlan(plan, currentEpoch: 1);

        var stillness = new StillnessWindowSpec
        {
            IsActive = true,
            Mode = WorldSpecialMode.Pyretic,
            StartSec = 5.00f,
            ScheduledEndSec = 5.40f,
            StatusRemovedOrResolved = false
        };

        // 1. 尚未进入提前截断窗口（t = 4.50 < 5.00 - 0.367 = 4.633）：正常跟随轨迹移动。
        var beforeCut = guard.Evaluate(
            BuildGuardInput(1, 5_020, 4.50f, new Vector2(3.0f, 0f), 0f, isCasting: true, stillness, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.Equal(RealtimeGuardReason.TrackingCommittedPlan, beforeCut.Reason);
        Assert.True(beforeCut.NeedsMove);
        Assert.False(beforeCut.SuppressActions);

        // 2. 进入提前截断窗口（t = 4.65 >= 4.633）：立刻急停 + 停动作 + 停读条 + 强断当前读条 + 停平 A。
        var duringCut = guard.Evaluate(
            BuildGuardInput(1, 5_040, 4.65f, new Vector2(3.9f, 0f), 0f, isCasting: true, stillness, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.Equal(RealtimeGuardReason.StillnessEmergencyStop, duringCut.Reason);
        Assert.False(duringCut.NeedsMove);
        Assert.Equal(Vector2.Zero, duringCut.DesiredVelocityXZ);
        Assert.True(duringCut.SuppressActions);
        Assert.True(duringCut.HoldCasts);
        Assert.True(duringCut.ForceCancelCast);
        Assert.True(duringCut.StopAutoAttack);
        Assert.Equal(WorldSpecialMode.Pyretic, duringCut.ImminentSpecialMode);

        // 3. 刚过预计结束但未满 +0.15s 且未观测状态移除（t = 5.50 < 5.55）：仍严守急停红线！
        var beforeRelease = guard.Evaluate(
            BuildGuardInput(1, 5_060, 5.50f, new Vector2(3.9f, 0f), 0f, isCasting: false, stillness, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.Equal(RealtimeGuardReason.StillnessEmergencyStop, beforeRelease.Reason);
        Assert.False(beforeRelease.NeedsMove);
        Assert.True(beforeRelease.SuppressActions);

        // 4. 实测观测到 StatusRemoved/ActionEffect 解封：立即恢复移动。
        var removedStillness = stillness with { StatusRemovedOrResolved = true };
        var afterRemoved = guard.Evaluate(
            BuildGuardInput(1, 5_080, 5.50f, new Vector2(9.0f, 0f), 0f, isCasting: false, removedStillness, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.Equal(RealtimeGuardReason.TrackingCommittedPlan, afterRemoved.Reason);
        Assert.False(afterRemoved.SuppressActions);

        // 5. 未观测移除但达到 scheduledEnd + 0.15s 兜底阈值（t = 5.55）：同样允许解禁。
        var afterFallback = guard.Evaluate(
            BuildGuardInput(1, 5_100, 5.55f, new Vector2(9.3f, 0f), 0f, isCasting: false, stillness, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.Equal(RealtimeGuardReason.TrackingCommittedPlan, afterFallback.Reason);
        Assert.False(afterFallback.SuppressActions);
    }

    [Fact]
    public void SyncRealtimeGuard_DualGazeUnionComplementFindsMinimumTurnAngle()
    {
        var guard = new SyncRealtimeGuard();
        var budget = LatencyBudgetModel.FromMeasuredRttP95(150f); // preLock = 0.300s
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));

        // 两个凝视源：正北 (0°) 与正东 (+90°)，半角均 50° -> 禁止并集为 [-50°, +140°]。
        var degToRad = MathF.PI / 180f;
        ReadOnlySpan<ForbiddenFacingArc> arcs =
        [
            new ForbiddenFacingArc
            {
                CenterAngleRad = 0f,
                HalfAngleRad = 50f * degToRad,
                ActivateAtSec = 2.0f,
                ExpireAtSec = 2.5f
            },
            new ForbiddenFacingArc
            {
                CenterAngleRad = 90f * degToRad,
                HalfAngleRad = 50f * degToRad,
                ActivateAtSec = 2.0f,
                ExpireAtSec = 2.5f
            }
        ];

        // 玩家当前朝向 +10°（落于并集内部），最短转角应转向 -50° 边界外侧（约 -51.1°，转角 ~61°），而非 +141°（转角 ~131°）。
        var currentFacing = 10f * degToRad;
        var decision = guard.Evaluate(
            BuildGuardInput(1, 1_800, 1.80f, Vector2.Zero, currentFacing, isCasting: false, default, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            arcs);

        Assert.True(decision.HasFacingLock);
        Assert.True(decision.SuppressTargetFacingActions);
        Assert.True(decision.StopAutoAttack);
        Assert.True(decision.ForbiddenDirectionsActive);

        var chosen = decision.LockedFacingRad;
        // 必须严格位于两个凝视源禁止弧之外。
        Assert.True(MathF.Abs(SyncRealtimeGuard.WrapAngleRad(chosen - arcs[0].CenterAngleRad)) > arcs[0].HalfAngleRad);
        Assert.True(MathF.Abs(SyncRealtimeGuard.WrapAngleRad(chosen - arcs[1].CenterAngleRad)) > arcs[1].HalfAngleRad);

        // 必须是最小转角分支（约 -51.1°，距 +10° 约 61.1° < 70°）。
        var turnDeg = MathF.Abs(SyncRealtimeGuard.WrapAngleRad(chosen - currentFacing)) * (180f / MathF.PI);
        Assert.InRange(turnDeg, 60f, 65f);
        Assert.True(chosen < -50f * degToRad);
    }

    [Fact]
    public void SyncRealtimeGuard_PerformsSeamlessC0HandoverAtCommitTimeAndRejectsLargeLateSplice()
    {
        var guard = new SyncRealtimeGuard();
        var budget = LatencyBudgetModel.Default;
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));

        // 旧轨迹：t=[0, 2] 从 (0,0) 匀速移至 (12,0) -> 在 t_commit = 1.0s 时位于 (6, 0)。
        var oldPlan = BuildLinearPlan(epoch: 1, gen: 1, sampledAtMs: 1_000, commitAtSec: 0.0f, startXZ: Vector2.Zero, endXZ: new Vector2(12f, 0f), arriveAtSec: 2.0f);
        var d0 = guard.Evaluate(
            BuildGuardInput(1, 1_000, 0.0f, Vector2.Zero, 0f, false, default, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty,
            newlyPublishedPlan: oldPlan);
        Assert.Equal(1L, d0.ActivePlanGeneration);

        // 新轨迹：起算于 t_commit = 1.0s 的外推位置 (6, 0)，随后折向 (6, 6)。
        var newPlan = BuildLinearPlan(epoch: 1, gen: 2, sampledAtMs: 1_080, commitAtSec: 1.0f, startXZ: new Vector2(6f, 0f), endXZ: new Vector2(6f, 6f), arriveAtSec: 2.0f);

        // 在 t = 0.95s < t_commit 时提前登记新方案：应无缝继续走旧轨迹，暂不切换。
        var dBefore = guard.Evaluate(
            BuildGuardInput(1, 1_090, 0.95f, new Vector2(5.7f, 0f), 0f, false, default, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty,
            newlyPublishedPlan: newPlan);
        Assert.False(dBefore.HandoverOccurred);
        Assert.Equal(1L, dBefore.ActivePlanGeneration);
        Assert.True(guard.HasPendingPlan);

        // 在 t = 1.00s == t_commit 时玩家处于 (6.00, 0.01)：原子 C0 切换至 gen=2，拼接误差 <= 0.02y！
        var dAtCommit = guard.Evaluate(
            BuildGuardInput(1, 1_100, 1.00f, new Vector2(6.00f, 0.01f), 0f, false, default, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.True(dAtCommit.HandoverOccurred);
        Assert.True(dAtCommit.HandoverSpliceErrorYalms <= 0.02f);
        Assert.Equal(2L, dAtCommit.ActivePlanGeneration);
        Assert.True(dAtCommit.TargetPointXZ.Y > 0.1f); // 已无缝沿新轨迹向 +Z 行进

        // 轻超时但位置偏差 > 0.25y 的候选方案必须被拒绝并请求 P0 重排。
        var mismatchedPlan = BuildLinearPlan(epoch: 1, gen: 3, sampledAtMs: 1_120, commitAtSec: 1.05f, startXZ: new Vector2(8.0f, 0f), endXZ: new Vector2(8.0f, 6f), arriveAtSec: 2.0f);
        var dMismatch = guard.Evaluate(
            BuildGuardInput(1, 1_130, 1.08f, new Vector2(6.0f, 0.48f), 0f, false, default, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty,
            newlyPublishedPlan: mismatchedPlan);
        Assert.False(dMismatch.HandoverOccurred);
        Assert.Equal(2L, dMismatch.ActivePlanGeneration);
        Assert.True(dMismatch.RequestReplan);
        Assert.Equal(ComputeTriggerPriority.P0Critical, dMismatch.ReplanPriority);
    }

    [Fact]
    public void SyncRealtimeGuard_TripsOnStalenessOver150MsAndSudden030sHazardWithL0ReflexTakeover()
    {
        var guard = new SyncRealtimeGuard();
        var budget = LatencyBudgetModel.Default;
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));

        // 1. 先激活新鲜方案（sampledAtMs=1000），随后帧推进至 1151（staleness = 151ms > 150ms）触发陈旧熔断并回退 L0 Reflex 推出圈外。
        var stalePlan = BuildLinearPlan(epoch: 1, gen: 1, sampledAtMs: 1_000, commitAtSec: 0.0f, startXZ: new Vector2(1.0f, 0f), endXZ: new Vector2(1.0f, 0f), arriveAtSec: 2.0f);
        var initFresh = guard.Evaluate(
            BuildGuardInput(1, 1_016, 0.0f, new Vector2(1.0f, 0f), 0f, false, default, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty,
            newlyPublishedPlan: stalePlan);
        Assert.Equal(RealtimeGuardReason.TrackingCommittedPlan, initFresh.Reason);
        Assert.Equal(1L, initFresh.ActivePlanGeneration);

        ReadOnlySpan<HazardPrimitive> activeCircle =
        [
            HazardPrimitive.CreateCircle(Vector2.Zero, radiusYalms: 5.0f, startSec: 1.0f, endSec: 2.0f, id: 10)
        ];

        var staleDecision = guard.Evaluate(
            BuildGuardInput(1, 1_151, 0.5f, new Vector2(1.0f, 0f), 0f, false, default, budget, domain),
            activeCircle,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.Equal(RealtimeGuardReason.PlanStaleFallback, staleDecision.Reason);
        Assert.True(staleDecision.GuardFallbackActive);
        Assert.True(staleDecision.RequestReplan);
        Assert.Equal(ComputeTriggerPriority.P0Critical, staleDecision.ReplanPriority);
        Assert.True(staleDecision.NeedsMove);
        Assert.True(activeCircle[0].SignedDistance(staleDecision.TargetPointXZ) >= budget.SpatialMarginYalms - 0.01f);

        // 2. 方案新鲜但未来 0.30s 内突发致命原语覆盖当前轨迹：立刻 L0 Reflex 应急推离并通知重排！
        var freshPlan = BuildLinearPlan(epoch: 1, gen: 2, sampledAtMs: 2_000, commitAtSec: 2.0f, startXZ: new Vector2(1.0f, 0f), endXZ: new Vector2(1.0f, 0f), arriveAtSec: 4.0f);
        ReadOnlySpan<HazardPrimitive> suddenHazard =
        [
            HazardPrimitive.CreateCircle(Vector2.Zero, radiusYalms: 4.0f, startSec: 2.20f, endSec: 3.0f, id: 11)
        ];

        var suddenDecision = guard.Evaluate(
            BuildGuardInput(1, 2_016, 2.0f, new Vector2(1.0f, 0f), 0f, false, default, budget, domain),
            suddenHazard,
            ReadOnlySpan<ForbiddenFacingArc>.Empty,
            newlyPublishedPlan: freshPlan);
        Assert.Equal(RealtimeGuardReason.ImminentHazardReflexFallback, suddenDecision.Reason);
        Assert.True(suddenDecision.GuardFallbackActive);
        Assert.True(suddenDecision.RequestReplan);
        Assert.Equal(ComputeTriggerPriority.P0Critical, suddenDecision.ReplanPriority);
        Assert.True(suddenDecision.NeedsMove);
        Assert.True(suddenHazard[0].SignedDistance(suddenDecision.TargetPointXZ) >= budget.SpatialMarginYalms - 0.01f);

        // 3. 轨迹追踪偏差 > 0.60y 熔断：立即回退并请求重排。
        var devDecision = guard.Evaluate(
            BuildGuardInput(1, 2_032, 2.02f, new Vector2(1.75f, 0f), 0f, false, default, budget, domain),
            ReadOnlySpan<HazardPrimitive>.Empty,
            ReadOnlySpan<ForbiddenFacingArc>.Empty);
        Assert.Equal(RealtimeGuardReason.TrackingDeviationFallback, devDecision.Reason);
        Assert.True(devDecision.GuardFallbackActive);
        Assert.True(devDecision.RequestReplan);
        Assert.True(devDecision.TrackingErrorYalms > SyncRealtimeGuard.MaxTrackingDeviationYalms);
    }

    [Fact]
    public void SyncRealtimeGuard_HotPathRunsUnder015MsAndAllocatesZeroBytes()
    {
        var guard = new SyncRealtimeGuard();
        var budget = LatencyBudgetModel.Default;
        var domain = WalkableDomain.FromArena(ArenaBounds.CreateCircle(Vector2.Zero, 20f));
        var plan = BuildLinearPlan(epoch: 1, gen: 1, sampledAtMs: 10_000, commitAtSec: 0.0f, startXZ: Vector2.Zero, endXZ: new Vector2(12f, 0f), arriveAtSec: 2.0f);
        guard.StageCandidatePlan(plan, currentEpoch: 1);

        // 8 个活跃远端危险原语 + 2 个活跃凝视源，模拟高负载绝本主线程热帧。
        ReadOnlySpan<HazardPrimitive> hazards =
        [
            HazardPrimitive.CreateCircle(new Vector2(0f, 12f), 4f, 0.1f, 3.0f, id: 1),
            HazardPrimitive.CreateCircle(new Vector2(0f, -12f), 4f, 0.1f, 3.0f, id: 2),
            HazardPrimitive.CreateCircle(new Vector2(-12f, 8f), 3f, 0.1f, 3.0f, id: 3),
            HazardPrimitive.CreateCircle(new Vector2(12f, -8f), 3f, 0.1f, 3.0f, id: 4),
            HazardPrimitive.CreateDonut(new Vector2(0f, 14f), 2f, 5f, 0.2f, 3.0f, id: 5),
            HazardPrimitive.CreateRect(new Vector2(0f, -10f), 0f, 4f, 2f, 2f, 0.1f, 3.0f, id: 6),
            HazardPrimitive.CreateCone(new Vector2(-14f, 0f), MathF.PI, 4f, 0.5f, 0.2f, 3.0f, id: 7),
            HazardPrimitive.CreateCircle(new Vector2(14f, 10f), 3f, 0.2f, 3.0f, id: 8)
        ];

        ReadOnlySpan<ForbiddenFacingArc> arcs =
        [
            new ForbiddenFacingArc { CenterAngleRad = 0f, HalfAngleRad = 0.85f, ActivateAtSec = 0.5f, ExpireAtSec = 2.0f },
            new ForbiddenFacingArc { CenterAngleRad = 1.5f, HalfAngleRad = 0.85f, ActivateAtSec = 0.5f, ExpireAtSec = 2.0f }
        ];

        // 充分预热 JIT。
        for (var i = 0; i < 200; i++)
        {
            var t = 0.5f + ((i % 100) * 0.01f);
            var pos = new Vector2(t * 6f, 0f);
            guard.Evaluate(BuildGuardInput(1, 10_016, t, pos, 0.2f, false, default, budget, domain), hazards, arcs);
        }

        const int Iterations = 2_000;
        var allTrackedAndLocked = true;
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var startTs = Stopwatch.GetTimestamp();

        for (var i = 0; i < Iterations; i++)
        {
            var t = 0.5f + ((i % 100) * 0.01f);
            var pos = new Vector2(t * 6f, 0f);
            var decision = guard.Evaluate(BuildGuardInput(1, 10_016, t, pos, 0.2f, false, default, budget, domain), hazards, arcs);
            if (decision.Reason != RealtimeGuardReason.TrackingCommittedPlan || !decision.HasFacingLock)
                allTrackedAndLocked = false;
        }

        var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        var avgMs = elapsedMs / Iterations;

        Assert.True(allTrackedAndLocked);
        Assert.Equal(0L, allocAfter - allocBefore);
        Assert.True(avgMs < 0.15, $"SyncRealtimeGuard hot path exceeded 0.15ms budget: avg={avgMs:F4}ms");
    }

    private static RealtimeGuardInput BuildGuardInput(
        ulong epoch,
        long sampledAtMs,
        float nowSec,
        Vector2 selfPos,
        float selfFacingRad,
        bool isCasting,
        StillnessWindowSpec stillness,
        LatencyBudgetModel budget,
        WalkableDomain domain) => new()
    {
        CurrentEpoch = epoch,
        SampledAtMs = sampledAtMs,
        NowSec = nowSec,
        SelfPositionXZ = selfPos,
        SelfFacingRad = selfFacingRad,
        MoveSpeedYalmsPerSec = 6.0f,
        IsCasting = isCasting,
        RemainingCastSec = isCasting ? 1.5f : 0f,
        StillnessWindow = stillness,
        LatencyBudget = budget,
        WalkableDomain = domain,
        Goal = GoalSpec.None()
    };

    private static CommittedTrajectoryPlan BuildLinearPlan(
        ulong epoch,
        long gen,
        long sampledAtMs,
        float commitAtSec,
        Vector2 startXZ,
        Vector2 endXZ,
        float arriveAtSec)
    {
        var plan = new CommittedTrajectoryPlan
        {
            Epoch = epoch,
            Generation = gen,
            InputSampledAtMs = sampledAtMs,
            SolvedAtSec = commitAtSec,
            CommitAtSec = commitAtSec,
            SegmentCount = 1,
            Tier = SolveTier.L0Analytic,
            IsValid = true
        };
        plan.Segments[0] = new TrajectorySegment
        {
            StartXZ = startXZ,
            EndXZ = endXZ,
            ArriveAtSec = arriveAtSec,
            DepartAtSec = arriveAtSec,
            MoveMode = TrajectoryMoveMode.Run
        };
        return plan;
    }

    private static bool WaitUntil(Func<bool> predicate, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (predicate())
                return true;
            Thread.Sleep(2);
        }

        return predicate();
    }

    private sealed class TestPayload
    {
        public long Sequence;
        public long Checksum;

        public void Set(long seq)
        {
            Sequence = seq;
            Checksum = (seq * 31L) ^ 0x5A5A5A5AL;
        }

        public bool IsConsistent => Checksum == ((Sequence * 31L) ^ 0x5A5A5A5AL);
    }

    private sealed class SteppingComputeClock(long stepPerSolveUs) : IComputeClock
    {
        private long _elapsedUs;

        public long ElapsedMicroseconds => Volatile.Read(ref _elapsedUs);

        public void Advance() => Interlocked.Add(ref _elapsedUs, stepPerSolveUs);
    }

    private sealed class RecordingSimpleKernel(SteppingComputeClock clock) : ITacticalSolveKernel
    {
        private int _lastWorkerThreadId;
        private string? _lastWorkerThreadName;

        public int LastWorkerThreadId => Volatile.Read(ref _lastWorkerThreadId);
        public string? LastWorkerThreadName => Volatile.Read(ref _lastWorkerThreadName);

        public void Solve(TacticalInputSlot input, CommittedTrajectoryPlan output, ref SolveCancellationToken cancel)
        {
            Volatile.Write(ref _lastWorkerThreadId, Environment.CurrentManagedThreadId);
            Volatile.Write(ref _lastWorkerThreadName, Thread.CurrentThread.Name);
            clock.Advance();

            output.SegmentCount = 1;
            output.Segments[0] = new TrajectorySegment
            {
                StartXZ = input.ExtrapolatedSelfXZ,
                EndXZ = input.ExtrapolatedSelfXZ + new Vector2(2f, 0f),
                ArriveAtSec = input.SolveOriginTimeSec + 0.5f,
                DepartAtSec = input.SolveOriginTimeSec + 0.5f,
                MoveMode = TrajectoryMoveMode.Run
            };
            output.Tier = SolveTier.L0Analytic;
            output.IsValid = true;
        }
    }

    private sealed class PreemptibleKernel(ManualResetEventSlim enteredEvent) : ITacticalSolveKernel
    {
        private int _blockNext = 1;

        public bool BlockNextSolve
        {
            get => Volatile.Read(ref _blockNext) != 0;
            set => Volatile.Write(ref _blockNext, value ? 1 : 0);
        }

        public void Solve(TacticalInputSlot input, CommittedTrajectoryPlan output, ref SolveCancellationToken cancel)
        {
            if (Interlocked.Exchange(ref _blockNext, 0) != 0)
            {
                enteredEvent.Set();
                var spin = 0;
                while (!cancel.IsCancellationRequested && spin < 2000)
                {
                    Thread.Sleep(1);
                    spin++;
                }

                if (cancel.IsCancellationRequested)
                    return;
            }

            output.SegmentCount = 1;
            output.Segments[0] = new TrajectorySegment
            {
                StartXZ = input.SelfPositionXZ,
                EndXZ = input.SelfPositionXZ,
                ArriveAtSec = input.SolveOriginTimeSec + 0.5f,
                DepartAtSec = input.SolveOriginTimeSec + 0.5f,
                MoveMode = TrajectoryMoveMode.Stop
            };
            output.IsValid = true;
        }
    }

    private sealed class FaultThenBlockKernel : ITacticalSolveKernel
    {
        private int _callCount;
        private int _blockNext;

        public ManualResetEventSlim EnteredBlock { get; } = new(false);
        public ManualResetEventSlim ReleaseBlock { get; } = new(false);

        public bool BlockOnNextCall
        {
            get => Volatile.Read(ref _blockNext) != 0;
            set => Volatile.Write(ref _blockNext, value ? 1 : 0);
        }

        public void Solve(TacticalInputSlot input, CommittedTrajectoryPlan output, ref SolveCancellationToken cancel)
        {
            var call = Interlocked.Increment(ref _callCount);
            if (call == 1)
                throw new InvalidOperationException("Simulated kernel fault.");

            if (Interlocked.Exchange(ref _blockNext, 0) != 0)
            {
                EnteredBlock.Set();
                ReleaseBlock.Wait(TimeSpan.FromSeconds(5));
                return;
            }

            output.SegmentCount = 1;
            output.Segments[0] = new TrajectorySegment
            {
                StartXZ = input.SelfPositionXZ,
                EndXZ = input.SelfPositionXZ,
                ArriveAtSec = input.SolveOriginTimeSec + 0.5f,
                DepartAtSec = input.SolveOriginTimeSec + 0.5f,
                MoveMode = TrajectoryMoveMode.Stop
            };
            output.IsValid = true;
        }
    }
}
