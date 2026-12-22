using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;

namespace AEAssist4.Trust;

/// <summary>
/// Trust v2 专用单后台战术求解线程合规宿主（<see cref="MaxSolverConcurrency"/> = 1）。
/// 仅本薄宿主类持有单条后台线程与 <see cref="AutoResetEvent"/> 唤醒原语，通过双组 <see cref="TripleBufferChannel{T}"/> 与主线程无锁通信；
/// 后台线程严禁触碰任何 Dalamud、MemApi、ImGui 或配置服务，并经 <see cref="IComputeClock"/> 度量耗时与 EWMA+P95 前向预测。
/// </summary>
[SuppressMessage(
    "AEAssist4",
    "AEAS0010",
    Justification = "Dedicated single background tactical solver thread for off-frame planning; isolated via lock-free triple buffers, never touches Dalamud/MemApi/ImGui/Configuration, and Dispose never joins on framework thread.")]
public sealed class AsyncTacticalComputeHost : ITacticalComputeExecutor
{
    /// <summary>严格单后台求解线程并发上限。</summary>
    public const int MaxSolverConcurrency = 1;

    private const string WorkerThreadName = "AE4.Trust.TacticalSolver";
    private const int LatencyRingCapacity = 32;

    private readonly ITacticalSolveKernel _kernel;
    private readonly IComputeClock _computeClock;
    private readonly AsyncTacticalHostOptions _options;
    private readonly TripleBufferChannel<TacticalInputSlot> _inputChannel;
    private readonly TripleBufferChannel<CommittedTrajectoryPlan> _outputChannel;
    private readonly SolveCancellationSource _cancellation = new();
    private readonly AutoResetEvent _wakeSignal = new(false);
    private readonly Thread _workerThread;

    // 仅由唯一后台工作线程读写的 EWMA + 32 样本滑动环估算器（零锁、0 B 堆分配）。
    private readonly float[] _latencyRingMs = new float[LatencyRingCapacity];
    private int _latencyRingWriteIndex;
    private int _latencySampleCount;
    private float _ewmaMeanMs;
    private float _ewmaVarMs;

    // 跨线程原子状态（仅 Volatile / Interlocked，零 AEAS0011 豁免）。
    private long _epoch = 1;
    private long _submissionGeneration;
    private float _estimatedSolveLatencyMs;
    private long _completedSolveCount;
    private long _preemptedSolveCount;
    private long _failedSolveCount;
    private long _lastSolveDurationUs;
    private int _disposed;

