using System.Numerics;
using AEAssist4.Trust;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 确定性虚拟延迟战术求解执行器（实现 <see cref="ITacticalComputeExecutor"/>）：
/// 在 <see cref="CommitSubmit"/> 或 <see cref="SubmitMultiStage"/> 时于测试线程内<b>同步确定性调用</b>
/// <see cref="TacticalPipelineKernel"/>（或自定义 <see cref="ITacticalSolveKernel"/>）完成求解，
/// 并将产出按虚拟时钟 <c>simNowMs + simulatedComputeLatencyMs</c>（默认 <c>20ms</c>，支持脚本化延迟序列与
/// <see cref="InvalidateEpoch"/> 取消）压入虚拟延迟交付队列，待虚拟时钟到达才原子发布。
/// 彻底消除真实线程调度抖动，同时 100% 真实压测异步陈旧性、前向预测起算与代际抢占取消。
/// </summary>
public sealed class DeterministicDelayedTacticalExecutor : ITacticalComputeExecutor
{
    /// <summary>默认虚拟求解交付延迟（毫秒）。</summary>
    public const long DefaultSimulatedComputeLatencyMs = 20L;

    private const int DeliveryQueueCapacity = 32;

    private sealed class PendingDeliverySlot
    {
        public readonly CommittedTrajectoryPlan Plan = new();
        public SprintKinematicPlan SprintPlan;
        public long DeliverAtMs;
        public long Generation;
        public long CancelGeneration;
        public ulong Epoch;
        public long SimulatedLatencyMs;
        public bool Occupied;
    }

    private readonly ITacticalSolveKernel _kernel;
    private readonly TacticalPipelineKernel? _pipelineKernel;
    private readonly Func<long> _virtualNowMsProvider;
    private readonly SolveCancellationSource _cancellation = new();
    private readonly TacticalInputSlot _writeSlot = new();
    private readonly CommittedTrajectoryPlan _activePlan = new();
    private readonly PendingDeliverySlot[] _queue = new PendingDeliverySlot[DeliveryQueueCapacity];
    private readonly Queue<long> _scriptedLatencyQueue = new();

    private IReadOnlyList<long>? _scriptedLatencyCycle;
    private int _scriptedCycleIndex;

    private ulong _epoch = 1;
    private long _latestGeneration;
    private long _completedSolveCount;
    private long _preemptedSolveCount;
    private long _failedSolveCount;
    private long _lastSolveDurationUs;
    private float _estimatedSolveLatencyMs;
    private bool _hasActivePlan;
    private bool _hasUnreadActivePlan;
    private SprintKinematicPlan _lastDeliveredSprintPlan;
    private bool _disposed;

    /// <summary>
    /// 构造确定性虚拟延迟执行器（默认使用内置 <see cref="TacticalPipelineKernel"/> 与 <c>20ms</c> 虚拟延迟）。
    /// </summary>
    public DeterministicDelayedTacticalExecutor(
        Func<long> virtualNowMsProvider,
        ITacticalSolveKernel? kernel = null,
        long defaultSimulatedComputeLatencyMs = DefaultSimulatedComputeLatencyMs,
        IReadOnlyList<long>? scriptedLatencySequenceMs = null)
    {
        ArgumentNullException.ThrowIfNull(virtualNowMsProvider);
        if (defaultSimulatedComputeLatencyMs < 0)
            throw new ArgumentOutOfRangeException(nameof(defaultSimulatedComputeLatencyMs), "Simulated compute latency must be non-negative.");

        _virtualNowMsProvider = virtualNowMsProvider;
        _kernel = kernel ?? new TacticalPipelineKernel();
        _pipelineKernel = _kernel as TacticalPipelineKernel;
        DefaultLatencyMs = defaultSimulatedComputeLatencyMs;
        _estimatedSolveLatencyMs = Math.Clamp(defaultSimulatedComputeLatencyMs, 8f, 25f);
        _scriptedLatencyCycle = scriptedLatencySequenceMs;

        for (var i = 0; i < DeliveryQueueCapacity; i++)
            _queue[i] = new PendingDeliverySlot();
    }

    /// <summary>默认虚拟求解延迟（毫秒）。</summary>
    public long DefaultLatencyMs { get; set; }

    /// <summary>直接访问绑定的 <see cref="TacticalPipelineKernel"/>（若内核为该类型）。</summary>
    public TacticalPipelineKernel? PipelineKernel => _pipelineKernel;

