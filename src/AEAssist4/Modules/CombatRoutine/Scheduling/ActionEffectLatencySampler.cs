namespace AEAssist4.CombatRoutine;

// 能力技服务端回包延迟采样：只统计 oGCD 从提交到 ActionEffect 的耗时，取最近 9 个有效样本的中位数。
// 仅用于设置面板的延迟建议，不回写任何调度参数；异常值（非正数或超过 2s）不参与中位数。
internal struct ActionEffectLatencySampler
{
    private const int SampleCapacity = 9;
    private const long MaximumSampleMs = 2_000;

    private long _sample0;
    private long _sample1;
    private long _sample2;
    private long _sample3;
    private long _sample4;
    private long _sample5;
    private long _sample6;
    private long _sample7;
    private long _sample8;
    private long _medianMs;
    private int _sampleCount;
    private int _nextSample;
    private bool _hasSample;

    public readonly long? MedianMs => _hasSample ? _medianMs : null;

    public void Observe(long latencyMs)
    {
        if (latencyMs is <= 0 or > MaximumSampleMs)
            return;

        switch (_nextSample)
        {
            case 0: _sample0 = latencyMs; break;
            case 1: _sample1 = latencyMs; break;
            case 2: _sample2 = latencyMs; break;
            case 3: _sample3 = latencyMs; break;
            case 4: _sample4 = latencyMs; break;
            case 5: _sample5 = latencyMs; break;
            case 6: _sample6 = latencyMs; break;
            case 7: _sample7 = latencyMs; break;
            default: _sample8 = latencyMs; break;
        }

        _nextSample = (_nextSample + 1) % SampleCapacity;
        if (_sampleCount < SampleCapacity)
            _sampleCount++;
        _medianMs = ComputeMedian();
        _hasSample = true;
    }

    private readonly long ComputeMedian()
    {
        Span<long> values = stackalloc long[SampleCapacity];
        values[0] = _sample0;
        values[1] = _sample1;
        values[2] = _sample2;
        values[3] = _sample3;
        values[4] = _sample4;
        values[5] = _sample5;
        values[6] = _sample6;
        values[7] = _sample7;
        values[8] = _sample8;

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

        return _sampleCount % 2 == 1
            ? values[_sampleCount / 2]
            : (values[_sampleCount / 2 - 1] + values[_sampleCount / 2]) / 2;
    }
}