    /// <summary>创建并启动专用后台战术求解线程。</summary>
    public AsyncTacticalComputeHost(
        ITacticalSolveKernel kernel,
        IComputeClock computeClock,
        AsyncTacticalHostOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(computeClock);

        _kernel = kernel;
        _computeClock = computeClock;
        _options = SanitizeOptions(options ?? AsyncTacticalHostOptions.Default);

        _inputChannel = new TripleBufferChannel<TacticalInputSlot>(static () => new TacticalInputSlot());
        _outputChannel = new TripleBufferChannel<CommittedTrajectoryPlan>(static () => new CommittedTrajectoryPlan());

        _ewmaMeanMs = _options.InitialEstimateMs;
        _ewmaVarMs = 0f;
        Volatile.Write(ref _estimatedSolveLatencyMs, ClampEstimate(_options.InitialEstimateMs));

        _workerThread = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Name = WorkerThreadName
        };
        _workerThread.Start();
    }

    /// <inheritdoc />
    public ulong CurrentEpoch => (ulong)Volatile.Read(ref _epoch);

    /// <inheritdoc />
    public long LatestGeneration => Volatile.Read(ref _submissionGeneration);

    /// <inheritdoc />
    public float EstimatedSolveLatencyMs => Volatile.Read(ref _estimatedSolveLatencyMs);

    /// <inheritdoc />
    public float EstimatedSolveLatencySec => Volatile.Read(ref _estimatedSolveLatencyMs) * 0.001f;

    /// <inheritdoc />
    public long CompletedSolveCount => Volatile.Read(ref _completedSolveCount);

    /// <inheritdoc />
    public long PreemptedSolveCount => Volatile.Read(ref _preemptedSolveCount);

    /// <inheritdoc />
    public long FailedSolveCount => Volatile.Read(ref _failedSolveCount);

    /// <inheritdoc />
    public long LastSolveDurationMicroseconds => Volatile.Read(ref _lastSolveDurationUs);

    /// <summary>宿主是否已请求释放。</summary>
    public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    /// <summary>输入通道累计背压覆盖次数（诊断指标）。</summary>
    public long InputOverwriteCount => _inputChannel.OverwriteCount;

    /// <summary>按当前 EWMA+P95 估算计算前向预测目标提交时刻 <c>t_commit = t_0 + T_hat_solve</c>。</summary>
    public float ComputeCommitTimeSec(float nowSec) => nowSec + EstimatedSolveLatencySec;

    /// <inheritdoc />
    public TacticalInputSlot BeginSubmit()
    {
        var slot = _inputChannel.AcquireWriteSlot();
        slot.Clear();
        return slot;
    }

    /// <inheritdoc />
    public long CommitSubmit(ComputeTriggerPriority priority, long sampledAtMs, float nowSec)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return LatestGeneration;

        var slot = _inputChannel.AcquireWriteSlot();
        var gen = Interlocked.Increment(ref _submissionGeneration);
        var epoch = (ulong)Volatile.Read(ref _epoch);
        var cancelGen = priority == ComputeTriggerPriority.P0Critical
            ? _cancellation.AdvanceGeneration()
            : _cancellation.CurrentGeneration;

        var estSec = EstimatedSolveLatencySec;
        slot.Epoch = epoch;
        slot.Generation = gen;
        slot.CancelGeneration = cancelGen;
        slot.InputSampledAtMs = sampledAtMs;
        slot.NowSec = nowSec;
        slot.TriggerPriority = priority;
        slot.EstimatedSolveLatencySec = estSec;

        // 若调用方未显式填写前向起算时刻与外推坐标，则自动按 t_commit = t_0 + T_hat_solve 外推并钳位至场地内。
        if (!slot.HasExplicitSolveOrigin)
        {
            slot.SolveOriginTimeSec = nowSec + estSec;
            var rawExtrapolated = slot.IsCasting && !slot.SlidecastWindowActive
                ? slot.SelfPositionXZ
                : slot.SelfPositionXZ + (slot.SelfVelocityXZ * estSec);
            slot.ExtrapolatedSelfXZ = slot.ArenaSummary.Arena.IsUnbounded
                ? rawExtrapolated
                : slot.ArenaSummary.Arena.ClampInside(rawExtrapolated, applyPlayerInset: true);
        }

        _inputChannel.PublishWriteSlot();
        SignalWorkerSafe();
        return gen;
    }

    /// <inheritdoc />
    public bool TryConsumeLatestPlan(out CommittedTrajectoryPlan plan)
    {
        if (!_outputChannel.TryConsumeLatest(out var candidate))
        {
            plan = null!;
            return false;
        }

        if (!candidate.IsValid || candidate.WasPreempted || candidate.Epoch != CurrentEpoch)
        {
            plan = null!;
            return false;
        }

        plan = candidate;
        return true;
    }

    /// <inheritdoc />
    public bool TryGetActivePlan(out CommittedTrajectoryPlan plan)
    {
        if (!_outputChannel.TryGetCurrentReadSlot(out var current)
            || !current.IsValid
            || current.WasPreempted
            || current.Epoch != CurrentEpoch)
        {
            plan = null!;
            return false;
        }

        plan = current;
        return true;
    }

    /// <inheritdoc />
    public void InvalidateEpoch()
    {
        Interlocked.Increment(ref _epoch);
        _cancellation.AdvanceGeneration();
    }

    /// <summary>
    /// 非阻塞释放：仅置释放标志并唤醒后台线程自行退出，绝不在主线程调用 <see cref="Thread.Join()"/>。
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cancellation.MarkDisposed();
        SignalWorkerSafe();
    }

    private void SignalWorkerSafe()
    {
        try
        {
            _wakeSignal.Set();
        }
        catch (ObjectDisposedException)
        {
            // 后台线程已先一步退出并回收事件句柄，静默忽略。
        }
    }

    private void WorkerLoop()
    {
        try
        {
            while (Volatile.Read(ref _disposed) == 0)
            {
                if (!_inputChannel.TryConsumeLatest(out var input))
                {
                    if (Volatile.Read(ref _disposed) != 0)
                        break;

                    _wakeSignal.WaitOne(_options.WorkerWakePollMs);
                    continue;
                }

                ExecuteSingleSolve(input);
            }
        }
        catch (Exception ex)
        {
            CoreLogger.Warning($"[Trust.AsyncSolver] Worker loop aborted unexpectedly: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            try
            {
                _wakeSignal.Dispose();
            }
            catch (Exception ex)
            {
                CoreLogger.Warning($"[Trust.AsyncSolver] Failed to dispose wake signal: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private void ExecuteSingleSolve(TacticalInputSlot input)
    {
        var currentEpoch = CurrentEpoch;
        var token = _cancellation.CreateToken(input.CancelGeneration);
        if (input.Epoch != currentEpoch || token.IsCancellationRequested)
        {
            Interlocked.Increment(ref _preemptedSolveCount);
            return;
        }

        var output = _outputChannel.AcquireWriteSlot();
        output.Clear();
        output.Epoch = input.Epoch;
        output.Generation = input.Generation;
        output.InputSampledAtMs = input.InputSampledAtMs;
        output.SolvedAtSec = input.NowSec;
        output.CommitAtSec = input.SolveOriginTimeSec;

        var startUs = _computeClock.ElapsedMicroseconds;
        try
        {
            _kernel.Solve(input, output, ref token);
        }
        catch (Exception ex)
        {
            output.Clear();
            Interlocked.Increment(ref _failedSolveCount);
            CoreLogger.Warning($"[Trust.AsyncSolver] Kernel exception on gen={input.Generation}: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        var endUs = _computeClock.ElapsedMicroseconds;
        var elapsedUs = Math.Max(0L, endUs - startUs);

        if (token.IsCancellationRequested
            || input.Epoch != CurrentEpoch
            || Volatile.Read(ref _disposed) != 0)
        {
            output.WasPreempted = true;
            output.IsValid = false;
            Interlocked.Increment(ref _preemptedSolveCount);
            return;
        }

        output.Epoch = input.Epoch;
        output.Generation = input.Generation;
        output.InputSampledAtMs = input.InputSampledAtMs;
        output.SolveDurationMicroseconds = elapsedUs;
        output.WasPreempted = false;
        if (output.CommitAtSec <= 0f)
            output.CommitAtSec = input.SolveOriginTimeSec;
        if (output.SegmentCount > 0)
            output.IsValid = true;

        UpdateLatencyEstimate(elapsedUs * 0.001f);
        Volatile.Write(ref _lastSolveDurationUs, elapsedUs);

        _outputChannel.PublishWriteSlot();
        Interlocked.Increment(ref _completedSolveCount);
    }

    private void UpdateLatencyEstimate(float sampleMs)
    {
        if (!float.IsFinite(sampleMs) || sampleMs < 0f)
            return;

        _latencyRingMs[_latencyRingWriteIndex] = sampleMs;
        _latencyRingWriteIndex = (_latencyRingWriteIndex + 1) % LatencyRingCapacity;
        if (_latencySampleCount < LatencyRingCapacity)
            _latencySampleCount++;

        if (_latencySampleCount == 1)
        {
            _ewmaMeanMs = sampleMs;
            _ewmaVarMs = 0f;
        }
        else
        {
            var alpha = _options.EwmaAlpha;
            var diff = sampleMs - _ewmaMeanMs;
            _ewmaMeanMs += alpha * diff;
            _ewmaVarMs = ((1f - alpha) * _ewmaVarMs) + (alpha * diff * diff);
        }

        var p95Ms = ComputeRingP95();
        var ewmaUpperMs = _ewmaMeanMs + (2f * MathF.Sqrt(MathF.Max(0f, _ewmaVarMs)));
        var combinedMs = MathF.Max(ewmaUpperMs, p95Ms);
        Volatile.Write(ref _estimatedSolveLatencyMs, ClampEstimate(combinedMs));
    }

    private float ComputeRingP95()
    {
        var n = _latencySampleCount;
        if (n <= 0)
            return _options.InitialEstimateMs;

        Span<float> sorted = stackalloc float[LatencyRingCapacity];
        for (var i = 0; i < n; i++)
            sorted[i] = _latencyRingMs[i];

        // 插入排序（n <= 32，零堆分配）。
        for (var i = 1; i < n; i++)
        {
            var key = sorted[i];
            var j = i - 1;
            while (j >= 0 && sorted[j] > key)
            {
                sorted[j + 1] = sorted[j];
                j--;
            }

            sorted[j + 1] = key;
        }

        var p95Idx = Math.Clamp((int)MathF.Ceiling(0.95f * n) - 1, 0, n - 1);
        return sorted[p95Idx];
    }

    private float ClampEstimate(float valueMs) =>
        Math.Clamp(valueMs, _options.MinEstimateMs, _options.MaxEstimateMs);

    private static AsyncTacticalHostOptions SanitizeOptions(in AsyncTacticalHostOptions options)
    {
        var minMs = float.IsFinite(options.MinEstimateMs) && options.MinEstimateMs >= 0f ? options.MinEstimateMs : 8f;
        var maxMs = float.IsFinite(options.MaxEstimateMs) && options.MaxEstimateMs >= minMs ? options.MaxEstimateMs : MathF.Max(minMs, 25f);
        var initMs = float.IsFinite(options.InitialEstimateMs) && options.InitialEstimateMs >= 0f
            ? Math.Clamp(options.InitialEstimateMs, minMs, maxMs)
            : Math.Clamp(12f, minMs, maxMs);
        var alpha = float.IsFinite(options.EwmaAlpha) && options.EwmaAlpha > 0f && options.EwmaAlpha <= 1f
            ? options.EwmaAlpha
            : 0.25f;
        var wakePollMs = options.WorkerWakePollMs is > 0 and <= 1000 ? options.WorkerWakePollMs : 50;

        return new AsyncTacticalHostOptions
        {
            InitialEstimateMs = initMs,
            MinEstimateMs = minMs,
            MaxEstimateMs = maxMs,
            EwmaAlpha = alpha,
            WorkerWakePollMs = wakePollMs
        };
    }
}