    /// <summary>当前在虚拟延迟交付队列中尚未到达交付时刻的方案数量。</summary>
    public int PendingDeliveryCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < DeliveryQueueCapacity; i++)
            {
                if (_queue[i].Occupied)
                    count++;
            }

            return count;
        }
    }

    /// <summary>最近一次已交付方案附带的 Layer 4 完整疾跑运动学规划。</summary>
    public SprintKinematicPlan LastDeliveredSprintPlan => _lastDeliveredSprintPlan;

    /// <summary>累计入队求解提交次数。</summary>
    public long TotalSubmittedCount { get; private set; }

    /// <inheritdoc />
    public ulong CurrentEpoch => _epoch;

    /// <inheritdoc />
    public long LatestGeneration => _latestGeneration;

    /// <inheritdoc />
    public float EstimatedSolveLatencyMs => _estimatedSolveLatencyMs;

    /// <inheritdoc />
    public float EstimatedSolveLatencySec => _estimatedSolveLatencyMs * 0.001f;

    /// <inheritdoc />
    public long CompletedSolveCount => _completedSolveCount;

    /// <inheritdoc />
    public long PreemptedSolveCount => _preemptedSolveCount;

    /// <inheritdoc />
    public long FailedSolveCount => _failedSolveCount;

    /// <inheritdoc />
    public long LastSolveDurationMicroseconds => _lastSolveDurationUs;

    /// <summary>追加单次脚本化虚拟求解延迟（毫秒，先进先出，消费完后回落循环序列或默认延迟）。</summary>
    public void EnqueueScriptedLatencyMs(long latencyMs)
    {
        if (latencyMs < 0)
            throw new ArgumentOutOfRangeException(nameof(latencyMs), "Latency must be non-negative.");

        _scriptedLatencyQueue.Enqueue(latencyMs);
    }

    /// <summary>设置循环脚本化虚拟求解延迟序列（用于确定性复现耗时波动与轻超时拼接）。</summary>
    public void SetScriptedLatencySequence(IReadOnlyList<long>? sequenceMs)
    {
        _scriptedLatencyCycle = sequenceMs;
        _scriptedCycleIndex = 0;
    }

    /// <summary>重置全部队列、代际与统计状态。</summary>
    public void Reset()
    {
        _epoch = 1;
        _latestGeneration = 0;
        _completedSolveCount = 0;
        _preemptedSolveCount = 0;
        _failedSolveCount = 0;
        _lastSolveDurationUs = 0;
        TotalSubmittedCount = 0;
        _estimatedSolveLatencyMs = Math.Clamp(DefaultLatencyMs, 8f, 25f);
        _hasActivePlan = false;
        _hasUnreadActivePlan = false;
        _lastDeliveredSprintPlan = default;
        _activePlan.Clear();
        _scriptedLatencyQueue.Clear();
        _scriptedCycleIndex = 0;
        for (var i = 0; i < DeliveryQueueCapacity; i++)
        {
            _queue[i].Occupied = false;
            _queue[i].Plan.Clear();
            _queue[i].SprintPlan = default;
        }
    }

    /// <inheritdoc />
    public TacticalInputSlot BeginSubmit()
    {
        _writeSlot.Clear();
        return _writeSlot;
    }

    /// <inheritdoc />
    public long CommitSubmit(ComputeTriggerPriority priority, long sampledAtMs, float nowSec)
    {
        if (_disposed)
            return _latestGeneration;

        var gen = ++_latestGeneration;
        TotalSubmittedCount++;
        var cancelGen = priority == ComputeTriggerPriority.P0Critical
            ? PreemptPendingOnP0()
            : _cancellation.CurrentGeneration;

        var estSec = EstimatedSolveLatencySec;
        var simLatencyMs = NextSimulatedLatencyMs();

        _writeSlot.Epoch = _epoch;
        _writeSlot.Generation = gen;
        _writeSlot.CancelGeneration = cancelGen;
        _writeSlot.InputSampledAtMs = sampledAtMs;
        _writeSlot.NowSec = nowSec;
        _writeSlot.TriggerPriority = priority;
        _writeSlot.EstimatedSolveLatencySec = estSec;

        if (!_writeSlot.HasExplicitSolveOrigin)
        {
            _writeSlot.SolveOriginTimeSec = nowSec + estSec;
            var rawExtrapolated = _writeSlot.IsCasting && !_writeSlot.SlidecastWindowActive
                ? _writeSlot.SelfPositionXZ
                : _writeSlot.SelfPositionXZ + (_writeSlot.SelfVelocityXZ * estSec);
            _writeSlot.ExtrapolatedSelfXZ = _writeSlot.ArenaSummary.Arena.IsUnbounded
                ? rawExtrapolated
                : _writeSlot.ArenaSummary.Arena.ClampInside(rawExtrapolated, applyPlayerInset: true);
        }

        var slot = AcquirePendingSlot();
        slot.Plan.Clear();
        slot.Plan.Epoch = _epoch;
        slot.Plan.Generation = gen;
        slot.Plan.InputSampledAtMs = sampledAtMs;
        slot.Plan.SolvedAtSec = nowSec;
        slot.Plan.CommitAtSec = _writeSlot.SolveOriginTimeSec;
        slot.SprintPlan = default;

        var token = _cancellation.CreateToken(cancelGen);
        try
        {
            _kernel.Solve(_writeSlot, slot.Plan, ref token);
            if (_pipelineKernel is not null)
                slot.SprintPlan = _pipelineKernel.LastSprintPlan;
        }
        catch (Exception)
        {
            slot.Plan.Clear();
            slot.Occupied = false;
            _failedSolveCount++;
            return gen;
        }

        if (token.IsCancellationRequested || slot.Plan.WasPreempted || !slot.Plan.IsValid)
        {
            slot.Plan.Clear();
            slot.Occupied = false;
            _preemptedSolveCount++;
            return gen;
        }

        slot.Plan.SolveDurationMicroseconds = simLatencyMs * 1000L;
        slot.Epoch = _epoch;
        slot.Generation = gen;
        slot.CancelGeneration = cancelGen;
        slot.SimulatedLatencyMs = simLatencyMs;
        slot.DeliverAtMs = sampledAtMs + simLatencyMs;
        slot.Occupied = true;

        return gen;
    }

    /// <summary>
    /// 多阶段编排直通提交入口：同步确定性调用 <see cref="TacticalPipelineKernel.SolveMultiStage"/>，
    /// 并按虚拟时钟 <c>sampledAtMs + simulatedComputeLatencyMs</c> 排入延迟交付队列。
    /// </summary>
    public long SubmitMultiStage(
        MultiStagePlanProblem problem,
        ComputeTriggerPriority priority,
        long sampledAtMs,
        float nowSec)
    {
        ArgumentNullException.ThrowIfNull(problem);
        if (_disposed)
            return _latestGeneration;
        if (_pipelineKernel is null)
            throw new InvalidOperationException("SubmitMultiStage requires a TacticalPipelineKernel.");

        var gen = ++_latestGeneration;
        TotalSubmittedCount++;
        var cancelGen = priority == ComputeTriggerPriority.P0Critical
            ? PreemptPendingOnP0()
            : _cancellation.CurrentGeneration;

        var simLatencyMs = NextSimulatedLatencyMs();
        problem.Epoch = _epoch;
        problem.Generation = gen;
        problem.InputSampledAtMs = sampledAtMs;
        problem.NowSec = nowSec;
        if (problem.SolveOriginTimeSec < nowSec)
            problem.SolveOriginTimeSec = nowSec + EstimatedSolveLatencySec;

        var slot = AcquirePendingSlot();
        slot.Plan.Clear();
        slot.SprintPlan = default;

        var token = _cancellation.CreateToken(cancelGen);
        try
        {
            _pipelineKernel.SolveMultiStage(problem, slot.Plan, ref token, out var sprintPlan);
            slot.SprintPlan = sprintPlan;
        }
        catch (Exception)
        {
            slot.Plan.Clear();
            slot.Occupied = false;
            _failedSolveCount++;
            return gen;
        }

        if (token.IsCancellationRequested || slot.Plan.WasPreempted || !slot.Plan.IsValid)
        {
            slot.Plan.Clear();
            slot.Occupied = false;
            _preemptedSolveCount++;
            return gen;
        }

        slot.Plan.SolveDurationMicroseconds = simLatencyMs * 1000L;
        slot.Epoch = _epoch;
        slot.Generation = gen;
        slot.CancelGeneration = cancelGen;
        slot.SimulatedLatencyMs = simLatencyMs;
        slot.DeliverAtMs = sampledAtMs + simLatencyMs;
        slot.Occupied = true;

        return gen;
    }

    /// <summary>
    /// 按给定虚拟时刻推进虚拟延迟交付队列，将所有已到期（<c>DeliverAtMs &lt;= nowMs</c>）且纪元有效的最新方案原子发布。
    /// </summary>
    public bool FlushDueDeliveries(long virtualNowMs)
    {
        var bestIdx = -1;
        var bestGen = -1L;

        for (var i = 0; i < DeliveryQueueCapacity; i++)
        {
            var entry = _queue[i];
            if (!entry.Occupied || entry.DeliverAtMs > virtualNowMs)
                continue;

            var valid = entry.Epoch == _epoch
                && entry.Plan.IsValid
                && !entry.Plan.WasPreempted
                && entry.CancelGeneration == _cancellation.CurrentGeneration;

            if (!valid)
            {
                entry.Occupied = false;
                entry.Plan.Clear();
                _preemptedSolveCount++;
                continue;
            }

            if (entry.Generation > bestGen)
            {
                if (bestIdx >= 0)
                {
                    // 被同批更新代际覆盖的较旧到期结果直接释放，不重复触发消费。
                    _queue[bestIdx].Occupied = false;
                    _queue[bestIdx].Plan.Clear();
                }

                bestGen = entry.Generation;
                bestIdx = i;
            }
            else
            {
                entry.Occupied = false;
                entry.Plan.Clear();
            }
        }

        if (bestIdx < 0)
            return false;

        var winner = _queue[bestIdx];
        _activePlan.CopyFrom(winner.Plan);
        _lastDeliveredSprintPlan = winner.SprintPlan;
        _hasActivePlan = true;
        _hasUnreadActivePlan = true;
        _completedSolveCount++;
        _lastSolveDurationUs = winner.SimulatedLatencyMs * 1000L;
        UpdateLatencyEstimate(winner.SimulatedLatencyMs);

        winner.Occupied = false;
        winner.Plan.Clear();
        winner.SprintPlan = default;
        return true;
    }

    /// <inheritdoc />
    public bool TryConsumeLatestPlan(out CommittedTrajectoryPlan plan)
    {
        FlushDueDeliveries(_virtualNowMsProvider());

        if (!_hasUnreadActivePlan || !_hasActivePlan || !_activePlan.IsValid || _activePlan.Epoch != _epoch)
        {
            plan = null!;
            return false;
        }

        _hasUnreadActivePlan = false;
        plan = _activePlan;
        return true;
    }

    /// <inheritdoc />
    public bool TryGetActivePlan(out CommittedTrajectoryPlan plan)
    {
        FlushDueDeliveries(_virtualNowMsProvider());

        if (!_hasActivePlan || !_activePlan.IsValid || _activePlan.Epoch != _epoch)
        {
            plan = null!;
            return false;
        }

        plan = _activePlan;
        return true;
    }

    /// <inheritdoc />
    public void InvalidateEpoch()
    {
        _epoch++;
        _cancellation.AdvanceGeneration();
        _hasActivePlan = false;
        _hasUnreadActivePlan = false;
        _activePlan.Clear();
        _lastDeliveredSprintPlan = default;

        for (var i = 0; i < DeliveryQueueCapacity; i++)
        {
            if (_queue[i].Occupied)
            {
                _queue[i].Occupied = false;
                _queue[i].Plan.Clear();
                _queue[i].SprintPlan = default;
                _preemptedSolveCount++;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cancellation.MarkDisposed();
        InvalidateEpoch();
    }

    private long PreemptPendingOnP0()
    {
        var nextCancelGen = _cancellation.AdvanceGeneration();
        for (var i = 0; i < DeliveryQueueCapacity; i++)
        {
            if (_queue[i].Occupied)
            {
                _queue[i].Occupied = false;
                _queue[i].Plan.Clear();
                _queue[i].SprintPlan = default;
                _preemptedSolveCount++;
            }
        }

        return nextCancelGen;
    }

    private PendingDeliverySlot AcquirePendingSlot()
    {
        for (var i = 0; i < DeliveryQueueCapacity; i++)
        {
            if (!_queue[i].Occupied)
                return _queue[i];
        }

        // 队列满时淘汰最早代际的未交付条目（自然背压覆盖）。
        var oldestIdx = 0;
        for (var i = 1; i < DeliveryQueueCapacity; i++)
        {
            if (_queue[i].Generation < _queue[oldestIdx].Generation)
                oldestIdx = i;
        }

        _queue[oldestIdx].Occupied = false;
        _queue[oldestIdx].Plan.Clear();
        _preemptedSolveCount++;
        return _queue[oldestIdx];
    }

    private long NextSimulatedLatencyMs()
    {
        if (_scriptedLatencyQueue.Count > 0)
            return _scriptedLatencyQueue.Dequeue();

        if (_scriptedLatencyCycle is { Count: > 0 } cycle)
        {
            var value = cycle[_scriptedCycleIndex % cycle.Count];
            _scriptedCycleIndex++;
            return Math.Max(0L, value);
        }

        return Math.Max(0L, DefaultLatencyMs);
    }

    private void UpdateLatencyEstimate(long sampleMs)
    {
        // 与 AsyncTacticalComputeHost 同口径的确定性平滑估算（钳位 [8ms, 25ms]）。
        var clampedSample = Math.Clamp((float)sampleMs, 8f, 25f);
        _estimatedSolveLatencyMs = Math.Clamp((_estimatedSolveLatencyMs * 0.75f) + (clampedSample * 0.25f), 8f, 25f);
    }
}
