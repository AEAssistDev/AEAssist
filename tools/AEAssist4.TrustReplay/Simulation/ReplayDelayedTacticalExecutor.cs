using AEAssist4.Trust;

namespace AEAssist4.TrustReplay;

/// <summary>
/// 回放引擎专用确定性虚拟延迟战术求解执行器（实现 <see cref="ITacticalComputeExecutor"/>）：
/// 同步调用 <see cref="TacticalPipelineKernel"/> 完成求解，并按虚拟时钟 <c>simNowMs + 20ms</c> 延迟原子发布，
/// 完整还原异步求解陈旧性、前向预测与代际抢占取消，且 100% 确定性零线程抖动。
/// </summary>
public sealed class ReplayDelayedTacticalExecutor : ITacticalComputeExecutor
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

    private ulong _epoch = 1;
    private long _latestGeneration;
    private long _completedSolveCount;
    private long _preemptedSolveCount;
    private long _failedSolveCount;
    private long _lastSolveDurationUs;
    private float _estimatedSolveLatencyMs;
    private bool _hasActivePlan;
    private bool _hasUnreadActivePlan;
    private bool _disposed;

    /// <summary>构造确定性虚拟延迟求解执行器。</summary>
    public ReplayDelayedTacticalExecutor(
        Func<long> virtualNowMsProvider,
        ITacticalSolveKernel? kernel = null,
        long defaultSimulatedComputeLatencyMs = DefaultSimulatedComputeLatencyMs)
    {
        ArgumentNullException.ThrowIfNull(virtualNowMsProvider);
        if (defaultSimulatedComputeLatencyMs < 0)
            throw new ArgumentOutOfRangeException(nameof(defaultSimulatedComputeLatencyMs), "Simulated compute latency must be non-negative.");

        _virtualNowMsProvider = virtualNowMsProvider;
        _kernel = kernel ?? new TacticalPipelineKernel();
        _pipelineKernel = _kernel as TacticalPipelineKernel;
        DefaultLatencyMs = defaultSimulatedComputeLatencyMs;
        _estimatedSolveLatencyMs = Math.Clamp(defaultSimulatedComputeLatencyMs, 8f, 25f);

        for (var i = 0; i < DeliveryQueueCapacity; i++)
            _queue[i] = new PendingDeliverySlot();
    }

    /// <summary>默认虚拟求解延迟（毫秒）。</summary>
    public long DefaultLatencyMs { get; set; }

    /// <summary>累计提交求解次数。</summary>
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
        var simLatencyMs = Math.Max(0L, DefaultLatencyMs);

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

    /// <summary>推进虚拟延迟交付队列并原子发布已到期且纪元有效的最新方案。</summary>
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
        _hasActivePlan = true;
        _hasUnreadActivePlan = true;
        _completedSolveCount++;
        _lastSolveDurationUs = winner.SimulatedLatencyMs * 1000L;
        var clampedSample = Math.Clamp((float)winner.SimulatedLatencyMs, 8f, 25f);
        _estimatedSolveLatencyMs = Math.Clamp((_estimatedSolveLatencyMs * 0.75f) + (clampedSample * 0.25f), 8f, 25f);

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
}
