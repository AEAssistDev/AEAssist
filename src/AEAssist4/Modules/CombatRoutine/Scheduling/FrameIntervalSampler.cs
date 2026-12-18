using AEAssist4.Config;

namespace AEAssist4.CombatRoutine;

// 调度帧间隔采样器：取最近 5 个有效帧间隔的中位数作为优化 GCD 偏移的帧采样余量。
// 超过 100ms 的单帧卡顿不作为稳态样本；运行会话或区域变化时清空，避免过图后用旧节奏放大窗口。
internal struct FrameIntervalSampler
{
    private const int SampleCapacity = CombatLatencyConstants.FrameIntervalSampleCapacity;
    private const long OutlierThresholdMs = CombatLatencyConstants.OutlierFrameIntervalMs;
    private const float MaximumIntervalMs = CombatLatencyConstants.MaximumFrameIntervalMs;

    private long _lastAtMs;
    private ulong _session;
    private uint _territory;
    private long _sample0;
    private long _sample1;
    private long _sample2;
    private long _sample3;
    private long _sample4;
    private int _sampleCount;
    private int _nextSample;
    private bool _initialized;

    // 输入当前调度帧的采样时刻与作用域，返回平滑后的帧间隔（ms）；首帧、会话/区域切换返回 0。
    public float Observe(long nowMs, ulong session, uint territory)
    {
        if (!_initialized || session != _session || territory != _territory)
        {
            Reset(nowMs, session, territory);
            return 0f;
        }

        var deltaMs = nowMs - _lastAtMs;
        _lastAtMs = nowMs;
        if (deltaMs <= 0 || deltaMs > OutlierThresholdMs)
            return CurrentMedian();

        AddSample(deltaMs);
        return CurrentMedian();
    }

    // 优化关闭时清空采样；下次开启从首帧重新累积，避免沿用关闭前的旧节奏。
    public void Reset()
    {
        _initialized = false;
        _sample0 = 0;
        _sample1 = 0;
        _sample2 = 0;
        _sample3 = 0;
        _sample4 = 0;
        _sampleCount = 0;
        _nextSample = 0;
    }

    private void Reset(long nowMs, ulong session, uint territory)
    {
        _initialized = true;
        _lastAtMs = nowMs;
        _session = session;
        _territory = territory;
        _sample0 = 0;
        _sample1 = 0;
        _sample2 = 0;
        _sample3 = 0;
        _sample4 = 0;
        _sampleCount = 0;
        _nextSample = 0;
    }

    private void AddSample(long deltaMs)
    {
        switch (_nextSample)
        {
            case 0: _sample0 = deltaMs; break;
            case 1: _sample1 = deltaMs; break;
            case 2: _sample2 = deltaMs; break;
            case 3: _sample3 = deltaMs; break;
            default: _sample4 = deltaMs; break;
        }

        _nextSample = (_nextSample + 1) % SampleCapacity;
        if (_sampleCount < SampleCapacity)
            _sampleCount++;
    }

    private readonly float CurrentMedian()
    {
        if (_sampleCount == 0)
            return 0f;

        Span<long> values = stackalloc long[SampleCapacity];
        values[0] = _sample0;
        values[1] = _sample1;
        values[2] = _sample2;
        values[3] = _sample3;
        values[4] = _sample4;

        for (var i = 1; i < _sampleCount; i++)
        {
            var value = values[i];
            var j = i - 1;
            while (j >= 0 && values[j] > value)
            {
                values[j + 1] = values[j];
                j--;
            }
            values[j + 1] = value;
        }

        var median = _sampleCount % 2 == 1
            ? values[_sampleCount / 2]
            : (values[_sampleCount / 2 - 1] + values[_sampleCount / 2]) / 2;
        return MathF.Min(median, MaximumIntervalMs);
    }
}
