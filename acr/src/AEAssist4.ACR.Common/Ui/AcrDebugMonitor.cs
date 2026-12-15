using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.ACR.Common;

/// <summary>
/// 通用调试遥测监视器：按帧头身份去重采样值类型指标，并维护固定容量的决策轨迹环形缓冲；
/// 不跨帧保留 <see cref="ICombatFrame"/> 或任何帧内借用切片。
/// </summary>
public sealed class AcrDebugMonitor<TMetrics>(int traceCapacity = 24)
    where TMetrics : struct
{
    private long _lastSampledAtMs = long.MinValue;
    private ulong _lastRuntimeSessionId;
    private long _lastSamplerGeneration;
    private bool _hasObserved;

    /// <summary>固定容量的近期决策轨迹环形缓冲区。</summary>
    public DecisionTraceRing Trace { get; } = new(traceCapacity);

    /// <summary>是否暂停向 <see cref="Trace"/> 写入新的决策记录。</summary>
    public bool TraceCapturePaused { get; set; }

    /// <summary>最近一次采样缓存的轻量职业指标快照。</summary>
    public TMetrics Metrics { get; private set; }

    /// <summary>在同一帧内按帧头身份去重采样指标；严禁跨帧保存帧引用。</summary>
    public void Observe(ICombatFrame frame, Func<ICombatFrame, TMetrics> sampler)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(sampler);

        if (_hasObserved
            && _lastSampledAtMs == frame.Header.SampledAtMs
            && _lastRuntimeSessionId == frame.Header.RuntimeSessionId
            && _lastSamplerGeneration == frame.Header.SamplerGeneration)
        {
            return;
        }

        Metrics = sampler(frame);
        _lastSampledAtMs = frame.Header.SampledAtMs;
        _lastRuntimeSessionId = frame.Header.RuntimeSessionId;
        _lastSamplerGeneration = frame.Header.SamplerGeneration;
        _hasObserved = true;
    }

    /// <summary>清空已缓存指标、采样去重状态与全部决策轨迹。</summary>
    public void Reset()
    {
        Metrics = default;
        _hasObserved = false;
        _lastSampledAtMs = long.MinValue;
        _lastRuntimeSessionId = 0;
        _lastSamplerGeneration = 0;
        Trace.Clear();
    }

    /// <summary>当未暂停采集且结果为 <see cref="ResolverOutcome.Execute"/> 时写入一条轨迹记录。</summary>
    public void Record(long sampledAtMs, ResolverLane lane, string ruleId, in ResolverResult result)
    {
        if (!TraceCapturePaused && result.Outcome == ResolverOutcome.Execute)
            Trace.Record(sampledAtMs, lane, ruleId, result.Intent.ActionKey);
    }
}
